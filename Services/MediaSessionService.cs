using System.Diagnostics;
using System.IO;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.WindowsRuntime;
using System.Text.Json;
using System.Text.Json.Serialization;
using Windows.Media;
using Windows.Media.Control;
using Windows.Storage;
using Windows.Storage.Streams;
using WinIsland.Interop;
using WinIsland.Models;

namespace WinIsland.Services;

/// <summary>
/// Event-driven native Windows SMTC (System Media Transport Controls) listener.
/// Supports local players (Spotify, Apple Music, TIDAL, browsers, etc.) and phone-sync bridges.
/// </summary>
internal sealed class MediaSessionService : IDisposable
{
    private GlobalSystemMediaTransportControlsSessionManager? _manager;
    private GlobalSystemMediaTransportControlsSession? _activeSession;
    private GlobalSystemMediaTransportControlsSession? _lastUpdatedSession;
    private readonly List<GlobalSystemMediaTransportControlsSession> _subscribedSessions = [];
    private readonly SemaphoreSlim _refreshGate = new(1, 1);
    private readonly HashSet<string> _likedTracks = new(StringComparer.Ordinal);
    private readonly string _likedTracksPath;
    private string _currentSourceAumid = string.Empty;
    private bool _disposed;

    public MediaInfo CurrentMedia { get; private set; } = MediaInfo.Empty;
    public event Action<MediaInfo>? MediaChanged;
    public event Action<string, bool>? TrackLikeChanged;

    public MediaSessionService()
    {
        _likedTracksPath = ResolveLikedTracksPath();
        LoadLikedTracks();
    }

    public async Task InitializeAsync()
    {
        try
        {
            _manager = await GlobalSystemMediaTransportControlsSessionManager.RequestAsync();
            _manager.CurrentSessionChanged += OnSessionsChanged;
            _manager.SessionsChanged += OnSessionsChanged;

            await RefreshAsync();
        }
        catch
        {
            PublishState(MediaInfo.Empty);
        }
    }

    public async Task TogglePlayPauseAsync()
    {
        var session = _activeSession;
        if (session is null)
        {
            return;
        }

        try
        {
            var playback = session.GetPlaybackInfo();
            var controls = playback?.Controls;
            bool isPlaying = playback?.PlaybackStatus == GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing;

            bool invoked = false;
            if (controls is null || controls.IsPlayPauseToggleEnabled)
            {
                invoked = await session.TryTogglePlayPauseAsync();
            }

            if (!invoked)
            {
                if (isPlaying && (controls?.IsPauseEnabled ?? true))
                {
                    await session.TryPauseAsync();
                }
                else if (!isPlaying && (controls?.IsPlayEnabled ?? true))
                {
                    await session.TryPlayAsync();
                }
                else
                {
                    await session.TryTogglePlayPauseAsync();
                }
            }
        }
        catch
        {
            // Ignore transient SMTC errors if target player closed.
        }
    }

    public async Task ToggleShuffleAsync()
    {
        var session = _activeSession;
        if (session is null)
        {
            return;
        }

        try
        {
            bool nextShuffle = !(CurrentMedia.IsShuffleActive);
            bool ok = await session.TryChangeShuffleActiveAsync(nextShuffle);
            if (ok)
            {
                await Task.Delay(120);
                await RefreshAsync();
            }
        }
        catch
        {
        }
    }

    public async Task CycleRepeatAsync()
    {
        var session = _activeSession;
        if (session is null)
        {
            return;
        }

        try
        {
            var nextMode = CurrentMedia.AutoRepeatMode switch
            {
                MediaPlaybackAutoRepeatMode.None => MediaPlaybackAutoRepeatMode.List,
                MediaPlaybackAutoRepeatMode.List => MediaPlaybackAutoRepeatMode.Track,
                _ => MediaPlaybackAutoRepeatMode.None
            };

            bool ok = await session.TryChangeAutoRepeatModeAsync(nextMode);
            if (ok)
            {
                await Task.Delay(120);
                await RefreshAsync();
            }
        }
        catch
        {
        }
    }

    public bool IsCurrentTrackLiked()
    {
        string key = CurrentMedia.TrackKey;
        return !string.IsNullOrEmpty(key) && _likedTracks.Contains(key);
    }

    public async Task<bool> ToggleLikeCurrentTrackAsync()
    {
        MediaInfo media = CurrentMedia;
        string key = media.TrackKey;
        if (string.IsNullOrEmpty(key))
        {
            return false;
        }

        bool isNowLiked;
        if (!_likedTracks.Add(key))
        {
            _likedTracks.Remove(key);
            isNowLiked = false;
        }
        else
        {
            isNowLiked = true;
        }

        SaveLikedTracks();
        TrackLikeChanged?.Invoke(key, isNowLiked);

        string aumid = _currentSourceAumid;
        if (IsSpotifySession(aumid, media.SourceAppName))
        {
            await Task.Run(() => TrySendSpotifyLikeShortcut(aumid, media));
        }

        return isNowLiked;
    }

