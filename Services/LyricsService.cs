using System.Net.Http;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using WinIsland.Models;

namespace WinIsland.Services;

internal sealed partial class LyricsService : IDisposable
{
    private const int MaxCacheEntries = 100;

    private readonly HttpClient _http;
    private readonly Dictionary<string, TrackLyrics> _cache = new(StringComparer.Ordinal);
    private readonly Queue<string> _cacheOrder = new();
    private readonly Lock _cacheLock = new();
    private bool _disposed;

    public LyricsService()
    {
        _http = new HttpClient
        {
            Timeout = TimeSpan.FromSeconds(7)
        };
        _http.DefaultRequestHeaders.TryAddWithoutValidation(
            "User-Agent",
            "WinIsland/2.0 (https://github.com/pedroquei/WinIsland)");
    }

    public bool TryGetCached(string trackKey, out TrackLyrics lyrics)
    {
        if (string.IsNullOrEmpty(trackKey))
        {
            lyrics = TrackLyrics.Empty();
            return false;
        }

        lock (_cacheLock)
        {
            if (_cache.TryGetValue(trackKey, out var cached))
            {
                lyrics = cached;
                return true;
            }
        }

        lyrics = TrackLyrics.Empty(trackKey);
        return false;
    }

    public async Task<TrackLyrics> GetLyricsAsync(MediaInfo media, CancellationToken ct)
    {
        if (_disposed || !media.HasSession || string.IsNullOrWhiteSpace(media.Title))
        {
            return TrackLyrics.Empty();
        }

        string trackKey = media.TrackKey;
        if (string.IsNullOrEmpty(trackKey))
        {
            return TrackLyrics.Empty();
        }

        if (TryGetCached(trackKey, out var cached))
        {
            return cached;
        }

        string cleanTitle = CleanTrackTitle(media.Title);
        string cleanArtist = CleanArtistName(media.Artist);
        string cleanAlbum = media.AlbumTitle?.Trim() ?? string.Empty;
        int durationSec = media.Duration.TotalSeconds >= 10 ? (int)Math.Round(media.Duration.TotalSeconds) : 0;

        if (string.IsNullOrWhiteSpace(cleanTitle) ||
            (media.PlaybackType == Windows.Media.MediaPlaybackType.Video && string.IsNullOrWhiteSpace(cleanArtist)))
        {
            var empty = TrackLyrics.Empty(trackKey);
            SaveCache(trackKey, empty);
            return empty;
        }

        TrackLyrics? result = null;
        try
        {
            if (!string.IsNullOrWhiteSpace(cleanArtist))
            {
                result = await QueryExactAsync(trackKey, cleanTitle, cleanArtist, cleanAlbum, durationSec, ct);
            }

            if (result is null || !result.HasLyrics)
            {
                result = await QuerySearchFallbackAsync(trackKey, cleanTitle, cleanArtist, durationSec, ct);
            }
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch
        {
            // Transient network failures shouldn't poison cache permanently.
            return TrackLyrics.Empty(trackKey);
        }

        TrackLyrics finalResult = result ?? TrackLyrics.Empty(trackKey);
        SaveCache(trackKey, finalResult);
        return finalResult;
    }

    private async Task<TrackLyrics?> QueryExactAsync(
        string trackKey,
        string title,
        string artist,
        string album,
        int durationSec,
        CancellationToken ct)
    {
        var query = new List<string>
        {
            $"track_name={Uri.EscapeDataString(title)}",
            $"artist_name={Uri.EscapeDataString(artist)}"
        };
        if (!string.IsNullOrWhiteSpace(album))
        {
            query.Add($"album_name={Uri.EscapeDataString(album)}");
        }
        if (durationSec > 0)
        {
            query.Add($"duration={durationSec}");
        }

        string url = $"https://lrclib.net/api/get?{string.Join("&", query)}";
        using var response = await _http.GetAsync(url, ct);
        if (!response.IsSuccessStatusCode)
        {
            return null;
        }

        string json = await response.Content.ReadAsStringAsync(ct);
        var record = JsonSerializer.Deserialize(json, LrclibJsonContext.Default.LrclibRecord);
        return record is null ? null : ConvertRecord(trackKey, record);
    }

    private async Task<TrackLyrics?> QuerySearchFallbackAsync(
        string trackKey,
        string title,
        string artist,
        int durationSec,
        CancellationToken ct)
    {
        string url = !string.IsNullOrWhiteSpace(artist)
            ? $"https://lrclib.net/api/search?track_name={Uri.EscapeDataString(title)}&artist_name={Uri.EscapeDataString(artist)}"
            : $"https://lrclib.net/api/search?q={Uri.EscapeDataString(title)}";

        using var response = await _http.GetAsync(url, ct);
        if (!response.IsSuccessStatusCode)
        {
            return null;
        }

        string json = await response.Content.ReadAsStringAsync(ct);
        var items = JsonSerializer.Deserialize(json, LrclibJsonContext.Default.ListLrclibRecord);
        if (items is null || items.Count == 0)
        {
            return null;
        }

        LrclibRecord? best = null;
        int bestScore = int.MinValue;

        foreach (var item in items)
        {
            if (item.Instrumental == true)
            {
                continue;
            }

            bool hasSynced = !string.IsNullOrWhiteSpace(item.SyncedLyrics);
            bool hasPlain = !string.IsNullOrWhiteSpace(item.PlainLyrics);
            if (!hasSynced && !hasPlain)
            {
                continue;
            }

            int score = hasSynced ? 200 : 100;

            if (durationSec > 0 && item.Duration is > 0)
            {
                double diff = Math.Abs(item.Duration.Value - durationSec);
                if (diff <= 2.5) score += 120;
                else if (diff <= 6.0) score += 60;
                else if (diff <= 12.0) score += 15;
                else score -= 120;
            }

            if (!string.IsNullOrWhiteSpace(item.TrackName) &&
                string.Equals(CleanTrackTitle(item.TrackName), title, StringComparison.OrdinalIgnoreCase))
            {
                score += 60;
            }

            if (!string.IsNullOrWhiteSpace(artist) &&
                !string.IsNullOrWhiteSpace(item.ArtistName) &&
                item.ArtistName.Contains(artist, StringComparison.OrdinalIgnoreCase))
            {
                score += 40;
            }

            if (score > bestScore)
            {
                bestScore = score;
                best = item;
            }
        }

        if (best is null || bestScore < 50)
        {
            return null;
        }

        return ConvertRecord(trackKey, best);
    }

    private static TrackLyrics ConvertRecord(string trackKey, LrclibRecord record)
    {
        if (record.Instrumental == true)
        {
            return TrackLyrics.Empty(trackKey);
        }

        if (!string.IsNullOrWhiteSpace(record.SyncedLyrics))
        {
            var syncedLines = ParseLrcLines(record.SyncedLyrics);
            if (syncedLines.Count > 0)
            {
                return new TrackLyrics(
                    TrackKey: trackKey,
                    HasLyrics: true,
                    IsSynced: true,
                    PlainLyrics: record.PlainLyrics,
                    Lines: syncedLines);
            }
        }

        if (!string.IsNullOrWhiteSpace(record.PlainLyrics))
        {
            var plainLines = ParsePlainLines(record.PlainLyrics);
            if (plainLines.Count > 0)
            {
                return new TrackLyrics(
                    TrackKey: trackKey,
                    HasLyrics: true,
                    IsSynced: false,
                    PlainLyrics: record.PlainLyrics,
                    Lines: plainLines);
            }
        }

        return TrackLyrics.Empty(trackKey);
    }

    internal static List<LyricLine> ParseLrcLines(string lrc)
    {
        var result = new List<LyricLine>();
        var timestampMatches = new List<TimeSpan>();

        foreach (string rawLine in lrc.Split('\n'))
        {
            string line = rawLine.Trim();
            if (string.IsNullOrEmpty(line))
            {
                continue;
            }

            timestampMatches.Clear();
            int cursor = 0;
            var matches = LrcTimestampRegex().Matches(line);
            foreach (Match m in matches)
            {
                if (m.Index != cursor)
                {
                    break;
                }

                if (int.TryParse(m.Groups[1].Value, out int min) &&
                    int.TryParse(m.Groups[2].Value, out int sec))
                {
                    string frac = m.Groups[3].Value;
                    int ms = frac.Length switch
                    {
                        0 => 0,
                        1 => int.Parse(frac) * 100,
                        2 => int.Parse(frac) * 10,
                        _ => int.Parse(frac[..3])
                    };
                    timestampMatches.Add(new TimeSpan(0, 0, min, sec, ms));
                }

                cursor = m.Index + m.Length;
            }

            if (timestampMatches.Count == 0)
            {
                continue;
            }

            string lyricText = line[cursor..].Trim();
            if (string.IsNullOrEmpty(lyricText))
            {
                lyricText = "♪";
            }

            foreach (var ts in timestampMatches)
            {
                result.Add(new LyricLine(ts, lyricText));
            }
        }

        result.Sort((a, b) => Nullable.Compare(a.Timestamp, b.Timestamp));
        return result;
    }

    private static List<LyricLine> ParsePlainLines(string plain)
    {
        var lines = new List<LyricLine>();
        foreach (string rawLine in plain.Split('\n'))
        {
            string text = rawLine.Trim();
            if (!string.IsNullOrEmpty(text))
            {
                lines.Add(new LyricLine(null, text));
            }
        }
        return lines;
    }

    private static string CleanTrackTitle(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            return string.Empty;
        }

        string s = raw.Trim();
        s = NoiseSuffixRegex().Replace(s, string.Empty);
        s = DashRemasterRegex().Replace(s, string.Empty);
        return s.Trim();
    }

