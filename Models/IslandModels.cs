namespace WinIsland.Models;

internal enum IslandDisplayMode
{
    Hidden,
    Clock,
    Media,
    Weather,
    Calendar,
    ControlCenter,
    SystemEvent,
    Notification
}

internal enum SystemEventKind
{
    ChargerConnected,
    ChargerDisconnected,
    EnergySaverOn,
    EnergySaverOff,
    LowBattery,
    InternetConnected,
    InternetDisconnected,
    AudioDeviceChanged,
    BluetoothConnected,
    BluetoothDisconnected,
    BluetoothRadioOn,
    BluetoothRadioOff
}

internal sealed record SystemEventAlert(
    SystemEventKind Kind,
    string Title,
    string Subtitle,
    string Glyph,
    string AccentHex,
    int? BatteryPercent = null,
    string? BadgeText = null,
    bool ReplaceCurrent = false);

internal sealed record LyricLine(TimeSpan? Timestamp, string Text);

internal sealed record TrackLyrics(
    string TrackKey,
    bool HasLyrics,
    bool IsSynced,
    string? PlainLyrics,
    IReadOnlyList<LyricLine> Lines)
{
    public static TrackLyrics Empty(string trackKey = "") =>
        new(trackKey, HasLyrics: false, IsSynced: false, PlainLyrics: null, Lines: Array.Empty<LyricLine>());
}

internal sealed record MediaInfo(
    bool HasSession,
    bool IsPlaying,
    bool IsBridgeSession,
    string Title,
    string Artist,
    string AlbumTitle,
    string SourceAppName,
    byte[]? ThumbnailBytes,
    TimeSpan StartTime,
    TimeSpan EndTime,
    TimeSpan Position,
    DateTimeOffset TimelineUpdatedAt,
    byte[]? SourceAppIconBytes = null,
    string SourceAumid = "",
    bool CanPlay = true,
    bool CanPause = true,
    bool CanPlayPauseToggle = true,
    bool CanPrevious = true,
    bool CanNext = true,
    bool CanSeek = true,
    bool CanShuffle = false,
    bool IsShuffleActive = false,
    bool CanRepeat = false,
    Windows.Media.MediaPlaybackAutoRepeatMode AutoRepeatMode = Windows.Media.MediaPlaybackAutoRepeatMode.None,
    Windows.Media.MediaPlaybackType PlaybackType = Windows.Media.MediaPlaybackType.Music)
{
    public bool HasTimeline => EndTime > StartTime && (EndTime - StartTime) > TimeSpan.FromSeconds(1);

    public TimeSpan Duration => HasTimeline ? EndTime - StartTime : TimeSpan.Zero;

    public string TrackKey => BuildTrackKey(Artist, Title);

    public static string BuildTrackKey(string? artist, string? title)
    {
        string a = (artist ?? string.Empty).Trim().ToLowerInvariant();
        string t = (title ?? string.Empty).Trim().ToLowerInvariant();
        return string.IsNullOrEmpty(t) ? string.Empty : $"{a}|{t}";
    }

    public TimeSpan ComputePosition(DateTimeOffset now)
    {
        if (!HasTimeline)
        {
            return TimeSpan.Zero;
        }

        TimeSpan effective = Position;
        if (IsPlaying && TimelineUpdatedAt > DateTimeOffset.MinValue.AddYears(10))
        {
            TimeSpan elapsedSinceUpdate = now - TimelineUpdatedAt;
            if (elapsedSinceUpdate > TimeSpan.Zero && elapsedSinceUpdate < TimeSpan.FromHours(12))
            {
                effective += elapsedSinceUpdate;
            }
        }

        TimeSpan relative = effective - StartTime;
        if (relative < TimeSpan.Zero)
        {
            return TimeSpan.Zero;
        }

        TimeSpan duration = Duration;
        return relative > duration ? duration : relative;
    }

    public double ComputeProgress(DateTimeOffset now)
    {
        if (!HasTimeline)
        {
            return 0.0;
        }

        double totalSec = Duration.TotalSeconds;
        if (totalSec <= 0.0)
        {
            return 0.0;
        }

        return Math.Clamp(ComputePosition(now).TotalSeconds / totalSec, 0.0, 1.0);
    }

    public static MediaInfo Empty { get; } = new(
        HasSession: false,
        IsPlaying: false,
        IsBridgeSession: false,
        Title: string.Empty,
        Artist: string.Empty,
        AlbumTitle: string.Empty,
        SourceAppName: string.Empty,
        ThumbnailBytes: null,
        StartTime: TimeSpan.Zero,
        EndTime: TimeSpan.Zero,
        Position: TimeSpan.Zero,
        TimelineUpdatedAt: DateTimeOffset.MinValue,
        SourceAppIconBytes: null);
}

internal sealed record IslandNotification(
    uint Id,
    string AppName,
    string Title,
    string Body,
    DateTimeOffset CreatedAt,
    byte[]? AppLogoBytes);

internal sealed record LocationSuggestion(
    string Name,
    string Admin1,
    string CountryCode,
    double Latitude,
    double Longitude)
{
    public string DisplayName =>
        !string.IsNullOrWhiteSpace(Admin1) && !string.Equals(Admin1, Name, StringComparison.OrdinalIgnoreCase)
            ? $"{Name}, {Admin1}"
            : (!string.IsNullOrWhiteSpace(CountryCode) ? $"{Name}, {CountryCode}" : Name);

    public string SecondaryLabel
    {
        get
        {
            bool hasAdmin = !string.IsNullOrWhiteSpace(Admin1) && !string.Equals(Admin1, Name, StringComparison.OrdinalIgnoreCase);
            bool hasCountry = !string.IsNullOrWhiteSpace(CountryCode);
            if (hasAdmin && hasCountry)
            {
                return $"{Admin1} · {CountryCode}";
            }
            return hasAdmin ? Admin1 : (hasCountry ? CountryCode : string.Empty);
        }
    }
}

internal sealed record WeatherInfo(
    bool HasData,
    string TemperatureText,
    string ConditionText,
    string LocationName,
    string Glyph,
    string AccentHex,
    int PrecipitationProbabilityPercent,
    string ApparentTempText,
    string MinMaxTempText,
    string HumidityText,
    string WindSpeedText)
{
    public static WeatherInfo Empty { get; } = new(
        HasData: false,
        TemperatureText: "?",
        ConditionText: "Definir local",
        LocationName: string.Empty,
        Glyph: "\uE1AA",
        AccentHex: "#A1A1AA",
        PrecipitationProbabilityPercent: 0,
        ApparentTempText: "--°",
        MinMaxTempText: "--° / --°",
        HumidityText: "--%",
        WindSpeedText: "-- km/h");
}