    public async Task SkipNextAsync()
    {
        var session = _activeSession;
        if (session is null)
        {
            return;
        }

        try
        {
            await session.TrySkipNextAsync();
        }
        catch
        {
        }
    }

    public async Task SkipPreviousAsync()
    {
        var session = _activeSession;
        if (session is null)
        {
            return;
        }

        try
        {
            await session.TrySkipPreviousAsync();
        }
        catch
        {
        }
    }

    public async Task SeekAsync(TimeSpan position)
    {
        var session = _activeSession;
        if (session is null)
        {
            return;
        }

        try
        {
            await session.TryChangePlaybackPositionAsync(position.Ticks);
        }
        catch
        {
        }
    }

    public Task<bool> ActivateSourceAppAsync()
    {
        string aumid = _currentSourceAumid;
        MediaInfo media = CurrentMedia;
        if (!media.HasSession && string.IsNullOrWhiteSpace(aumid))
        {
            return Task.FromResult(false);
        }

        return Task.Run(() => TryActivateSourceApp(aumid, media));
    }

    private void OnSessionsChanged(GlobalSystemMediaTransportControlsSessionManager sender, object args)
    {
        _ = RefreshAsync();
    }

    private void OnPlaybackInfoChanged(GlobalSystemMediaTransportControlsSession sender, object args)
    {
        _ = RefreshAsync();
    }

    private void OnMediaPropertiesChanged(GlobalSystemMediaTransportControlsSession sender, object args)
    {
        _lastUpdatedSession = sender;
        _ = RefreshAsync();
    }

    private void OnTimelinePropertiesChanged(GlobalSystemMediaTransportControlsSession sender, object args)
    {
        _ = RefreshAsync();
    }

    private async Task RefreshAsync()
    {
        if (_disposed || _manager is null)
        {
            return;
        }

        await _refreshGate.WaitAsync();
        try
        {
            if (_disposed)
            {
                return;
            }

            var sessions = _manager.GetSessions();
            SyncSessionSubscriptions(sessions);

            var bestSession = SelectBestSession(_manager, sessions);
            _activeSession = bestSession;

            if (bestSession is null)
            {
                _currentSourceAumid = string.Empty;
                PublishState(MediaInfo.Empty);
                return;
            }

            var playback = bestSession.GetPlaybackInfo();
            var status = playback?.PlaybackStatus;
            bool isPlaying = status == GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing;
            var controls = playback?.Controls;
            bool canPlay = controls?.IsPlayEnabled ?? true;
            bool canPause = controls?.IsPauseEnabled ?? true;
            bool canToggle = controls?.IsPlayPauseToggleEnabled ?? true;
            bool canPrev = controls?.IsPreviousEnabled ?? true;
            bool canNext = controls?.IsNextEnabled ?? true;
            bool canSeek = controls?.IsPlaybackPositionEnabled ?? true;
            bool canShuffle = controls?.IsShuffleEnabled ?? false;
            bool isShuffleActive = playback?.IsShuffleActive ?? false;
            bool canRepeat = controls?.IsRepeatEnabled ?? false;
            MediaPlaybackAutoRepeatMode autoRepeatMode = playback?.AutoRepeatMode ?? MediaPlaybackAutoRepeatMode.None;
            MediaPlaybackType playbackType = MediaPlaybackType.Music;

            string rawTitle = string.Empty;
            string artist = string.Empty;
            string album = string.Empty;
            byte[]? thumbBytes = null;

            try
            {
                var props = await bestSession.TryGetMediaPropertiesAsync();
                if (props is not null)
                {
                    rawTitle = props.Title?.Trim() ?? string.Empty;
                    artist = props.Artist?.Trim() ?? string.Empty;
                    album = props.AlbumTitle?.Trim() ?? string.Empty;
                    playbackType = props.PlaybackType ?? MediaPlaybackType.Music;

                    if (string.IsNullOrEmpty(artist))
                    {
                        artist = props.AlbumArtist?.Trim() ?? string.Empty;
                    }

                    if (props.Thumbnail is not null)
                    {
                        thumbBytes = await ReadStreamBytesAsync(props.Thumbnail);
                    }
                }
            }
            catch
            {
                // Some browsers/apps occasionally throw while switching tracks.
            }

            TimeSpan startTime = TimeSpan.Zero;
            TimeSpan endTime = TimeSpan.Zero;
            TimeSpan position = TimeSpan.Zero;
            DateTimeOffset timelineUpdatedAt = DateTimeOffset.UtcNow;

            try
            {
                var timeline = bestSession.GetTimelineProperties();
                if (timeline is not null)
                {
                    startTime = timeline.StartTime;
                    endTime = timeline.EndTime;
                    position = timeline.Position;
                    timelineUpdatedAt = timeline.LastUpdatedTime.Year >= 2000
                        ? timeline.LastUpdatedTime
                        : DateTimeOffset.UtcNow;
                }
            }
            catch
            {
            }

            string aumid = bestSession.SourceAppUserModelId ?? string.Empty;
            _currentSourceAumid = aumid;
            bool isBridge = IsBridgeApp(aumid) && !string.IsNullOrWhiteSpace(rawTitle);
            NormalizeTrackAndArtist(ref rawTitle, ref artist);
            string sourceApp = FormatSourceAppName(aumid, artist);
            string title = string.IsNullOrEmpty(rawTitle) ? sourceApp : rawTitle;
            byte[]? sourceAppIconBytes = await AppIconResolver.ResolveFromAumidAsync(aumid, sizePx: 64);

            PublishState(new MediaInfo(
                HasSession: true,
                IsPlaying: isPlaying,
                IsBridgeSession: isBridge,
                Title: title,
                Artist: artist,
                AlbumTitle: album,
                SourceAppName: sourceApp,
                ThumbnailBytes: thumbBytes,
                StartTime: startTime,
                EndTime: endTime,
                Position: position,
                TimelineUpdatedAt: timelineUpdatedAt,
                SourceAppIconBytes: sourceAppIconBytes,
                SourceAumid: aumid,
                CanPlay: canPlay,
                CanPause: canPause,
                CanPlayPauseToggle: canToggle,
                CanPrevious: canPrev,
                CanNext: canNext,
                CanSeek: canSeek,
                CanShuffle: canShuffle,
                IsShuffleActive: isShuffleActive,
                CanRepeat: canRepeat,
                AutoRepeatMode: autoRepeatMode,
                PlaybackType: playbackType));
        }
        finally
        {
            _refreshGate.Release();
        }
    }