    private static string CleanArtistName(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            return string.Empty;
        }

        string s = raw.Trim();
        if (s.EndsWith(" - Topic", StringComparison.OrdinalIgnoreCase))
        {
            s = s[..^8].Trim();
        }
        int comma = s.IndexOf(',');
        if (comma > 0)
        {
            s = s[..comma].Trim();
        }
        return s;
    }

    private void SaveCache(string key, TrackLyrics value)
    {
        lock (_cacheLock)
        {
            if (_cache.ContainsKey(key))
            {
                _cache[key] = value;
                return;
            }

            while (_cache.Count >= MaxCacheEntries && _cacheOrder.Count > 0)
            {
                string oldest = _cacheOrder.Dequeue();
                _cache.Remove(oldest);
            }

            _cache[key] = value;
            _cacheOrder.Enqueue(key);
        }
    }

    [GeneratedRegex(@"\[(\d{1,3}):(\d{2})(?:[.:](\d{1,3}))?\]")]
    private static partial Regex LrcTimestampRegex();

    [GeneratedRegex(@"\s*[\(\[](?:official\s*(?:music\s*)?(?:video|audio|lyric\s*video)|lyrics?|hd|4k|remaster(?:ed)?(?:\s*\d{4})?|deluxe(?:\s*edition)?|explicit)[\)\]]", RegexOptions.IgnoreCase)]
    private static partial Regex NoiseSuffixRegex();

    [GeneratedRegex(@"\s*-\s*(?:\d{4}\s+)?remaster(?:ed)?(?:\s*\d{4})?$", RegexOptions.IgnoreCase)]
    private static partial Regex DashRemasterRegex();

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }
        _disposed = true;
        _http.Dispose();
    }

    internal sealed class LrclibRecord
    {
        [JsonPropertyName("id")]
        public long Id { get; set; }

        [JsonPropertyName("trackName")]
        public string? TrackName { get; set; }

        [JsonPropertyName("artistName")]
        public string? ArtistName { get; set; }

        [JsonPropertyName("albumName")]
        public string? AlbumName { get; set; }

        [JsonPropertyName("duration")]
        public double? Duration { get; set; }

        [JsonPropertyName("instrumental")]
        public bool? Instrumental { get; set; }

        [JsonPropertyName("plainLyrics")]
        public string? PlainLyrics { get; set; }

        [JsonPropertyName("syncedLyrics")]
        public string? SyncedLyrics { get; set; }
    }
}

[JsonSerializable(typeof(LyricsService.LrclibRecord))]
[JsonSerializable(typeof(List<LyricsService.LrclibRecord>))]
internal sealed partial class LrclibJsonContext : JsonSerializerContext
{
}