    private GlobalSystemMediaTransportControlsSession? SelectBestSession(
        GlobalSystemMediaTransportControlsSessionManager manager,
        IReadOnlyList<GlobalSystemMediaTransportControlsSession>? sessions)
    {
        if (sessions is null || sessions.Count == 0)
        {
            _lastUpdatedSession = null;
            return null;
        }

        // 1. Prioritize any session that is actively playing.
        foreach (var session in sessions)
        {
            if (GetStatus(session) == GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing)
            {
                return session;
            }
        }

        // 2. Prioritize the session that most recently pushed metadata (e.g. phone sync bridges like NectarLink).
        if (_lastUpdatedSession is not null &&
            ContainsSession(sessions, _lastUpdatedSession) &&
            IsSessionDisplayable(_lastUpdatedSession))
        {
            return _lastUpdatedSession;
        }

        // 3. Fall back to Windows' current active session (even if bridge reports Paused/Stopped/Opened).
        var current = manager.GetCurrentSession();
        if (current is not null && IsSessionDisplayable(current))
        {
            return current;
        }

        // 4. Fall back to any dedicated local music player or active bridge session.
        foreach (var session in sessions)
        {
            if (IsDedicatedMusicPlayer(session.SourceAppUserModelId) && IsSessionDisplayable(session))
            {
                return session;
            }
        }

        foreach (var session in sessions)
        {
            if (IsBridgeApp(session.SourceAppUserModelId) && IsSessionDisplayable(session))
            {
                return session;
            }
        }

        return null;
    }

    private static bool IsSessionDisplayable(GlobalSystemMediaTransportControlsSession session)
    {
        var status = GetStatus(session);
        if (status is null || status == GlobalSystemMediaTransportControlsSessionPlaybackStatus.Closed)
        {
            return false;
        }

        if (IsBridgeApp(session.SourceAppUserModelId))
        {
            return true;
        }

        return status == GlobalSystemMediaTransportControlsSessionPlaybackStatus.Paused;
    }

    private static GlobalSystemMediaTransportControlsSessionPlaybackStatus? GetStatus(
        GlobalSystemMediaTransportControlsSession session)
    {
        try
        {
            return session.GetPlaybackInfo()?.PlaybackStatus;
        }
        catch
        {
            return null;
        }
    }

    private static bool ContainsSession(
        IReadOnlyList<GlobalSystemMediaTransportControlsSession> sessions,
        GlobalSystemMediaTransportControlsSession target)
    {
        foreach (var s in sessions)
        {
            if (ReferenceEquals(s, target))
            {
                return true;
            }
        }
        return false;
    }

    private void SyncSessionSubscriptions(IReadOnlyList<GlobalSystemMediaTransportControlsSession>? sessions)
    {
        if (sessions is null || sessions.Count == 0)
        {
            ClearSubscriptions();
            return;
        }

        for (int i = _subscribedSessions.Count - 1; i >= 0; i--)
        {
            var existing = _subscribedSessions[i];
            if (!ContainsSession(sessions, existing))
            {
                existing.PlaybackInfoChanged -= OnPlaybackInfoChanged;
                existing.MediaPropertiesChanged -= OnMediaPropertiesChanged;
                existing.TimelinePropertiesChanged -= OnTimelinePropertiesChanged;
                _subscribedSessions.RemoveAt(i);
            }
        }

        foreach (var session in sessions)
        {
            if (!ContainsSession(_subscribedSessions, session))
            {
                session.PlaybackInfoChanged += OnPlaybackInfoChanged;
                session.MediaPropertiesChanged += OnMediaPropertiesChanged;
                session.TimelinePropertiesChanged += OnTimelinePropertiesChanged;
                _subscribedSessions.Add(session);
            }
        }
    }

    private void ClearSubscriptions()
    {
        foreach (var session in _subscribedSessions)
        {
            session.PlaybackInfoChanged -= OnPlaybackInfoChanged;
            session.MediaPropertiesChanged -= OnMediaPropertiesChanged;
            session.TimelinePropertiesChanged -= OnTimelinePropertiesChanged;
        }
        _subscribedSessions.Clear();
    }

    private sealed class WindowMatchState
    {
        public required List<string> ProcessTokens { get; init; }
        public required string TitleHint { get; init; }
        public required string ArtistHint { get; init; }
        public required string AppNameHint { get; init; }
        public required uint SelfPid { get; init; }
        public nint BestHwnd;
        public int BestScore;
    }

    private static unsafe bool TryActivateSourceApp(string aumid, MediaInfo media)
    {
        bool isPackagedAumid = aumid.Contains('!');
        bool isDedicatedPlayer = IsDedicatedMusicPlayer(aumid);

        if (TryFindMatchingWindow(aumid, media, out nint matchedHwnd, out bool titleMatched) &&
            (!isPackagedAumid || titleMatched || isDedicatedPlayer))
        {
            return BringWindowToForeground(matchedHwnd);
        }

        if (!string.IsNullOrWhiteSpace(aumid) && TryActivateApplicationByAumid(aumid))
        {
            return true;
        }

        if (matchedHwnd != 0)
        {
            return BringWindowToForeground(matchedHwnd);
        }

        if (!string.IsNullOrWhiteSpace(aumid) && AppIconResolver.TryResolveExePath(aumid, out string exePath))
        {
            try
            {
                Process.Start(new ProcessStartInfo(exePath) { UseShellExecute = true });
                return true;
            }
            catch
            {
            }
        }

        return false;
    }

    private static unsafe bool TryFindMatchingWindow(string aumid, MediaInfo media, out nint bestHwnd, out bool titleMatched)
    {
        bestHwnd = 0;
        titleMatched = false;

        List<string> tokens = BuildProcessMatchTokens(aumid, media.SourceAppName);
        string titleHint = media.Title?.Trim() ?? string.Empty;
        string artistHint = media.Artist?.Trim() ?? string.Empty;
        string appNameHint = media.SourceAppName?.Trim() ?? string.Empty;
        if (tokens.Count == 0 && titleHint.Length < 3)
        {
            return false;
        }

        var state = new WindowMatchState
        {
            ProcessTokens = tokens,
            TitleHint = titleHint,
            ArtistHint = artistHint,
            AppNameHint = appNameHint,
            SelfPid = (uint)Environment.ProcessId
        };

        GCHandle handle = GCHandle.Alloc(state);
        try
        {
            NativeMethods.EnumWindows(&EnumWindowCallback, GCHandle.ToIntPtr(handle));
        }
        finally
        {
            handle.Free();
        }

        bestHwnd = state.BestHwnd;
        titleMatched = state.BestScore >= 1500;
        return bestHwnd != 0;
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static unsafe int EnumWindowCallback(nint hwnd, nint lParam)
    {
        if (lParam == 0 || !NativeMethods.IsWindowVisible(hwnd) || NativeMethods.GetWindow(hwnd, NativeMethods.GW_OWNER) != 0)
        {
            return 1;
        }

        if (GCHandle.FromIntPtr(lParam).Target is not WindowMatchState state)
        {
            return 1;
        }

        NativeMethods.GetWindowThreadProcessId(hwnd, out uint pid);
        if (pid == 0 || pid == state.SelfPid)
        {
            return 1;
        }

        int len = NativeMethods.GetWindowTextLengthW(hwnd);
        if (len <= 0 || len > 512)
        {
            return 1;
        }

        string title;
        char* buffer = stackalloc char[len + 1];
        int copied = NativeMethods.GetWindowTextW(hwnd, buffer, len + 1);
        if (copied <= 0)
        {
            return 1;
        }
        title = new string(buffer, 0, copied);

        string procName = string.Empty;
        try
        {
            using var proc = Process.GetProcessById((int)pid);
            procName = proc.ProcessName;
        }
        catch
        {
            return 1;
        }

        int score = 0;
        foreach (string token in state.ProcessTokens)
        {
            if (procName.Equals(token, StringComparison.OrdinalIgnoreCase))
            {
                score = Math.Max(score, 1000);
            }
            else if (procName.Contains(token, StringComparison.OrdinalIgnoreCase))
            {
                score = Math.Max(score, 850);
            }
        }

        if (score == 0 && procName.Equals("ApplicationFrameHost", StringComparison.OrdinalIgnoreCase))
        {
            if ((!string.IsNullOrEmpty(state.AppNameHint) && title.Contains(state.AppNameHint, StringComparison.OrdinalIgnoreCase)) ||
                (state.TitleHint.Length >= 3 && title.Contains(state.TitleHint, StringComparison.OrdinalIgnoreCase)))
            {
                score = 950;
            }
        }

        if (score == 0)
        {
            return 1;
        }

        if (state.TitleHint.Length >= 3 && title.Contains(state.TitleHint, StringComparison.OrdinalIgnoreCase))
        {
            score += 600;
        }
        else if (state.ArtistHint.Length >= 3 && title.Contains(state.ArtistHint, StringComparison.OrdinalIgnoreCase))
        {
            score += 350;
        }
        else if (!string.IsNullOrEmpty(state.AppNameHint) && title.Contains(state.AppNameHint, StringComparison.OrdinalIgnoreCase))
        {
            score += 150;
        }

        if (!NativeMethods.IsIconic(hwnd))
        {
            score += 40;
        }

        if (score > state.BestScore)
        {
            state.BestScore = score;
            state.BestHwnd = hwnd;
        }

        return 1;
    }

    private static List<string> BuildProcessMatchTokens(string aumid, string appName)
    {
        var tokens = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        void AddToken(string? raw)
        {
            if (string.IsNullOrWhiteSpace(raw))
            {
                return;
            }

            string clean = raw.Trim();
            if (clean.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
            {
                clean = Path.GetFileNameWithoutExtension(clean);
            }

            if (clean.Length >= 2)
            {
                tokens.Add(clean);
            }
        }

        string trimmed = aumid.Trim();
        if (trimmed.Length > 0)
        {
            int bang = trimmed.IndexOf('!');
            if (bang >= 0)
            {
                if (bang + 1 < trimmed.Length)
                {
                    AddToken(trimmed[(bang + 1)..]);
                }

                string pkg = trimmed[..bang];
                int underscore = pkg.IndexOf('_');
                if (underscore > 0)
                {
                    pkg = pkg[..underscore];
                }
                int dot = pkg.LastIndexOf('.');
                AddToken(dot >= 0 && dot + 1 < pkg.Length ? pkg[(dot + 1)..] : pkg);
            }
            else if (trimmed.Contains('\\') || trimmed.Contains('/'))
            {
                AddToken(Path.GetFileNameWithoutExtension(trimmed));
            }
            else
            {
                AddToken(trimmed);
            }
        }

        string lower = trimmed.ToLowerInvariant();
        if (lower.Contains("msedge")) tokens.Add("msedge");
        if (lower.Contains("chrome")) tokens.Add("chrome");
        if (lower.Contains("firefox")) tokens.Add("firefox");
        if (lower.Contains("brave")) tokens.Add("brave");
        if (lower.Contains("opera")) tokens.Add("opera");
        if (lower.Contains("vivaldi")) tokens.Add("vivaldi");
        if (lower.Contains("arc")) tokens.Add("Arc");
        if (lower.Contains("zen")) tokens.Add("zen");
        if (lower.Contains("spotify")) tokens.Add("spotify");
        if (lower.Contains("vlc")) tokens.Add("vlc");
        if (lower.Contains("tidal")) tokens.Add("TIDAL");
        if (lower.Contains("deezer")) tokens.Add("Deezer");
        if (lower.Contains("foobar")) tokens.Add("foobar2000");
        if (lower.Contains("musicbee")) tokens.Add("MusicBee");
        if (lower.Contains("aimp")) tokens.Add("AIMP");
        if (lower.Contains("applemusic")) tokens.Add("AppleMusic");
        if (lower.Contains("zunemusic") || lower.Contains("mediaplayer")) tokens.Add("Microsoft.Media.Player");

        if (!string.IsNullOrWhiteSpace(appName))
        {
            string compact = appName.Replace(" ", string.Empty, StringComparison.Ordinal);
            if (compact.Length >= 3 && !compact.Equals("Mídiaexterna", StringComparison.OrdinalIgnoreCase))
            {
                AddToken(compact);
            }
        }

        return [.. tokens];
    }

    private static bool BringWindowToForeground(nint hwnd)
    {
        try
        {
            if (NativeMethods.IsIconic(hwnd))
            {
                NativeMethods.ShowWindow(hwnd, NativeMethods.SW_RESTORE);
                Thread.Sleep(35);
            }
            else
            {
                NativeMethods.ShowWindow(hwnd, NativeMethods.SW_SHOW);
            }

            nint currentFg = NativeMethods.GetForegroundWindow();
            uint fgThread = currentFg != 0 ? NativeMethods.GetWindowThreadProcessId(currentFg, out _) : 0;
            uint targetThread = NativeMethods.GetWindowThreadProcessId(hwnd, out _);
            uint selfThread = NativeMethods.GetCurrentThreadId();

            bool attachedFg = fgThread != 0 && fgThread != selfThread && NativeMethods.AttachThreadInput(selfThread, fgThread, true);
            bool attachedTarget = targetThread != 0 && targetThread != selfThread && targetThread != fgThread && NativeMethods.AttachThreadInput(selfThread, targetThread, true);

            try
            {
                NativeMethods.BringWindowToTop(hwnd);
                return NativeMethods.SetForegroundWindow(hwnd);
            }
            finally
            {
                if (attachedTarget)
                {
                    NativeMethods.AttachThreadInput(selfThread, targetThread, false);
                }
                if (attachedFg)
                {
                    NativeMethods.AttachThreadInput(selfThread, fgThread, false);
                }
            }
        }
        catch
        {
            return false;
        }
    }

    private static unsafe bool TryActivateApplicationByAumid(string aumid)
    {
        int coInitHr = NativeMethods.CoInitializeEx(0, 0x2); // COINIT_APARTMENTTHREADED
        bool shouldUninit = coInitHr >= 0;
        nint managerPtr = 0;

        try
        {
            Guid clsid = new("45BA127D-10A8-46EA-8AB7-56EA9078943C"); // CLSID_ApplicationActivationManager
            Guid iid = new("2E941141-7F97-4756-BA1D-9DECDE894A3D");   // IID_IApplicationActivationManager

            int hr = NativeMethods.CoCreateInstance(ref clsid, 0, NativeMethods.CLSCTX_LOCAL_SERVER, ref iid, out managerPtr);
            if (hr < 0 || managerPtr == 0)
            {
                return false;
            }

            nint* vtable = *(nint**)managerPtr;
            var activateApplication = (delegate* unmanaged[Stdcall]<nint, char*, char*, uint, uint*, int>)vtable[3];

            fixed (char* pAumid = aumid)
            {
                uint pid = 0;
                int activateHr = activateApplication(managerPtr, pAumid, null, 0, &pid);
                return activateHr >= 0;
            }
        }
        catch
        {
            return false;
        }
        finally
        {
            if (managerPtr != 0)
            {
                nint* vtable = *(nint**)managerPtr;
                ((delegate* unmanaged[Stdcall]<nint, uint>)vtable[2])(managerPtr);
            }

            if (shouldUninit)
            {
                NativeMethods.CoUninitialize();
            }
        }
    }

    private void PublishState(MediaInfo state)
    {
        CurrentMedia = state;
        MediaChanged?.Invoke(state);
    }

    private static async Task<byte[]?> ReadStreamBytesAsync(IRandomAccessStreamReference streamRef)
    {
        try
        {
            using var stream = await streamRef.OpenReadAsync();
            if (stream.Size == 0 || stream.Size > 8 * 1024 * 1024)
            {
                return null;
            }

            var buffer = new byte[stream.Size];
            await stream.ReadAsync(buffer.AsBuffer(), (uint)buffer.Length, InputStreamOptions.None);
            return buffer;
        }
        catch
        {
            return null;
        }
    }

    private static bool IsBridgeApp(string? aumid)
    {
        if (string.IsNullOrWhiteSpace(aumid))
        {
            return true;
        }

        string lower = aumid.ToLowerInvariant();
        if (lower.Contains("nectar") ||
            lower.Contains("phonelink") ||
            lower.Contains("yourphone") ||
            lower.Contains("kdeconnect") ||
            lower.Contains("airplay") ||
            lower.Contains("scrcpy"))
        {
            return true;
        }

        return !IsKnownLocalPlayer(lower);
    }

    private static bool IsKnownLocalPlayer(string lowerAumid) =>
        lowerAumid.Contains("spotify") ||
        lowerAumid.Contains("msedge") ||
        lowerAumid.Contains("chrome") ||
        lowerAumid.Contains("firefox") ||
        lowerAumid.Contains("brave") ||
        lowerAumid.Contains("opera") ||
        lowerAumid.Contains("vivaldi") ||
        lowerAumid.Contains("arc") ||
        lowerAumid.Contains("zen") ||
        lowerAumid.Contains("vlc") ||
        lowerAumid.Contains("zunemusic") ||
        lowerAumid.Contains("mediaplayer") ||
        lowerAumid.Contains("applemusic") ||
        lowerAumid.Contains("itunes") ||
        lowerAumid.Contains("tidal") ||
        lowerAumid.Contains("youtube") ||
        lowerAumid.Contains("discord") ||
        lowerAumid.Contains("foobar") ||
        lowerAumid.Contains("musicbee") ||
        lowerAumid.Contains("potplayer") ||
        lowerAumid.Contains("mpc-hc") ||
        lowerAumid.Contains("mpc-be") ||
        lowerAumid.Contains("mpv") ||
        lowerAumid.Contains("deezer") ||
        lowerAumid.Contains("qobuz") ||
        lowerAumid.Contains("amazonmusic") ||
        lowerAumid.Contains("soundcloud") ||
        lowerAumid.Contains("aimp") ||
        lowerAumid.Contains("winamp");

    private static bool IsDedicatedMusicPlayer(string? aumid)
    {
        if (string.IsNullOrWhiteSpace(aumid))
        {
            return false;
        }

        string lower = aumid.ToLowerInvariant();
        return lower.Contains("spotify") ||
               lower.Contains("applemusic") ||
               lower.Contains("itunes") ||
               lower.Contains("tidal") ||
               lower.Contains("deezer") ||
               lower.Contains("qobuz") ||
               lower.Contains("amazonmusic") ||
               lower.Contains("youtubemusic") ||
               lower.Contains("musicbee") ||
               lower.Contains("foobar") ||
               lower.Contains("aimp") ||
               lower.Contains("zunemusic") ||
               lower.Contains("mediaplayer");
    }

    private static bool IsSpotifySession(string? aumid, string? sourceAppName) =>
        (!string.IsNullOrWhiteSpace(aumid) && aumid.Contains("spotify", StringComparison.OrdinalIgnoreCase)) ||
        (!string.IsNullOrWhiteSpace(sourceAppName) && sourceAppName.Equals("Spotify", StringComparison.OrdinalIgnoreCase));

    private static void NormalizeTrackAndArtist(ref string rawTitle, ref string artist)
    {
        if (artist.EndsWith(" - Topic", StringComparison.OrdinalIgnoreCase))
        {
            artist = artist[..^8].Trim();
        }

        if (rawTitle.EndsWith(" - YouTube", StringComparison.OrdinalIgnoreCase))
        {
            rawTitle = rawTitle[..^10].Trim();
        }
        else if (rawTitle.EndsWith(" | Spotify", StringComparison.OrdinalIgnoreCase))
        {
            rawTitle = rawTitle[..^10].Trim();
        }

        if (string.IsNullOrWhiteSpace(artist) && !string.IsNullOrWhiteSpace(rawTitle))
        {
            int sep = rawTitle.IndexOf(" - ", StringComparison.Ordinal);
            if (sep > 1 && sep + 3 < rawTitle.Length)
            {
                string candidateArtist = rawTitle[..sep].Trim();
                string candidateTitle = rawTitle[(sep + 3)..].Trim();
                if (!string.IsNullOrWhiteSpace(candidateArtist) && !string.IsNullOrWhiteSpace(candidateTitle))
                {
                    artist = candidateArtist;
                    rawTitle = candidateTitle;
                }
            }
        }
    }

    private static void TrySendSpotifyLikeShortcut(string aumid, MediaInfo media)
    {
        try
        {
            if (!TryFindMatchingWindow(aumid, media, out nint spotifyHwnd, out _) || spotifyHwnd == 0)
            {
                return;
            }

            nint prevFg = NativeMethods.GetForegroundWindow();
            bool wasIconic = NativeMethods.IsIconic(spotifyHwnd);

            if (!BringWindowToForeground(spotifyHwnd))
            {
                return;
            }

            Thread.Sleep(wasIconic ? 90 : 40);

            try
            {
                NativeMethods.keybd_event(NativeMethods.VK_MENU, 0, 0, 0);
                NativeMethods.keybd_event(NativeMethods.VK_SHIFT, 0, 0, 0);
                NativeMethods.keybd_event(NativeMethods.VK_B, 0, 0, 0);
                Thread.Sleep(25);
            }
            finally
            {
                NativeMethods.keybd_event(NativeMethods.VK_B, 0, NativeMethods.KEYEVENTF_KEYUP, 0);
                NativeMethods.keybd_event(NativeMethods.VK_SHIFT, 0, NativeMethods.KEYEVENTF_KEYUP, 0);
                NativeMethods.keybd_event(NativeMethods.VK_MENU, 0, NativeMethods.KEYEVENTF_KEYUP, 0);
            }

            Thread.Sleep(45);

            if (wasIconic)
            {
                NativeMethods.ShowWindow(spotifyHwnd, NativeMethods.SW_MINIMIZE);
            }

            if (prevFg != 0 && prevFg != spotifyHwnd)
            {
                BringWindowToForeground(prevFg);
            }
        }
        catch
        {
        }
    }

    private static string ResolveLikedTracksPath()
    {
        string folder;
        try
        {
            folder = ApplicationData.Current.LocalFolder.Path;
        }
        catch
        {
            folder = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "WinIsland");
        }

        Directory.CreateDirectory(folder);
        return Path.Combine(folder, "liked_tracks.json");
    }

    private void LoadLikedTracks()
    {
        try
        {
            if (!File.Exists(_likedTracksPath))
            {
                return;
            }

            string json = File.ReadAllText(_likedTracksPath);
            var list = JsonSerializer.Deserialize(json, LikedTracksJsonContext.Default.ListString);
            if (list is null)
            {
                return;
            }

            foreach (string key in list)
            {
                if (!string.IsNullOrWhiteSpace(key))
                {
                    _likedTracks.Add(key);
                }
            }
        }
        catch
        {
        }
    }

    private void SaveLikedTracks()
    {
        try
        {
            List<string> snapshot = [.. _likedTracks];
            if (snapshot.Count > 1000)
            {
                snapshot = snapshot.GetRange(snapshot.Count - 1000, 1000);
            }

            string json = JsonSerializer.Serialize(snapshot, LikedTracksJsonContext.Default.ListString);
            File.WriteAllText(_likedTracksPath, json);
        }
        catch
        {
        }
    }

    private static string FormatSourceAppName(string? aumid, string artist)
    {
        if (string.IsNullOrWhiteSpace(aumid))
        {
            return artist.Contains(" on ", StringComparison.OrdinalIgnoreCase)
                ? "Dispositivo móvel"
                : "Mídia externa";
        }

        string lower = aumid.ToLowerInvariant();
        if (lower.Contains("nectar")) return "NectarLink";
        if (lower.Contains("yourphone") || lower.Contains("phonelink")) return "Vincular ao Celular";
        if (lower.Contains("kdeconnect")) return "KDE Connect";
        if (lower.Contains("spotify")) return "Spotify";
        if (lower.Contains("youtubemusic")) return "YouTube Music";
        if (lower.Contains("msedge")) return "Edge";
        if (lower.Contains("chrome")) return "Chrome";
        if (lower.Contains("firefox")) return "Firefox";
        if (lower.Contains("brave")) return "Brave";
        if (lower.Contains("opera")) return "Opera";
        if (lower.Contains("vivaldi")) return "Vivaldi";
        if (lower.Contains("vlc")) return "VLC";
        if (lower.Contains("zunemusic") || lower.Contains("mediaplayer")) return "Media Player";
        if (lower.Contains("applemusic")) return "Apple Music";
        if (lower.Contains("tidal")) return "TIDAL";
        if (lower.Contains("deezer")) return "Deezer";
        if (lower.Contains("qobuz")) return "Qobuz";
        if (lower.Contains("amazonmusic")) return "Amazon Music";
        if (lower.Contains("soundcloud")) return "SoundCloud";
        if (lower.Contains("foobar")) return "foobar2000";
        if (lower.Contains("musicbee")) return "MusicBee";
        if (lower.Contains("aimp")) return "AIMP";
        if (lower.Contains("youtube")) return "YouTube";
        if (lower.Contains("discord")) return "Discord";

        string cleaned = aumid;
        int bang = cleaned.LastIndexOf('!');
        if (bang >= 0 && bang + 1 < cleaned.Length)
        {
            cleaned = cleaned[(bang + 1)..];
        }

        if (cleaned.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
        {
            cleaned = cleaned[..^4];
        }

        int dot = cleaned.LastIndexOf('.');
        if (dot >= 0 && dot + 1 < cleaned.Length)
        {
            cleaned = cleaned[(dot + 1)..];
        }

        return string.IsNullOrWhiteSpace(cleaned) ? "Mídia externa" : cleaned;
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }
        _disposed = true;

        ClearSubscriptions();
        _activeSession = null;
        _lastUpdatedSession = null;

        if (_manager is not null)
        {
            _manager.CurrentSessionChanged -= OnSessionsChanged;
            _manager.SessionsChanged -= OnSessionsChanged;
            _manager = null;
        }

        _refreshGate.Dispose();
    }
}

[JsonSerializable(typeof(List<string>))]
internal sealed partial class LikedTracksJsonContext : JsonSerializerContext
{
}
