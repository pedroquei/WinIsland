using System.Diagnostics;
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Animation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Avalonia.Styling;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Windows.Graphics;
using Windows.Media;
using WinIsland.Helpers;
using WinIsland.Interop;
using WinIsland.Models;
using WinIsland.Services;

namespace WinIsland;

public sealed partial class MainWindow : Window
{
    private const double OverlayWidthDip = 780;
    private const double OverlayHeightDip = 520;
    private const double FloatingTopOffsetDip = 10;
    private const double NotchTopOffsetDip = 0;
    private const double TopEventStackGapDip = 8;
    private const double HiddenOffsetY = -96;
    private const double SatelliteSizeDip = 38;
    private const double SatelliteGapDip = 8;

    private const double ClockPillWidth = 264;
    private const double ClockPillHeight = 56;
    private const double MediaPillCompactWidth = 324;
    private const double MediaPillCompactHeight = 56;
    private const double MediaPillExpandedWidth = 408;
    private const double MediaPillExpandedHeight = 194;
    private const double MediaPillLyricsExpandedWidth = 704;
    private const double MediaPillLyricsExpandedHeight = 210;
    private const double WeatherPillWidth = 392;
    private const double WeatherDetailsHeight = 156;
    private const double CalendarPillWidth = 344;
    private const double CalendarPillBaseHeight = 234;
    private const double ControlCenterPillWidth = 408;
    private const double ControlCenterPillHeight = 240;
    private const double ControlCenterCompactHeight = 200;
    private const double WeatherSearchBaseHeight = 116;
    private const double WeatherSuggestionRowHeight = 38;
    private const double SystemEventPillWidth = 326;
    private const double SystemEventPillHeight = 58;
    private const double NotificationPillWidth = 396;
    private const double NotificationPillHeight = 114;

    private const nuint SubclassId = 1;
    private static MainWindow? _subclassTarget;

    private static readonly SolidColorBrush MutedTextBrush = new(Color.FromArgb(0xFF, 0xA1, 0xA1, 0xAA));
    private static readonly SolidColorBrush DefaultEqBar1Brush = new(Color.FromArgb(0xFF, 0x34, 0xD3, 0x99));
    private static readonly SolidColorBrush DefaultEqBar2Brush = new(Color.FromArgb(0xFF, 0x2D, 0xD4, 0xBF));
    private static readonly SolidColorBrush DefaultEqBar3Brush = new(Color.FromArgb(0xFF, 0x34, 0xD3, 0x99));
    private static readonly SolidColorBrush DefaultEqBar4Brush = new(Color.FromArgb(0xFF, 0x10, 0xB9, 0x81));

    private nint _hwnd;
    private IslandBlurOverlay? _blurOverlay;
    private readonly List<IslandBlurOverlay.BlurShapeRect> _blurShapes = new(4);
    private bool _isMainBlurSuspended;
    private bool _isTopEventBlurSuspended;

    private readonly SettingsService _settingsService = new();
    private readonly MediaSessionService _mediaService = new();
    private readonly LyricsService _lyricsService = new();
    private readonly NotificationService _notificationService = new();
    private readonly SystemEventsService _systemEventsService;
    private readonly WeatherService _weatherService;
    private readonly ControlCenterService _controlCenterService = new();
    private readonly VoiceRecorderService _voiceRecorderService;
    private readonly WebcamTriggerService _webcamTrigger;
    private TrayIconManager? _trayIcon;

    private readonly DispatcherTimer _clockTimer;
    private readonly DispatcherTimer _alertDismissTimer;
    private readonly DispatcherTimer _systemEventDismissTimer;
    private readonly DispatcherTimer _weatherSearchTimer;
    private readonly DispatcherTimer _mediaTimelineTimer;
    private readonly DispatcherTimer _handlePreviewTimer;
    private CancellationTokenSource? _weatherSearchCts;

    private CancellationTokenSource? _pillAnimCts;
    private CancellationTokenSource? _pillDimAnimCts;
    private CancellationTokenSource? _panelTransCts;
    private CancellationTokenSource? _topEventAnimCts;
    private CancellationTokenSource? _topEventDimCts;
    private CancellationTokenSource? _leftSatAnimCts;
    private CancellationTokenSource? _rightSatAnimCts;
    private CancellationTokenSource? _marqueeCts;
    private CancellationTokenSource? _compactMarqueeCts;
    private CancellationTokenSource? _eqAnimCts;
    private CancellationTokenSource? _discSpinCts;
    private CancellationTokenSource? _mediaTimelineCts;
    private CancellationTokenSource? _mediaThumbHoverCts;
    private CancellationTokenSource? _controlPageAnimCts;
    private CancellationTokenSource? _sysEventAnimCts;
    private CancellationTokenSource? _coverBounceCts;
    private CancellationTokenSource? _lyricsFetchCts;
    private CancellationTokenSource? _likeAnimCts;

    private IslandDisplayMode _currentMode = IslandDisplayMode.Hidden;
    private Control? _currentActivePanel;
    private MediaInfo _currentMedia = MediaInfo.Empty;
    private TrackLyrics _currentLyrics = TrackLyrics.Empty();
    private string _lyricsTrackKey = string.Empty;
    private bool _isLyricsPaneOpen;
    private readonly List<(Button RowButton, TextBlock RowText, TimeSpan? Timestamp)> _lyricRowEntries = [];
    private int _activeLyricIndex = -1;
    private MediaAdaptivePalette? _mediaPalette;
    private Color? _wallpaperAccentColor;
    private byte[]? _lastArtworkBytes;
    private int _mediaArtSeq;
    private byte[]? _lastMediaAppIconBytes;
    private int _mediaAppIconSeq;
    private IslandNotification? _activeNotification;
    private SystemEventAlert? _activeSystemEvent;
    private readonly Queue<SystemEventAlert> _pendingSystemEvents = new();
    private int _islandAnimSeq;
    private int _topEventAnimSeq;
    private bool _isTopEventVisible;

    private bool? _pendingSlideFromLeft;

    private bool _isCursorEngaged;
    private bool _isPointerOverPill;
    private bool _isManualToggleVisible;
    private bool _keepMediaWhileEngaged;
    private bool _isMediaExpanded;
    private bool _isProgressTrackHovered;
    private bool _isClickThrough = true;
    private double _targetPillWidth = ClockPillWidth;
    private double _targetPillHeight = ClockPillHeight;
    private double _currentCornerRadius = 28;
    private bool _isEqualizerRunning;
    private bool _isDiscSpinning;
    private bool _leftSatelliteVisible;
    private bool _rightSatelliteVisible;
    private bool _isLeftSatelliteBlurReady;
    private bool _isRightSatelliteBlurReady;
    private int _leftSatelliteBlurSeq;
    private int _rightSatelliteBlurSeq;
    private bool _isSatelliteMorphBlurSuspended;
    private int _satelliteMorphSeq;
    private double _lastSatelliteSideOffsetX;
    private double _currentSatelliteSizeDip = SatelliteSizeDip;
    private double _leftSatelliteTopOffsetDip = 8;
    private double _rightSatelliteTopOffsetDip = 8;
    private string _lastMarqueeTitle = string.Empty;
    private double _lastMarqueeViewportWidth;
    private string _lastCompactMarqueeTitle = string.Empty;
    private double _lastCompactMarqueeViewportWidth;
    private bool _isEnforcingTopMost;
    private bool _isWeatherPageOpen;
    private bool _isWeatherEditingLocation;
    private bool _isCalendarPageOpen;
    private bool _isControlCenterOpen;
    private bool _calendarOpenedFromControlCenter;
    private bool _weatherOpenedFromControlCenter;
    private bool _isPrintCaptureHiding;
    private DateTime _displayedCalendarMonth = new(DateTime.Today.Year, DateTime.Today.Month, 1);
    private int _controlCenterPage;
    private bool _isSyncingControlSliders;
    private bool _isWeatherBoxHovered;
    private bool _isWeatherBoxFocused;
    private bool _isSyncingWeatherBox;
    private int _weatherSuggestionCount;
    private bool _isClosing;
    private bool _isAppearancePreviewPinned;
    private bool _isHandlePreviewPinned;
    private bool _lastAlwaysVisible;
    private SettingsWindow? _settingsWindow;
    private OnboardingWindow? _onboardingWindow;

    // Swipe / drag gesture tracking
    private bool _isPointerTracking;
    private bool _isDraggingHorizontally;
    private bool _swipeTriggeredDuringDrag;
    private IPointer? _trackedPointer;
    private Point _pointerPressPoint;
    private DateTime _lastWheelPageSwitchUtc = DateTime.MinValue;

    public unsafe MainWindow()
    {
        InitializeComponent();

        try
        {
            using var iconStream = AssetLoader.Open(new Uri("avares://WinIsland/Assets/AppIcon.ico"));
            Icon = new WindowIcon(iconStream);
        }
        catch
        {
        }

        _subclassTarget = this;
        RenderOptions.SetTextRenderingMode(this, TextRenderingMode.Antialias);

        // Prepare RenderTransform chains on animated containers
        AnimHelper.EnsureTransforms(IslandPillContainer, out var pillTt, out var pillSt, out _);
        pillTt.Y = HiddenOffsetY;
        pillSt.ScaleX = 0.86;
        pillSt.ScaleY = 0.74;
        IslandPillContainer.Opacity = 0;
        IslandPillContainer.IsVisible = false;

        AnimHelper.EnsureTransforms(PillContentHost, out _, out _, out _);
        AnimHelper.EnsureTransforms(LeftSatelliteContainer, out var lTt, out var lSt, out _);
        lTt.X = -160;
        lTt.Y = HiddenOffsetY;
        lSt.ScaleX = 0.4;
        lSt.ScaleY = 0.4;
        LeftSatelliteContainer.Opacity = 0;
        LeftSatelliteContainer.IsVisible = false;

        AnimHelper.EnsureTransforms(RightSatelliteContainer, out var rTt, out var rSt, out _);
        rTt.X = 160;
        rTt.Y = HiddenOffsetY;
        rSt.ScaleX = 0.4;
        rSt.ScaleY = 0.4;
        RightSatelliteContainer.Opacity = 0;
        RightSatelliteContainer.IsVisible = false;

        AnimHelper.EnsureTransforms(LeftSatelliteDiscIcon, out _, out _, out _);
        AnimHelper.EnsureTransforms(MediaTitleTrack, out _, out _, out _);
        AnimHelper.EnsureTransforms(CompactMediaTitleTrack, out _, out _, out _);

        AnimHelper.EnsureTransforms(MediaProgressFill, out _, out var fillSt, out _);
        fillSt.ScaleX = 0;

        AnimHelper.EnsureTransforms(MediaProgressThumb, out _, out var thumbSt, out _);
        thumbSt.ScaleX = 0.4;
        thumbSt.ScaleY = 0.4;
        MediaProgressThumb.Opacity = 0;

        AnimHelper.EnsureTransforms(SystemEventIconBadge, out _, out _, out _);
        AnimHelper.EnsureTransforms(SystemEventBatteryFill, out _, out _, out _);

        AnimHelper.EnsureTransforms(TopEventContainer, out var teTt, out var teSt, out _);
        teTt.Y = HiddenOffsetY;
        teSt.ScaleX = 0.65;
        teSt.ScaleY = 0.65;
        TopEventContainer.Opacity = 0;
        TopEventContainer.IsVisible = false;
        AnimHelper.EnsureTransforms(SystemEventView, out _, out _, out _);
        SystemEventView.Opacity = 0;

        foreach (var panel in new Control[]
        {
            ClockView, MediaView, WeatherView, CalendarView, ControlCenterView, NotificationView,
            ControlShortcutsPage1, ControlShortcutsPage2
        })
        {
            AnimHelper.EnsureTransforms(panel, out _, out _, out _);
        }

        foreach (var eq in new[] { EqBar1, EqBar2, EqBar3, EqBar4 })
        {
            AnimHelper.EnsureTransforms(eq, out _, out var eqSt, out _);
            eqSt.ScaleY = 0.3;
        }

        _systemEventsService = new SystemEventsService(_settingsService);
        _systemEventsService.EventTriggered += OnSystemEventTriggered;

        _weatherService = new WeatherService(_settingsService);
        _weatherService.WeatherUpdated += OnWeatherUpdated;

        _voiceRecorderService = new VoiceRecorderService();
        _voiceRecorderService.StateChanged += OnVoiceRecorderStateChanged;

        _webcamTrigger = new WebcamTriggerService(
            GetVisibleHitBounds,
            GetPrimaryScreenBounds,
            () => _currentMode != IslandDisplayMode.Hidden || _isTopEventVisible,
            GetDpiScale);
        _webcamTrigger.EngagementChanged += OnCursorEngagementChanged;
        _webcamTrigger.PointerOverPillChanged += OnPointerOverPillChanged;
        _webcamTrigger.ClickedOutsideInteractiveArea += OnClickedOutsideIsland;
        _webcamTrigger.EnsureTopMostTick += () => EnsureAlwaysOnTop(force: false);

        _clockTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        _clockTimer.Tick += (_, _) => UpdateClockDisplay();

        _alertDismissTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(_settingsService.Current.AlertDurationSeconds) };
        _alertDismissTimer.Tick += OnAlertTimeout;

        _systemEventDismissTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(_settingsService.Current.StatusAlertDurationSeconds) };
        _systemEventDismissTimer.Tick += OnSystemEventTimeout;

        _weatherSearchTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(280) };
        _weatherSearchTimer.Tick += (_, _) =>
        {
            _weatherSearchTimer.Stop();
            _ = SearchPillWeatherLocationsAsync();
        };

        _mediaTimelineTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(180) };
        _mediaTimelineTimer.Tick += (_, _) =>
        {
            UpdateMediaElapsedText();
            if (_isLyricsPaneOpen && _currentLyrics.IsSynced)
            {
                UpdateLyricsHighlight(forceScroll: false);
            }
        };

        _handlePreviewTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(2600) };
        _handlePreviewTimer.Tick += (_, _) =>
        {
            _handlePreviewTimer.Stop();
            _isHandlePreviewPinned = false;
            UpdateTriggerHandleVisual();
        };

        _settingsService.SettingsChanged += OnSettingsChanged;
        _mediaService.MediaChanged += OnMediaChanged;
        _notificationService.NotificationReceived += OnNotificationReceived;

        Opened += OnWindowOpened;
        Activated += (_, _) => EnsureAlwaysOnTop(force: true);
        Closed += OnWindowClosed;

        ApplyAppearanceSettings(animatePosition: false);
        UpdateClockDisplay();
    }

    private async void OnWindowOpened(object? sender, EventArgs e)
    {
        _hwnd = TryGetPlatformHandle()?.Handle ?? 0;
        if (_hwnd != 0)
        {
            ConfigureOverlayWindow();
            _blurOverlay = new IslandBlurOverlay(_hwnd);
            _blurOverlay.SetBlurIntensity(_settingsService.Current.BlurIntensityPercent);
            unsafe
            {
                NativeMethods.SetWindowSubclass(_hwnd, &WindowSubclassProc, SubclassId, 0);
            }

            string iconPath = Path.Combine(AppContext.BaseDirectory, "Assets", "AppIcon.ico");
            _trayIcon = new TrayIconManager(_hwnd, iconPath, "WinIsland — Clique para abrir configurações");
            _trayIcon.IsPinnedProvider = () => _settingsService.Current.AlwaysVisible;
            _trayIcon.ToggleVisibilityRequested += OnTrayToggleVisibility;
            _trayIcon.TogglePinRequested += OnTrayTogglePin;
            _trayIcon.OpenSettingsRequested += OnTrayOpenSettings;
            _trayIcon.TestNotificationRequested += () => _notificationService.EmitDemoNotification();
            _trayIcon.TestSystemEventRequested += () => _systemEventsService.EmitDemoEvent();
            _trayIcon.NotificationSettingsRequested += () => _ = _notificationService.RetryAccessAsync();
            _trayIcon.ExitRequested += CloseApplication;
        }

        EnsureAlwaysOnTop(force: true);

        _clockTimer.Start();
        _webcamTrigger.Start();
        _systemEventsService.Initialize();
        _weatherService.Initialize();
        _ = RefreshWallpaperAccentAsync();

        await _mediaService.InitializeAsync();
        await _notificationService.InitializeAsync();

        EnsureAlwaysOnTop(force: true);

        if (_settingsService.Current.AlwaysVisible)
        {
            EvaluateDisplayMode();
        }

        if (!_settingsService.Current.HasCompletedOnboarding)
        {
            OpenOnboardingWindow();
        }
    }

    private void ConfigureOverlayWindow()
    {
        if (_hwnd == 0)
        {
            return;
        }

        long style = NativeMethods.GetWindowLongPtr(_hwnd, NativeMethods.GWL_STYLE).ToInt64();
        style &= ~(NativeMethods.WS_CAPTION |
                   NativeMethods.WS_THICKFRAME |
                   NativeMethods.WS_BORDER |
                   NativeMethods.WS_DLGFRAME |
                   NativeMethods.WS_SYSMENU |
                   NativeMethods.WS_MINIMIZEBOX |
                   NativeMethods.WS_MAXIMIZEBOX);
        style |= NativeMethods.WS_POPUP;
        NativeMethods.SetWindowLongPtr(_hwnd, NativeMethods.GWL_STYLE, new nint(style));

        long exStyle = NativeMethods.GetWindowLongPtr(_hwnd, NativeMethods.GWL_EXSTYLE).ToInt64();
        exStyle |= NativeMethods.WS_EX_TOOLWINDOW |
                   NativeMethods.WS_EX_TOPMOST |
                   NativeMethods.WS_EX_NOACTIVATE |
                   NativeMethods.WS_EX_LAYERED |
                   NativeMethods.WS_EX_TRANSPARENT;
        NativeMethods.SetWindowLongPtr(_hwnd, NativeMethods.GWL_EXSTYLE, new nint(exStyle));
        _isClickThrough = true;

        int ncPolicy = NativeMethods.DWMNCRP_DISABLED;
        NativeMethods.DwmSetWindowAttribute(_hwnd, NativeMethods.DWMWA_NCRENDERING_POLICY, ref ncPolicy, sizeof(int));

        int cornerPref = NativeMethods.DWMWCP_DONOTROUND;
        NativeMethods.DwmSetWindowAttribute(_hwnd, NativeMethods.DWMWA_WINDOW_CORNER_PREFERENCE, ref cornerPref, sizeof(int));

        uint noBorder = NativeMethods.DWMWA_COLOR_NONE;
        NativeMethods.DwmSetWindowAttribute(_hwnd, NativeMethods.DWMWA_BORDER_COLOR, ref noBorder, sizeof(uint));

        PositionOverlayAtTopCenter();
    }

    private RectInt32? GetPrimaryScreenBounds()
    {
        var primary = Screens.Primary;
        if (primary is null)
        {
            return null;
        }

        return new RectInt32(primary.Bounds.X, primary.Bounds.Y, primary.Bounds.Width, primary.Bounds.Height);
    }

    private bool TryGetOverlayBoundsPx(out int x, out int y, out int widthPx, out int heightPx, out double scale)
    {
        if (GetPrimaryScreenBounds() is not { } bounds || bounds.Width <= 0)
        {
            x = y = widthPx = heightPx = 0;
            scale = 1.0;
            return false;
        }

        scale = GetDpiScale();
        widthPx = (int)Math.Round(OverlayWidthDip * scale);
        heightPx = (int)Math.Round(OverlayHeightDip * scale);
        x = bounds.X + ((bounds.Width - widthPx) / 2);
        y = bounds.Y;
        return true;
    }

    private void PositionOverlayAtTopCenter()
    {
        if (_hwnd == 0 || !TryGetOverlayBoundsPx(out int x, out int y, out int widthPx, out int heightPx, out _))
        {
            return;
        }

        NativeMethods.SetWindowPos(
            _hwnd,
            NativeMethods.HWND_TOPMOST,
            x,
            y,
            widthPx,
            heightPx,
            NativeMethods.SWP_NOACTIVATE | NativeMethods.SWP_SHOWWINDOW);
    }

    private void SyncBlurOverlay()
    {
        if (_isClosing || _blurOverlay is null || !_settingsService.Current.EnableBlur)
        {
            _blurOverlay?.Hide();
            return;
        }

        if (!TryGetOverlayBoundsPx(out int ox, out int oy, out int ow, out int oh, out double scale))
        {
            _blurOverlay.Hide();
            return;
        }

        _blurShapes.Clear();

        if (_currentMode != IslandDisplayMode.Hidden && !_isMainBlurSuspended)
        {
            double w = IslandPill.Bounds.Width > 1 ? IslandPill.Bounds.Width : _targetPillWidth;
            double h = IslandPill.Bounds.Height > 1 ? IslandPill.Bounds.Height : _targetPillHeight;
            double x = (OverlayWidthDip - w) / 2.0;
            double y = GetActiveIslandTopOffsetDip();
            bool isNotch = _settingsService.Current.AppearanceStyle == IslandAppearanceStyle.Notch;
            _blurShapes.Add(new IslandBlurOverlay.BlurShapeRect(x, y, w, h, _currentCornerRadius, isNotch));
        }

        if (_currentMode != IslandDisplayMode.Hidden &&
            !_isMainBlurSuspended &&
            !_isSatelliteMorphBlurSuspended &&
            ((_leftSatelliteVisible && _isLeftSatelliteBlurReady) ||
             (_rightSatelliteVisible && _isRightSatelliteBlurReady)))
        {
            double topBase = GetActiveIslandTopOffsetDip();
            double satSize = _currentSatelliteSizeDip;
            double sideOffsetX = _targetPillWidth / 2.0 + SatelliteGapDip + satSize / 2.0;
            double baseCenterX = (OverlayWidthDip - satSize) / 2.0;
            double blurSize = Math.Max(10.0, satSize - 2.0);
            double satRadius = blurSize / 2.0;

            if (_leftSatelliteVisible && _isLeftSatelliteBlurReady)
            {
                _blurShapes.Add(new IslandBlurOverlay.BlurShapeRect(
                    baseCenterX - sideOffsetX + 1.0,
                    topBase + _leftSatelliteTopOffsetDip + 1.0,
                    blurSize,
                    blurSize,
                    satRadius));
            }

            if (_rightSatelliteVisible && _isRightSatelliteBlurReady)
            {
                _blurShapes.Add(new IslandBlurOverlay.BlurShapeRect(
                    baseCenterX + sideOffsetX + 1.0,
                    topBase + _rightSatelliteTopOffsetDip + 1.0,
                    blurSize,
                    blurSize,
                    satRadius));
            }
        }

        if (_isTopEventVisible && !_isTopEventBlurSuspended)
        {
            double w = TopEventPill.Bounds.Width > 1 ? TopEventPill.Bounds.Width : SystemEventPillWidth;
            double h = TopEventPill.Bounds.Height > 1 ? TopEventPill.Bounds.Height : SystemEventPillHeight;
            _blurShapes.Add(new IslandBlurOverlay.BlurShapeRect(
                (OverlayWidthDip - w) / 2.0,
                GetTopEventPillYDip(),
                w,
                h,
                Math.Min(w, h) / 2.0));
        }

        _blurOverlay.Update(ox, oy, ow, oh, scale, _blurShapes);
    }

    private void EnsureAlwaysOnTop(bool force)
    {
        if (_isEnforcingTopMost || _isClosing || _hwnd == 0)
        {
            return;
        }

        long exStyle = NativeMethods.GetWindowLongPtr(_hwnd, NativeMethods.GWL_EXSTYLE).ToInt64();
        bool missingTopMostStyle = (exStyle & NativeMethods.WS_EX_TOPMOST) == 0;
        bool coveredByNormalWindow = IsCoveredByNonTopMostWindow();

        if (!force && !missingTopMostStyle && !coveredByNormalWindow)
        {
            return;
        }

        _isEnforcingTopMost = true;
        try
        {
            long desiredExStyle = exStyle |
                                  NativeMethods.WS_EX_TOOLWINDOW |
                                  NativeMethods.WS_EX_TOPMOST |
                                  NativeMethods.WS_EX_LAYERED;
            if (ShouldAllowKeyboardActivation())
            {
                desiredExStyle &= ~NativeMethods.WS_EX_NOACTIVATE;
            }
            else
            {
                desiredExStyle |= NativeMethods.WS_EX_NOACTIVATE;
            }
            if (_isClickThrough)
            {
                desiredExStyle |= NativeMethods.WS_EX_TRANSPARENT;
            }
            else
            {
                desiredExStyle &= ~NativeMethods.WS_EX_TRANSPARENT;
            }

            if (desiredExStyle != exStyle)
            {
                NativeMethods.SetWindowLongPtr(_hwnd, NativeMethods.GWL_EXSTYLE, new nint(desiredExStyle));
            }

            NativeMethods.SetWindowPos(
                _hwnd,
                NativeMethods.HWND_TOPMOST,
                0,
                0,
                0,
                0,
                NativeMethods.SWP_NOMOVE | NativeMethods.SWP_NOSIZE | NativeMethods.SWP_NOACTIVATE | NativeMethods.SWP_SHOWWINDOW);
            SyncBlurOverlay();
        }
        finally
        {
            _isEnforcingTopMost = false;
        }
    }

    private bool IsCoveredByNonTopMostWindow()
    {
        nint prev = NativeMethods.GetWindow(_hwnd, NativeMethods.GW_HWNDPREV);
        while (prev != 0)
        {
            long prevExStyle = NativeMethods.GetWindowLongPtr(prev, NativeMethods.GWL_EXSTYLE).ToInt64();
            if ((prevExStyle & NativeMethods.WS_EX_TOPMOST) == 0)
            {
                long prevStyle = NativeMethods.GetWindowLongPtr(prev, NativeMethods.GWL_STYLE).ToInt64();
                if ((prevStyle & NativeMethods.WS_VISIBLE) != 0)
                {
                    return true;
                }
            }
            prev = NativeMethods.GetWindow(prev, NativeMethods.GW_HWNDPREV);
        }
        return false;
    }

    private double GetDpiScale()
    {
        if (_hwnd != 0)
        {
            uint dpi = NativeMethods.GetDpiForWindow(_hwnd);
            if (dpi > 0)
            {
                return dpi / 96.0;
            }
        }

        return Screens.Primary?.Scaling ?? 1.0;
    }

    private double GetActiveTopOffsetDip() =>
        _settingsService.Current.AppearanceStyle == IslandAppearanceStyle.Notch
            ? NotchTopOffsetDip
            : FloatingTopOffsetDip;

    private double GetTopEventPillYDip()
    {
        double baseTop = Math.Max(6.0, GetActiveTopOffsetDip());
        return _currentMode != IslandDisplayMode.Hidden
            ? baseTop + _targetPillHeight + TopEventStackGapDip
            : baseTop;
    }

    private double GetActiveIslandTopOffsetDip() => GetActiveTopOffsetDip();

    private IReadOnlyList<RectInt32> GetVisibleHitBounds()
    {
        if (_currentMode == IslandDisplayMode.Hidden && !_isTopEventVisible)
        {
            return [];
        }

        if (!TryGetOverlayBoundsPx(out int winX, out int winY, out int winW, out _, out double scale))
        {
            return [];
        }

        int centerX = winX + (winW / 2);
        var rects = new List<RectInt32>(4);

        if (_isTopEventVisible)
        {
            int topW = (int)Math.Round(SystemEventPillWidth * scale);
            int topH = (int)Math.Round(SystemEventPillHeight * scale);
            int topX = centerX - (topW / 2);
            int topY = winY + (int)Math.Round(GetTopEventPillYDip() * scale);
            rects.Add(new RectInt32(topX, topY, topW, topH));
        }

        if (_currentMode != IslandDisplayMode.Hidden)
        {
            double islandTop = GetActiveIslandTopOffsetDip();
            int pillW = (int)Math.Round(_targetPillWidth * scale);
            int pillH = (int)Math.Round(_targetPillHeight * scale);
            int pillX = centerX - (pillW / 2);
            int pillY = winY + (int)Math.Round(islandTop * scale);
            rects.Add(new RectInt32(pillX, pillY, pillW, pillH));

            int satSize = (int)Math.Round(_currentSatelliteSizeDip * scale);
            int satGap = (int)Math.Round(SatelliteGapDip * scale);

            if (_leftSatelliteVisible)
            {
                int leftX = pillX - satGap - satSize;
                int leftY = winY + (int)Math.Round((islandTop + _leftSatelliteTopOffsetDip) * scale);
                rects.Add(new RectInt32(leftX, leftY, satSize, satSize));
            }

            if (_rightSatelliteVisible)
            {
                int rightX = pillX + pillW + satGap;
                int rightY = winY + (int)Math.Round((islandTop + _rightSatelliteTopOffsetDip) * scale);
                rects.Add(new RectInt32(rightX, rightY, satSize, satSize));
            }
        }

        return rects;
    }

    private void SetClickThrough(bool clickThrough)
    {
        if (_hwnd == 0 || _isClickThrough == clickThrough)
        {
            return;
        }

        _isClickThrough = clickThrough;
        long exStyle = NativeMethods.GetWindowLongPtr(_hwnd, NativeMethods.GWL_EXSTYLE).ToInt64();
        exStyle |= NativeMethods.WS_EX_TOOLWINDOW |
                   NativeMethods.WS_EX_TOPMOST |
                   NativeMethods.WS_EX_LAYERED;
        if (ShouldAllowKeyboardActivation())
        {
            exStyle &= ~NativeMethods.WS_EX_NOACTIVATE;
        }
        else
        {
            exStyle |= NativeMethods.WS_EX_NOACTIVATE;
        }
        if (clickThrough)
        {
            exStyle |= NativeMethods.WS_EX_TRANSPARENT;
        }
        else
        {
            exStyle &= ~NativeMethods.WS_EX_TRANSPARENT;
        }

        NativeMethods.SetWindowLongPtr(_hwnd, NativeMethods.GWL_EXSTYLE, new nint(exStyle));
        NativeMethods.SetWindowPos(
            _hwnd,
            NativeMethods.HWND_TOPMOST,
            0,
            0,
            0,
            0,
            NativeMethods.SWP_NOMOVE | NativeMethods.SWP_NOSIZE | NativeMethods.SWP_NOACTIVATE | NativeMethods.SWP_FRAMECHANGED);
    }

    private void OnCursorEngagementChanged(bool engaged)
    {
        _isCursorEngaged = engaged;

        if (!engaged)
        {
            _keepMediaWhileEngaged = false;
            _isManualToggleVisible = false;
            if (_activeNotification is not null && !_alertDismissTimer.IsEnabled)
            {
                _alertDismissTimer.Start();
            }
            if (_isTopEventVisible && _activeSystemEvent is not null && !_systemEventDismissTimer.IsEnabled)
            {
                _systemEventDismissTimer.Start();
            }
        }
        else
        {
            if (_activeNotification is not null)
            {
                _alertDismissTimer.Stop();
            }
            if (_isTopEventVisible)
            {
                _systemEventDismissTimer.Stop();
            }
        }

        EvaluateDisplayMode();
    }

    private void OnClickedOutsideIsland()
    {
        if (_isClosing)
        {
            return;
        }

        if (_currentMode == IslandDisplayMode.Media && _isMediaExpanded)
        {
            SetMediaExpanded(false);
        }
    }

    private void OnPointerOverPillChanged(bool overPill)
    {
        _isPointerOverPill = overPill;
        SetClickThrough((_currentMode == IslandDisplayMode.Hidden && !_isTopEventVisible) || !overPill);
    }

    private void OnMediaChanged(MediaInfo media)
    {
        Dispatcher.UIThread.Post(async () =>
        {
            if (_isClosing)
            {
                return;
            }

            _currentMedia = media;
            if (!media.HasSession)
            {
                _keepMediaWhileEngaged = false;
                _isMediaExpanded = false;
            }

            await UpdateMediaUiAsync(media);
            EvaluateDisplayMode();
        });
    }

    private void OnNotificationReceived(IslandNotification notification)
    {
        Dispatcher.UIThread.Post(async () =>
        {
            if (_isClosing || !_settingsService.Current.ShowNotifications)
            {
                return;
            }

            _activeNotification = notification;
            await UpdateNotificationUiAsync(notification);

            RestartAlertTimer();
            EvaluateDisplayMode();
        });
    }

    private void OnSystemEventTriggered(SystemEventAlert alert)
    {
        if (_isClosing)
        {
            return;
        }

        if (!_isTopEventVisible)
        {
            _pendingSystemEvents.Clear();
            ShowTopSystemEvent(alert, isSwapFromQueue: false);
            return;
        }

        if (alert.ReplaceCurrent)
        {
            _pendingSystemEvents.Clear();
            ShowTopSystemEvent(alert, isSwapFromQueue: true);
            return;
        }

        if (_activeSystemEvent?.Kind == alert.Kind)
        {
            ShowTopSystemEvent(alert, isSwapFromQueue: true);
            return;
        }

        foreach (var queued in _pendingSystemEvents)
        {
            if (queued.Kind == alert.Kind)
            {
                return;
            }
        }

        _pendingSystemEvents.Enqueue(alert);
    }

    private void ShowTopSystemEvent(SystemEventAlert alert, bool isSwapFromQueue)
    {
        bool wasVisible = _isTopEventVisible;
        _activeSystemEvent = alert;
        _isTopEventVisible = true;

        PositionOverlayAtTopCenter();
        EnsureAlwaysOnTop(force: true);
        UpdateSystemEventUi(alert);
        RestartSystemEventTimer();

        if (_settingsService.Current.HideIslandDuringStatusAlert && _currentMode != IslandDisplayMode.Hidden)
        {
            EvaluateDisplayMode();
        }

        if (!wasVisible)
        {
            AnimateTopEventShow();
        }
        else if (isSwapFromQueue)
        {
            AnimHelper.CancelAndReset(ref _topEventAnimCts);
            AnimHelper.CancelAndReset(ref _topEventDimCts);
            _topEventAnimCts = new CancellationTokenSource();
            var ct = _topEventAnimCts.Token;

            TopEventPill.Width = SystemEventPillWidth;
            TopEventPill.Height = SystemEventPillHeight;
            SystemEventView.Opacity = 1;
            UpdateTopEventPosition(animate: true);

            AnimHelper.EnsureTransforms(TopEventContainer, out _, out var st, out _);
            var spring = AnimHelper.CreateSpring(240, 20);
            _ = AnimHelper.RunPropertyAsync(st, ScaleTransform.ScaleXProperty, 0.86d, 1d, 320, spring, ct);
            _ = AnimHelper.RunPropertyAsync(st, ScaleTransform.ScaleYProperty, 0.86d, 1d, 320, spring, ct);
            SyncBlurOverlay();
        }
        else
        {
            UpdateTopEventPosition(animate: true);
        }

        PlaySystemEventAnimations(alert, delayForOrbDrop: !wasVisible);
        SetClickThrough((_currentMode == IslandDisplayMode.Hidden && !_isTopEventVisible) || !_isPointerOverPill);
    }

    private void RestartAlertTimer()
    {
        _alertDismissTimer.Stop();
        _alertDismissTimer.Interval = TimeSpan.FromSeconds(_settingsService.Current.AlertDurationSeconds);
        if (!_isCursorEngaged)
        {
            _alertDismissTimer.Start();
        }
    }

    private void RestartSystemEventTimer()
    {
        _systemEventDismissTimer.Stop();
        _systemEventDismissTimer.Interval = TimeSpan.FromSeconds(_settingsService.Current.StatusAlertDurationSeconds);
        if (!_isCursorEngaged)
        {
            _systemEventDismissTimer.Start();
        }
    }

    private void OnAlertTimeout(object? sender, EventArgs args)
    {
        _alertDismissTimer.Stop();
        _activeNotification = null;
        EvaluateDisplayMode();
    }

    private void OnSystemEventTimeout(object? sender, EventArgs args)
    {
        _systemEventDismissTimer.Stop();
        DismissTopSystemEvent();
    }

    private void DismissTopSystemEvent()
    {
        _systemEventDismissTimer.Stop();
        if (_pendingSystemEvents.Count > 0)
        {
            var next = _pendingSystemEvents.Dequeue();
            ShowTopSystemEvent(next, isSwapFromQueue: true);
            return;
        }

        if (!_isTopEventVisible && _activeSystemEvent is null)
        {
            return;
        }

        _activeSystemEvent = null;
        _isTopEventVisible = false;
        AnimateTopEventHide();

        if (_settingsService.Current.HideIslandDuringStatusAlert)
        {
            EvaluateDisplayMode();
        }

        SetClickThrough((_currentMode == IslandDisplayMode.Hidden && !_isTopEventVisible) || !_isPointerOverPill);
    }

    private void EvaluateDisplayMode()
    {
        IslandDisplayMode nextMode;

        if (_isPrintCaptureHiding)
        {
            nextMode = IslandDisplayMode.Hidden;
        }
        else if (_settingsService.Current.HideIslandDuringStatusAlert && _isTopEventVisible)
        {
            nextMode = IslandDisplayMode.Hidden;
        }
        else if (_activeNotification is not null && _settingsService.Current.ShowNotifications)
        {
            nextMode = IslandDisplayMode.Notification;
        }
        else if (_isCursorEngaged ||
                 _settingsService.Current.AlwaysVisible ||
                 _isManualToggleVisible ||
                 _isWeatherBoxFocused ||
                 _isAppearancePreviewPinned)
        {
            nextMode = _isControlCenterOpen
                ? IslandDisplayMode.ControlCenter
                : (_isCalendarPageOpen
                    ? IslandDisplayMode.Calendar
                    : (_isWeatherPageOpen
                        ? IslandDisplayMode.Weather
                        : (ShouldShowMediaOnPage0() ? IslandDisplayMode.Media : IslandDisplayMode.Clock)));
        }
        else
        {
            nextMode = IslandDisplayMode.Hidden;
        }

        if (nextMode == _currentMode)
        {
            if (nextMode != IslandDisplayMode.Hidden)
            {
                EnsureAlwaysOnTop(force: false);
                UpdateSatellites(nextMode, nextMode, animate: true);
            }
            UpdateMediaTimelineTimerState();
            UpdateEqualizerState();
            UpdateDiscSpinState();
            return;
        }

        IslandDisplayMode previousMode = _currentMode;
        _currentMode = nextMode;

        if (nextMode != IslandDisplayMode.Weather && (_isWeatherBoxHovered || _isWeatherBoxFocused))
        {
            _isWeatherBoxHovered = false;
            _isWeatherBoxFocused = false;
            HidePillWeatherSuggestions(resizePill: false);
            SyncWindowActivationStyle();
        }

        if (nextMode == IslandDisplayMode.Hidden)
        {
            _isCalendarPageOpen = false;
            _isWeatherPageOpen = false;
            _isControlCenterOpen = false;
            _calendarOpenedFromControlCenter = false;
            _weatherOpenedFromControlCenter = false;
            _isWeatherEditingLocation = false;
            HidePillWeatherSuggestions(resizePill: false);
            _isMediaExpanded = false;
            _isProgressTrackHovered = false;
            AnimateMediaProgressThumbHover(hovered: false, animate: false);
            SyncMediaExpandedVisibility();
            SetClickThrough(!_isTopEventVisible || !_isPointerOverPill);
            AnimateHide();
            UpdateSatellites(IslandDisplayMode.Hidden, previousMode, animate: true);
            if (_isTopEventVisible)
            {
                UpdateTopEventPosition(animate: true);
            }
            UpdateMediaTimelineTimerState();
            UpdateEqualizerState();
            UpdateDiscSpinState();
            UpdateTriggerHandleVisual();
            _webcamTrigger.SetOutsideClickWatchEnabled(false);
            return;
        }

        if (previousMode == IslandDisplayMode.Hidden)
        {
            PositionOverlayAtTopCenter();
            EnsureAlwaysOnTop(force: true);
        }

        ApplyModeContentAndSize(nextMode, previousMode, animateResize: previousMode != IslandDisplayMode.Hidden);
        ApplyMediaAdaptiveAppearance();

        if (previousMode == IslandDisplayMode.Hidden)
        {
            AnimateShow();
        }

        UpdateSatellites(nextMode, previousMode, animate: true);
        if (_isTopEventVisible)
        {
            UpdateTopEventPosition(animate: true);
        }

        UpdateMediaTimelineTimerState();
        UpdateEqualizerState();
        UpdateDiscSpinState();
        UpdateTriggerHandleVisual();
        _webcamTrigger.SetOutsideClickWatchEnabled(nextMode == IslandDisplayMode.Media && _isMediaExpanded);
        SetClickThrough(false);
    }

    private void ComputeModePillDimensions(IslandDisplayMode mode, out double targetW, out double targetH, out double bottomCornerRadius)
    {
        var s = _settingsService.Current;
        double baseW = Math.Clamp(s.PillWidthPx, 220.0, 380.0);
        double baseH = Math.Clamp(s.PillHeightPx, 44.0, 76.0);
        double widthDelta = baseW - ClockPillWidth;
        double heightDelta = baseH - ClockPillHeight;

        switch (mode)
        {
            case IslandDisplayMode.Media:
                if (_isMediaExpanded)
                {
                    if (_isLyricsPaneOpen && _currentLyrics.HasLyrics)
                    {
                        targetW = Math.Clamp(MediaPillLyricsExpandedWidth + widthDelta * 0.5, 648.0, 748.0);
                        targetH = Math.Clamp(MediaPillLyricsExpandedHeight + Math.Max(-4.0, heightDelta), 198.0, 240.0);
                    }
                    else
                    {
                        targetW = Math.Clamp(MediaPillExpandedWidth + widthDelta * 0.5, 384.0, 452.0);
                        targetH = Math.Clamp(MediaPillExpandedHeight + Math.Max(-6.0, heightDelta), 188.0, 226.0);
                    }
                    bottomCornerRadius = 30;
                }
                else
                {
                    targetW = Math.Clamp(MediaPillCompactWidth + widthDelta * 0.7, 276.0, 430.0);
                    targetH = baseH;
                    bottomCornerRadius = Math.Min(28.0, targetH / 2.0);
                }
                break;

            case IslandDisplayMode.Weather:
                targetW = Math.Clamp(WeatherPillWidth + widthDelta * 0.5, 360.0, 440.0);
                targetH = Math.Clamp(ComputeWeatherPillHeight() + Math.Max(-6.0, heightDelta), 108.0, 280.0);
                bottomCornerRadius = 28;
                break;

            case IslandDisplayMode.Calendar:
                targetW = Math.Clamp(CalendarPillWidth + widthDelta * 0.4, 332.0, 400.0);
                targetH = Math.Clamp(ComputeCalendarPillHeight() + Math.Max(-4.0, heightDelta * 0.5), 210.0, 280.0);
                bottomCornerRadius = 28;
                break;

            case IslandDisplayMode.ControlCenter:
                double baseCtrlH = _settingsService.Current.HideControlShortcutLabels
                    ? ControlCenterCompactHeight
                    : ControlCenterPillHeight;
                targetW = Math.Clamp(ControlCenterPillWidth + widthDelta * 0.4, 384.0, 444.0);
                targetH = _settingsService.Current.HideControlShortcutLabels
                    ? Math.Clamp(baseCtrlH + Math.Max(-6.0, heightDelta * 0.5), 188.0, 252.0)
                    : Math.Clamp(baseCtrlH + Math.Max(-4.0, heightDelta * 0.5), 224.0, 268.0);
                bottomCornerRadius = 28;
                break;

            case IslandDisplayMode.Notification:
                targetW = Math.Clamp(NotificationPillWidth + widthDelta * 0.5, 360.0, 440.0);
                targetH = Math.Clamp(NotificationPillHeight + Math.Max(-6.0, heightDelta), 98.0, 140.0);
                bottomCornerRadius = 28;
                break;

            default:
                targetW = baseW;
                targetH = baseH;
                bottomCornerRadius = Math.Min(28.0, targetH / 2.0);
                break;
        }

        targetW = Math.Round(targetW / 2.0) * 2.0;
        targetH = Math.Round(targetH);
    }

    private void ApplyModeContentAndSize(
        IslandDisplayMode mode,
        IslandDisplayMode previousMode,
        bool animateResize)
    {
        double targetW;
        double targetH;
        double bottomCornerRadius;
        ComputeModePillDimensions(mode, out targetW, out targetH, out bottomCornerRadius);
        Control targetPanel;

        switch (mode)
        {
            case IslandDisplayMode.Media:
                SyncMediaExpandedVisibility();
                targetPanel = MediaView;
                break;

            case IslandDisplayMode.Weather:
                SyncWeatherViewUi();
                ComputeModePillDimensions(mode, out targetW, out targetH, out bottomCornerRadius);
                targetPanel = WeatherView;
                break;

            case IslandDisplayMode.Calendar:
                SyncCalendarViewUi();
                ComputeModePillDimensions(mode, out targetW, out targetH, out bottomCornerRadius);
                targetPanel = CalendarView;
                break;

            case IslandDisplayMode.ControlCenter:
                SyncControlCenterViewUi();
                ComputeModePillDimensions(mode, out targetW, out targetH, out bottomCornerRadius);
                targetPanel = ControlCenterView;
                break;

            case IslandDisplayMode.Notification:
                targetPanel = NotificationView;
                break;

            default:
                targetPanel = ClockView;
                UpdateClockDisplay();
                break;
        }

        bool slideFromLeft = DetermineSlideDirection(mode, previousMode);
        _pendingSlideFromLeft = null;

        PanelExpandAnchor expandAnchor = ResolveExpandAnchor(previousMode, mode);
        _targetPillWidth = targetW;
        _targetPillHeight = targetH;
        _currentCornerRadius = bottomCornerRadius;
        ApplyPillCornerRadius(bottomCornerRadius);

        TransitionToPanel(
            targetPanel,
            animateTransition: animateResize,
            slideFromLeft: slideFromLeft,
            expandAnchor: expandAnchor);

        if (animateResize)
        {
            AnimatePillDimensions(targetW, targetH);
            PlayPillMorphBounce(expandAnchor);
        }
        else
        {
            IslandPill.Width = targetW;
            IslandPill.Height = targetH;
        }
    }

    private enum PanelExpandAnchor
    {
        Center,
        Left,
        Right
    }

    private static PanelExpandAnchor ResolveExpandAnchor(IslandDisplayMode previousMode, IslandDisplayMode nextMode)
    {
        if ((previousMode == IslandDisplayMode.Clock && nextMode == IslandDisplayMode.Calendar) ||
            (previousMode == IslandDisplayMode.Calendar && nextMode == IslandDisplayMode.Clock))
        {
            return PanelExpandAnchor.Left;
        }

        if ((previousMode == IslandDisplayMode.Clock && nextMode == IslandDisplayMode.Weather) ||
            (previousMode == IslandDisplayMode.Weather && nextMode == IslandDisplayMode.Clock))
        {
            return PanelExpandAnchor.Right;
        }

        return PanelExpandAnchor.Center;
    }

    private static bool IsCarouselPage(IslandDisplayMode mode) =>
        mode is IslandDisplayMode.Clock or IslandDisplayMode.Media or IslandDisplayMode.Weather or IslandDisplayMode.Calendar or IslandDisplayMode.ControlCenter;

    private static int GetPageIndex(IslandDisplayMode mode) => mode switch
    {
        IslandDisplayMode.Weather => 1,
        IslandDisplayMode.Calendar => 1,
        IslandDisplayMode.ControlCenter => 1,
        _ => 0
    };

    private bool DetermineSlideDirection(IslandDisplayMode nextMode, IslandDisplayMode previousMode)
    {
        if (_pendingSlideFromLeft is bool explicitDirection)
        {
            return explicitDirection;
        }

        if (IsCarouselPage(nextMode) && IsCarouselPage(previousMode))
        {
            return GetPageIndex(nextMode) < GetPageIndex(previousMode);
        }

        return false;
    }

    private void TransitionToPanel(
        Control targetPanel,
        bool animateTransition,
        bool slideFromLeft,
        PanelExpandAnchor expandAnchor = PanelExpandAnchor.Center)
    {
        var previousPanel = _currentActivePanel;
        _currentActivePanel = targetPanel;
        AnimHelper.CancelAndReset(ref _panelTransCts);

        if (!animateTransition || previousPanel is null || ReferenceEquals(previousPanel, targetPanel))
        {
            foreach (var p in new Control[] { ClockView, MediaView, WeatherView, CalendarView, ControlCenterView, NotificationView })
            {
                bool isTarget = ReferenceEquals(p, targetPanel);
                AnimHelper.EnsureTransforms(p, out var tt, out var st, out _);
                tt.X = 0;
                tt.Y = 0;
                st.ScaleX = 1;
                st.ScaleY = 1;
                p.Opacity = isTarget ? 1 : 0;
                p.IsVisible = isTarget;
            }
            return;
        }

        _panelTransCts = new CancellationTokenSource();
        var ct = _panelTransCts.Token;

        bool isAnchoredExpand = expandAnchor != PanelExpandAnchor.Center;
        bool isPageSwap = !isAnchoredExpand &&
                          (ReferenceEquals(previousPanel, ClockView) ||
                           ReferenceEquals(previousPanel, MediaView) ||
                           ReferenceEquals(previousPanel, ControlCenterView) ||
                           ReferenceEquals(previousPanel, WeatherView)) &&
                          (ReferenceEquals(targetPanel, ClockView) ||
                           ReferenceEquals(targetPanel, MediaView) ||
                           ReferenceEquals(targetPanel, ControlCenterView) ||
                           ReferenceEquals(targetPanel, WeatherView));

        double outOffset = isAnchoredExpand ? 0 : (isPageSwap ? (slideFromLeft ? 95 : -95) : (slideFromLeft ? 38 : -38));
        double outScaleX = isAnchoredExpand ? 0.76 : (isPageSwap ? 0.56 : 0.94);
        double outScaleY = isAnchoredExpand ? 0.80 : (isPageSwap ? 0.56 : 0.94);

        double inStartOffset = isAnchoredExpand ? 0 : (isPageSwap ? (slideFromLeft ? -115 : 115) : (slideFromLeft ? -44 : 44));
        double inStartScaleX = isAnchoredExpand ? 0.74 : (isPageSwap ? 0.50 : 0.94);
        double inStartScaleY = isAnchoredExpand ? 0.80 : (isPageSwap ? 0.58 : 0.94);

        _ = RunPanelSwapAsync(previousPanel, targetPanel, outOffset, outScaleX, outScaleY, inStartOffset, inStartScaleX, inStartScaleY, isPageSwap, ct);
    }

    private async Task RunPanelSwapAsync(
        Control outgoing,
        Control incoming,
        double outOffset,
        double outScaleX,
        double outScaleY,
        double inStartOffset,
        double inStartScaleX,
        double inStartScaleY,
        bool isPageSwap,
        CancellationToken ct)
    {
        AnimHelper.EnsureTransforms(outgoing, out var outTt, out var outSt, out _);
        AnimHelper.EnsureTransforms(incoming, out var inTt, out var inSt, out _);

        int outMs = isPageSwap ? 170 : 140;
        var outTask = Task.WhenAll(
            AnimHelper.RunPropertyAsync(outTt, TranslateTransform.XProperty, 0d, outOffset, outMs, AnimHelper.EaseOutCubic, ct),
            AnimHelper.RunPropertyAsync(outSt, ScaleTransform.ScaleXProperty, 1d, outScaleX, outMs, AnimHelper.EaseOutCubic, ct),
            AnimHelper.RunPropertyAsync(outSt, ScaleTransform.ScaleYProperty, 1d, outScaleY, outMs, AnimHelper.EaseOutCubic, ct),
            AnimHelper.RunPropertyAsync(outgoing, OpacityProperty, 1d, 0d, 130, AnimHelper.EaseOutCubic, ct));

        incoming.Opacity = 0;
        inTt.X = inStartOffset;
        inSt.ScaleX = inStartScaleX;
        inSt.ScaleY = inStartScaleY;
        incoming.IsVisible = true;

        var spring = AnimHelper.CreateSpring(240, 22);
        var inTask = Task.WhenAll(
            AnimHelper.RunPropertyAsync(inTt, TranslateTransform.XProperty, inStartOffset, 0d, 260, spring, ct),
            AnimHelper.RunPropertyAsync(inSt, ScaleTransform.ScaleXProperty, inStartScaleX, 1d, 260, spring, ct),
            AnimHelper.RunPropertyAsync(inSt, ScaleTransform.ScaleYProperty, inStartScaleY, 1d, 260, spring, ct),
            AnimHelper.RunPropertyAsync(incoming, OpacityProperty, 0d, 1d, 210, AnimHelper.EaseOutExpo, ct));

        await Task.WhenAll(outTask, inTask);

        if (!ct.IsCancellationRequested && !ReferenceEquals(_currentActivePanel, outgoing))
        {
            outgoing.IsVisible = false;
            outTt.X = 0;
            outSt.ScaleX = 1;
            outSt.ScaleY = 1;
            outgoing.Opacity = 1;
        }
    }

    private bool ShouldShowMediaOnPage0() =>
        _settingsService.Current.ShowMedia &&
        (_currentMedia.IsPlaying ||
         _currentMedia.IsBridgeSession ||
         (_keepMediaWhileEngaged && _currentMedia.HasSession));

    private void UpdateSatellites(IslandDisplayMode mode, IslandDisplayMode previousMode, bool animate)
    {
        bool hasMedia = ShouldShowMediaOnPage0();
        bool showLeft = mode == IslandDisplayMode.ControlCenter && hasMedia;
        bool showRight = mode == IslandDisplayMode.Media;

        bool isPageSwap = IsCarouselPage(previousMode) &&
                          IsCarouselPage(mode) &&
                          GetPageIndex(previousMode) != GetPageIndex(mode);

        ComputeSatelliteLayout(mode, out double satSize, out double satTopOffset);
        ApplySatelliteSize(satSize);

        double topBase = GetActiveIslandTopOffsetDip();
        _leftSatelliteTopOffsetDip = satTopOffset;
        _rightSatelliteTopOffsetDip = satTopOffset;

        double sideOffsetX = _targetPillWidth / 2.0 + SatelliteGapDip + satSize / 2.0;
        if (animate &&
            (_leftSatelliteVisible || _rightSatelliteVisible) &&
            Math.Abs(_lastSatelliteSideOffsetX - sideOffsetX) > 4.0)
        {
            _isSatelliteMorphBlurSuspended = true;
            _ = ResumeSatelliteMorphBlurAsync(++_satelliteMorphSeq, 165);
        }
        _lastSatelliteSideOffsetX = sideOffsetX;

        int nextPageIdx = GetPageIndex(mode);
        int prevPageIdx = GetPageIndex(previousMode);
        int revealDelayMs = GetSatelliteRevealDelayMs(previousMode);

        if (showLeft)
        {
            string mediaTooltip = string.IsNullOrWhiteSpace(_currentMedia.SourceAppName)
                ? "Voltar para mídia"
                : $"Voltar para {_currentMedia.SourceAppName}";
            ToolTip.SetTip(LeftSatelliteButton, mediaTooltip);

            bool appearing = !_leftSatelliteVisible;
            bool emergingFromCard = isPageSwap && nextPageIdx > prevPageIdx;
            int delayMs = revealDelayMs;
            _leftSatelliteVisible = true;
            LeftSatelliteContainer.IsVisible = true;
            LeftSatelliteButton.IsHitTestVisible = true;
            double targetY = topBase + _leftSatelliteTopOffsetDip;

            int blurSeq = ++_leftSatelliteBlurSeq;
            if (!animate)
            {
                _isLeftSatelliteBlurReady = true;
            }
            else if (appearing || emergingFromCard)
            {
                _isLeftSatelliteBlurReady = false;
                _ = EnableSatelliteBlurAfterDelayAsync(isLeft: true, blurSeq, delayMs + 125);
            }

            AnimateSatelliteIn(LeftSatelliteContainer, ref _leftSatAnimCts, -sideOffsetX, targetY, appearing || emergingFromCard, animate, fromCardMorph: emergingFromCard, delayMs: delayMs);
        }
        else if (_leftSatelliteVisible || !animate)
        {
            bool meltingIntoCard = isPageSwap && nextPageIdx < prevPageIdx;
            _leftSatelliteVisible = false;
            ++_leftSatelliteBlurSeq;
            _isLeftSatelliteBlurReady = false;
            LeftSatelliteButton.IsHitTestVisible = false;
            AnimateSatelliteOut(LeftSatelliteContainer, ref _leftSatAnimCts, () => !_leftSatelliteVisible, -sideOffsetX, animate, intoCardMorph: meltingIntoCard);
        }

        if (showRight)
        {
            RightSatelliteControlIcon.IsVisible = true;
            RightSatelliteActiveDot.IsVisible = _voiceRecorderService.IsRecording;
            ToolTip.SetTip(RightSatelliteButton, "Central de controles");

            bool appearing = !_rightSatelliteVisible;
            bool emergingFromCard = isPageSwap && nextPageIdx < prevPageIdx;
            int delayMs = revealDelayMs;
            _rightSatelliteVisible = true;
            RightSatelliteContainer.IsVisible = true;
            RightSatelliteButton.IsHitTestVisible = true;
            double targetY = topBase + _rightSatelliteTopOffsetDip;

            int blurSeq = ++_rightSatelliteBlurSeq;
            if (!animate)
            {
                _isRightSatelliteBlurReady = true;
            }
            else if (appearing || emergingFromCard)
            {
                _isRightSatelliteBlurReady = false;
                _ = EnableSatelliteBlurAfterDelayAsync(isLeft: false, blurSeq, delayMs + 125);
            }

            AnimateSatelliteIn(RightSatelliteContainer, ref _rightSatAnimCts, sideOffsetX, targetY, appearing || emergingFromCard, animate, fromCardMorph: emergingFromCard, delayMs: delayMs);
        }
        else if (_rightSatelliteVisible || !animate)
        {
            bool meltingIntoCard = isPageSwap && nextPageIdx > prevPageIdx;
            _rightSatelliteVisible = false;
            ++_rightSatelliteBlurSeq;
            _isRightSatelliteBlurReady = false;
            RightSatelliteButton.IsHitTestVisible = false;
            AnimateSatelliteOut(RightSatelliteContainer, ref _rightSatAnimCts, () => !_rightSatelliteVisible, sideOffsetX, animate, intoCardMorph: meltingIntoCard);
        }

        SyncBlurOverlay();
    }

    private void ComputeSatelliteLayout(IslandDisplayMode mode, out double sizeDip, out double topOffsetDip)
    {
        var s = _settingsService.Current;
        double baseH = Math.Clamp(s.PillHeightPx, 44.0, 76.0);
        bool isCompactMedia = mode == IslandDisplayMode.Media && !_isMediaExpanded;
        double refHeight = isCompactMedia ? _targetPillHeight : baseH;
        sizeDip = Math.Clamp(Math.Round(refHeight * 0.78), 34.0, 48.0);
        double centeredOffset = Math.Max(0.0, (refHeight - sizeDip) / 2.0);
        topOffsetDip = s.AppearanceStyle == IslandAppearanceStyle.Notch
            ? Math.Max(4.0, centeredOffset)
            : centeredOffset;
    }

    private void ApplySatelliteSize(double sizeDip)
    {
        if (Math.Abs(_currentSatelliteSizeDip - sizeDip) < 0.1 &&
            Math.Abs(LeftSatelliteContainer.Width - sizeDip) < 0.1 &&
            Math.Abs(RightSatelliteContainer.Width - sizeDip) < 0.1)
        {
            return;
        }

        _currentSatelliteSizeDip = sizeDip;
        double radius = sizeDip / 2.0;
        var corner = new CornerRadius(radius);

        LeftSatelliteContainer.Width = sizeDip;
        LeftSatelliteContainer.Height = sizeDip;
        LeftSatelliteContainer.CornerRadius = corner;
        LeftSatelliteButton.Width = sizeDip;
        LeftSatelliteButton.Height = sizeDip;
        LeftSatelliteButton.CornerRadius = corner;

        RightSatelliteContainer.Width = sizeDip;
        RightSatelliteContainer.Height = sizeDip;
        RightSatelliteContainer.CornerRadius = corner;
        RightSatelliteButton.Width = sizeDip;
        RightSatelliteButton.Height = sizeDip;
        RightSatelliteButton.CornerRadius = corner;

        double iconPx = Math.Clamp(Math.Round(sizeDip * 0.42), 14.0, 19.0);
        RightSatelliteControlIcon.Width = iconPx;
        RightSatelliteControlIcon.Height = iconPx;

        double appIconPx = Math.Clamp(Math.Round(sizeDip * 0.52), 18.0, 23.0);
        LeftSatelliteDiscIcon.FontSize = appIconPx;
        LeftSatelliteAppIcon.Width = appIconPx;
        LeftSatelliteAppIcon.Height = appIconPx;
    }

    private async Task EnableSatelliteBlurAfterDelayAsync(bool isLeft, int seq, int delayMs)
    {
        if (delayMs > 0)
        {
            await Task.Delay(delayMs);
        }

        if (_isClosing || _currentMode == IslandDisplayMode.Hidden)
        {
            return;
        }

        if (isLeft)
        {
            if (seq == _leftSatelliteBlurSeq && _leftSatelliteVisible)
            {
                _isLeftSatelliteBlurReady = true;
                SyncBlurOverlay();
            }
        }
        else if (seq == _rightSatelliteBlurSeq && _rightSatelliteVisible)
        {
            _isRightSatelliteBlurReady = true;
            SyncBlurOverlay();
        }
    }

    private async Task ResumeSatelliteMorphBlurAsync(int seq, int delayMs)
    {
        await Task.Delay(delayMs);
        if (!_isClosing && seq == _satelliteMorphSeq)
        {
            _isSatelliteMorphBlurSuspended = false;
            SyncBlurOverlay();
        }
    }

    private int GetSatelliteRevealDelayMs(IslandDisplayMode previousMode)
    {
        if (previousMode != IslandDisplayMode.Hidden)
        {
            return 0;
        }

        return _settingsService.Current.AnimationStyle switch
        {
            IslandAnimationStyle.SmoothSlide => 180,
            IslandAnimationStyle.ElasticZoom => 200,
            _ => 260
        };
    }

    private void AnimateSatelliteIn(
        Control element,
        ref CancellationTokenSource? cts,
        double targetX,
        double targetY,
        bool appearing,
        bool animate,
        bool fromCardMorph,
        int delayMs = 0)
    {
        AnimHelper.CancelAndReset(ref cts);
        element.IsVisible = true;
        AnimHelper.EnsureTransforms(element, out var tt, out var st, out _);

        if (!animate)
        {
            tt.X = targetX;
            tt.Y = targetY;
            st.ScaleX = 1;
            st.ScaleY = 1;
            element.Opacity = 1;
            return;
        }

        cts = new CancellationTokenSource();
        var ct = cts.Token;

        double startX = tt.X;
        double startY = tt.Y;
        double startScale = st.ScaleX;
        double startOpacity = element.Opacity;

        if (appearing)
        {
            if (fromCardMorph)
            {
                startX = targetX > 0 ? 72 : -72;
                startY = targetY + 14;
                startScale = 1.5;
                startOpacity = 0.15;
            }
            else
            {
                startX = targetX;
                startY = targetY;
                startScale = 0.2;
                startOpacity = 0;
            }
            tt.X = startX;
            tt.Y = startY;
            st.ScaleX = startScale;
            st.ScaleY = startScale;
            element.Opacity = startOpacity;
        }

        var spring = AnimHelper.CreateSpring(230, 21);
        _ = AnimHelper.RunPropertyAsync(tt, TranslateTransform.XProperty, startX, targetX, 260, spring, ct, delayMs);
        _ = AnimHelper.RunPropertyAsync(tt, TranslateTransform.YProperty, startY, targetY, 260, spring, ct, delayMs);
        _ = AnimHelper.RunPropertyAsync(st, ScaleTransform.ScaleXProperty, startScale, 1d, 260, spring, ct, delayMs);
        _ = AnimHelper.RunPropertyAsync(st, ScaleTransform.ScaleYProperty, startScale, 1d, 260, spring, ct, delayMs);
        _ = AnimHelper.RunPropertyAsync(element, OpacityProperty, startOpacity, 1d, 180, AnimHelper.EaseOutExpo, ct, delayMs);
    }

    private void AnimateSatelliteOut(
        Control element,
        ref CancellationTokenSource? cts,
        Func<bool> isStillHidden,
        double sideX,
        bool animate,
        bool intoCardMorph)
    {
        AnimHelper.CancelAndReset(ref cts);
        AnimHelper.EnsureTransforms(element, out var tt, out var st, out _);

        double topBase = GetActiveIslandTopOffsetDip();
        double satTopOffset = ReferenceEquals(element, LeftSatelliteContainer)
            ? _leftSatelliteTopOffsetDip
            : _rightSatelliteTopOffsetDip;

        double targetX = intoCardMorph ? (sideX > 0 ? 54 : -54) : sideX;
        double targetY = intoCardMorph ? (topBase + 18) : (topBase + satTopOffset);
        double targetScale = intoCardMorph ? 1.45 : 0.15;

        if (!animate)
        {
            tt.X = targetX;
            tt.Y = targetY;
            st.ScaleX = targetScale;
            st.ScaleY = targetScale;
            element.Opacity = 0;
            element.IsVisible = false;
            return;
        }

        cts = new CancellationTokenSource();
        var ct = cts.Token;
        _ = RunSatelliteOutAsync(element, tt, st, targetX, targetY, targetScale, intoCardMorph, isStillHidden, ct);
    }

    private static async Task RunSatelliteOutAsync(
        Control element,
        TranslateTransform tt,
        ScaleTransform st,
        double targetX,
        double targetY,
        double targetScale,
        bool intoCardMorph,
        Func<bool> isStillHidden,
        CancellationToken ct)
    {
        int ms = intoCardMorph ? 185 : 165;
        var tasks = new List<Task>
        {
            AnimHelper.RunPropertyAsync(st, ScaleTransform.ScaleXProperty, st.ScaleX, targetScale, ms, AnimHelper.EaseOutCubic, ct),
            AnimHelper.RunPropertyAsync(st, ScaleTransform.ScaleYProperty, st.ScaleY, targetScale, ms, AnimHelper.EaseOutCubic, ct),
            AnimHelper.RunPropertyAsync(element, OpacityProperty, element.Opacity, 0d, 150, AnimHelper.EaseOutCubic, ct)
        };
        if (intoCardMorph)
        {
            tasks.Add(AnimHelper.RunPropertyAsync(tt, TranslateTransform.XProperty, tt.X, targetX, ms, AnimHelper.EaseOutCubic, ct));
            tasks.Add(AnimHelper.RunPropertyAsync(tt, TranslateTransform.YProperty, tt.Y, targetY, ms, AnimHelper.EaseOutCubic, ct));
        }

        await Task.WhenAll(tasks);
        if (!ct.IsCancellationRequested && isStillHidden())
        {
            element.IsVisible = false;
        }
    }

    private void UpdateDiscSpinState()
    {
        bool shouldSpin = _currentMode == IslandDisplayMode.ControlCenter &&
                          _currentMedia.IsPlaying &&
                          LeftSatelliteDiscIcon.IsVisible;

        if (shouldSpin && !_isDiscSpinning)
        {
            _isDiscSpinning = true;
            AnimHelper.CancelAndReset(ref _discSpinCts);
            _discSpinCts = new CancellationTokenSource();
            var ct = _discSpinCts.Token;
            AnimHelper.EnsureTransforms(LeftSatelliteDiscIcon, out _, out _, out var rt);
            _ = RunDiscSpinLoopAsync(rt, ct);
        }
        else if (!shouldSpin && _isDiscSpinning)
        {
            _isDiscSpinning = false;
            AnimHelper.CancelAndReset(ref _discSpinCts);
            AnimHelper.EnsureTransforms(LeftSatelliteDiscIcon, out _, out _, out var rt);
            rt.Angle = 0;
        }
    }

    private static async Task RunDiscSpinLoopAsync(RotateTransform rt, CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            await AnimHelper.RunPropertyAsync(rt, RotateTransform.AngleProperty, 0d, 360d, 4500, AnimHelper.Linear, ct);
        }
    }

    private void AnimatePillDimensions(double targetWidth, double targetHeight)
    {
        ++_islandAnimSeq;
        AnimHelper.CancelAndReset(ref _pillDimAnimCts);
        _pillDimAnimCts = new CancellationTokenSource();
        var ct = _pillDimAnimCts.Token;

        double startW = IslandPill.Bounds.Width > 1 ? IslandPill.Bounds.Width : (double.IsNaN(IslandPill.Width) ? targetWidth : IslandPill.Width);
        double startH = IslandPill.Bounds.Height > 1 ? IslandPill.Bounds.Height : (double.IsNaN(IslandPill.Height) ? targetHeight : IslandPill.Height);

        PillContentHost.Opacity = 1;
        _ = AnimHelper.RunPropertyAsync(IslandPill, WidthProperty, startW, targetWidth, 300, AnimHelper.EaseOutExpo, ct);
        _ = AnimHelper.RunPropertyAsync(IslandPill, HeightProperty, startH, targetHeight, 300, AnimHelper.EaseOutExpo, ct);
    }

    private void PlayPillMorphBounce(PanelExpandAnchor expandAnchor = PanelExpandAnchor.Center)
    {
        if (_currentMode == IslandDisplayMode.Hidden)
        {
            return;
        }

        AnimHelper.EnsureTransforms(IslandPillContainer, out _, out var st, out _);
        var ct = (_pillDimAnimCts ??= new CancellationTokenSource()).Token;
        double startScale = expandAnchor == PanelExpandAnchor.Center ? 0.965 : 0.92;
        var spring = AnimHelper.CreateSpring(250, 22);
        _ = AnimHelper.RunPropertyAsync(st, ScaleTransform.ScaleXProperty, startScale, 1d, 260, spring, ct);
        _ = AnimHelper.RunPropertyAsync(st, ScaleTransform.ScaleYProperty, startScale, 1d, 260, spring, ct);
    }

    private void AnimateShow()
    {
        int seq = ++_islandAnimSeq;
        AnimHelper.CancelAndReset(ref _pillAnimCts);
        AnimHelper.CancelAndReset(ref _pillDimAnimCts);
        _pillAnimCts = new CancellationTokenSource();
        var ct = _pillAnimCts.Token;

        _isMainBlurSuspended = true;
        SyncBlurOverlay();

        IslandPillContainer.IsVisible = true;
        IslandPillContainer.Opacity = 1;

        AnimHelper.EnsureTransforms(IslandPillContainer, out var pillTt, out var pillSt, out _);
        AnimHelper.EnsureTransforms(PillContentHost, out _, out var contentSt, out _);

        double topOffset = Math.Round(GetActiveIslandTopOffsetDip());
        IslandAnimationStyle animStyle = _settingsService.Current.AnimationStyle;

        if (animStyle == IslandAnimationStyle.SmoothSlide)
        {
            IslandPill.Width = _targetPillWidth;
            IslandPill.Height = _targetPillHeight;

            pillTt.X = 0;
            pillTt.Y = -(_targetPillHeight + 28.0);
            pillSt.ScaleX = 0.96;
            pillSt.ScaleY = 0.96;
            IslandPillContainer.Opacity = 0;

            contentSt.ScaleX = 0.96;
            contentSt.ScaleY = 0.96;
            PillContentHost.Opacity = 0;

            var spring = AnimHelper.CreateSpring(240, 22);
            _ = AnimHelper.RunPropertyAsync(pillTt, TranslateTransform.YProperty, pillTt.Y, topOffset, 280, spring, ct);
            _ = AnimHelper.RunPropertyAsync(pillSt, ScaleTransform.ScaleXProperty, 0.96d, 1d, 260, spring, ct);
            _ = AnimHelper.RunPropertyAsync(pillSt, ScaleTransform.ScaleYProperty, 0.96d, 1d, 260, spring, ct);
            _ = AnimHelper.RunPropertyAsync(IslandPillContainer, OpacityProperty, 0d, 1d, 200, AnimHelper.EaseOutExpo, ct);

            AnimateShowContent(opacityDelayMs: 55, opacityDurationMs: 185, scaleDelayMs: 45, ct: ct);
            _ = ResumeMainBlurAfterDelayAsync(seq, 170);
            _ = ScheduleShowSettledAsync(seq, 240);
            return;
        }

        if (animStyle == IslandAnimationStyle.ElasticZoom)
        {
            IslandPill.Width = _targetPillWidth;
            IslandPill.Height = _targetPillHeight;

            pillTt.X = 0;
            pillTt.Y = topOffset;
            pillSt.ScaleX = 0.56;
            pillSt.ScaleY = 0.56;
            IslandPillContainer.Opacity = 0;

            contentSt.ScaleX = 0.88;
            contentSt.ScaleY = 0.88;
            PillContentHost.Opacity = 0;

            var spring = AnimHelper.CreateSpring(260, 20);
            _ = AnimHelper.RunPropertyAsync(pillSt, ScaleTransform.ScaleXProperty, 0.56d, 1d, 280, spring, ct);
            _ = AnimHelper.RunPropertyAsync(pillSt, ScaleTransform.ScaleYProperty, 0.56d, 1d, 280, spring, ct);
            _ = AnimHelper.RunPropertyAsync(IslandPillContainer, OpacityProperty, 0d, 1d, 185, AnimHelper.EaseOutExpo, ct);

            AnimateShowContent(opacityDelayMs: 65, opacityDurationMs: 180, scaleDelayMs: 55, ct: ct);
            _ = ResumeMainBlurAfterDelayAsync(seq, 175);
            _ = ScheduleShowSettledAsync(seq, 240);
            return;
        }

        // OrbDrop
        IslandPill.Width = 44;
        IslandPill.Height = 44;
        pillTt.X = 0;
        pillTt.Y = -48;
        pillSt.ScaleX = 0.72;
        pillSt.ScaleY = 0.72;
        IslandPillContainer.Opacity = 0;

        contentSt.ScaleX = 0.90;
        contentSt.ScaleY = 0.90;
        PillContentHost.Opacity = 0;

        var orbSpring = AnimHelper.CreateSpring(260, 22);
        _ = AnimHelper.RunPropertyAsync(pillTt, TranslateTransform.YProperty, -48d, topOffset, 260, orbSpring, ct);
        _ = AnimHelper.RunPropertyAsync(pillSt, ScaleTransform.ScaleXProperty, 0.72d, 1d, 260, orbSpring, ct);
        _ = AnimHelper.RunPropertyAsync(pillSt, ScaleTransform.ScaleYProperty, 0.72d, 1d, 260, orbSpring, ct);
        _ = AnimHelper.RunPropertyAsync(IslandPillContainer, OpacityProperty, 0d, 1d, 120, AnimHelper.EaseOutExpo, ct);

        _ = ResumeMainBlurAfterDelayAsync(seq, 135);

        int durationMs = _targetPillHeight > 200 ? 340 : 300;
        _ = RunOrbExpandAsync(seq, durationMs, ct);
        AnimateShowContent(opacityDelayMs: 145, opacityDurationMs: 200, scaleDelayMs: 140, ct: ct);
    }

    private async Task RunOrbExpandAsync(int seq, int durationMs, CancellationToken ct)
    {
        await Task.WhenAll(
            AnimHelper.RunPropertyAsync(IslandPill, WidthProperty, 44d, _targetPillWidth, durationMs, AnimHelper.EaseOutExpo, ct, delayMs: 115),
            AnimHelper.RunPropertyAsync(IslandPill, HeightProperty, 44d, _targetPillHeight, durationMs, AnimHelper.EaseOutExpo, ct, delayMs: 115));

        if (!ct.IsCancellationRequested && seq == _islandAnimSeq && _currentMode != IslandDisplayMode.Hidden && !_isClosing)
        {
            if (_currentMode == IslandDisplayMode.Media)
            {
                UpdateTitleMarquee(forceRestart: true);
            }
        }
    }

    private void AnimateShowContent(int opacityDelayMs, int opacityDurationMs, int scaleDelayMs, CancellationToken ct)
    {
        AnimHelper.EnsureTransforms(PillContentHost, out _, out var st, out _);
        var spring = AnimHelper.CreateSpring(240, 22);
        _ = AnimHelper.RunPropertyAsync(PillContentHost, OpacityProperty, 0d, 1d, opacityDurationMs, AnimHelper.EaseOutExpo, ct, opacityDelayMs);
        _ = AnimHelper.RunPropertyAsync(st, ScaleTransform.ScaleXProperty, st.ScaleX, 1d, 240, spring, ct, scaleDelayMs);
        _ = AnimHelper.RunPropertyAsync(st, ScaleTransform.ScaleYProperty, st.ScaleY, 1d, 240, spring, ct, scaleDelayMs);
    }

    private void AnimateHide()
    {
        int seq = ++_islandAnimSeq;
        AnimHelper.CancelAndReset(ref _pillAnimCts);
        AnimHelper.CancelAndReset(ref _pillDimAnimCts);
        _pillAnimCts = new CancellationTokenSource();
        var ct = _pillAnimCts.Token;

        double startW = IslandPill.Bounds.Width > 1 ? IslandPill.Bounds.Width : _targetPillWidth;
        double startH = IslandPill.Bounds.Height > 1 ? IslandPill.Bounds.Height : _targetPillHeight;
        IslandPill.Width = startW;
        IslandPill.Height = startH;

        AnimHelper.EnsureTransforms(IslandPillContainer, out var pillTt, out var pillSt, out _);
        IslandAnimationStyle animStyle = _settingsService.Current.AnimationStyle;

        _isMainBlurSuspended = true;
        SyncBlurOverlay();

        _ = RunHideAsync(seq, animStyle, startH, pillTt, pillSt, ct);
    }

    private async Task RunHideAsync(
        int seq,
        IslandAnimationStyle animStyle,
        double startH,
        TranslateTransform pillTt,
        ScaleTransform pillSt,
        CancellationToken ct)
    {
        if (animStyle == IslandAnimationStyle.SmoothSlide)
        {
            await Task.WhenAll(
                AnimHelper.RunPropertyAsync(PillContentHost, OpacityProperty, PillContentHost.Opacity, 0d, 100, AnimHelper.EaseOutCubic, ct),
                AnimHelper.RunPropertyAsync(pillTt, TranslateTransform.YProperty, pillTt.Y, -(startH + 28.0), 210, AnimHelper.EaseInOutCubic, ct),
                AnimHelper.RunPropertyAsync(IslandPillContainer, OpacityProperty, IslandPillContainer.Opacity, 0d, 170, AnimHelper.EaseOutCubic, ct, delayMs: 40));
            FinalizeHideAfterBatch(seq);
            return;
        }

        if (animStyle == IslandAnimationStyle.ElasticZoom)
        {
            await Task.WhenAll(
                AnimHelper.RunPropertyAsync(PillContentHost, OpacityProperty, PillContentHost.Opacity, 0d, 90, AnimHelper.EaseOutCubic, ct),
                AnimHelper.RunPropertyAsync(pillSt, ScaleTransform.ScaleXProperty, pillSt.ScaleX, 0.56d, 190, AnimHelper.EaseInOutCubic, ct),
                AnimHelper.RunPropertyAsync(pillSt, ScaleTransform.ScaleYProperty, pillSt.ScaleY, 0.56d, 190, AnimHelper.EaseInOutCubic, ct),
                AnimHelper.RunPropertyAsync(IslandPillContainer, OpacityProperty, IslandPillContainer.Opacity, 0d, 155, AnimHelper.EaseOutCubic, ct, delayMs: 35));
            FinalizeHideAfterBatch(seq);
            return;
        }

        // OrbDrop hide
        bool isLarge = startH > 140;
        int contractMs = isLarge ? 260 : 220;
        await Task.WhenAll(
            AnimHelper.RunPropertyAsync(PillContentHost, OpacityProperty, PillContentHost.Opacity, 0d, 85, AnimHelper.EaseOutCubic, ct),
            AnimHelper.RunPropertyAsync(IslandPill, WidthProperty, IslandPill.Width, 38d, contractMs, AnimHelper.EaseInOutQuad, ct),
            AnimHelper.RunPropertyAsync(IslandPill, HeightProperty, IslandPill.Height, 38d, contractMs, AnimHelper.EaseInOutQuad, ct),
            AnimHelper.RunPropertyAsync(pillTt, TranslateTransform.YProperty, pillTt.Y, -56d, 200, AnimHelper.EaseInOutCubic, ct, delayMs: contractMs - 110),
            AnimHelper.RunPropertyAsync(IslandPillContainer, OpacityProperty, IslandPillContainer.Opacity, 0d, 155, AnimHelper.EaseOutCubic, ct, delayMs: contractMs - 75));

        FinalizeHideAfterBatch(seq);
    }

    private void FinalizeHideAfterBatch(int seq)
    {
        if (seq == _islandAnimSeq && _currentMode == IslandDisplayMode.Hidden && !_isClosing)
        {
            IslandPillContainer.IsVisible = false;
            IslandPill.Width = _targetPillWidth;
            IslandPill.Height = _targetPillHeight;
            AnimHelper.EnsureTransforms(IslandPillContainer, out var pillTt, out var pillSt, out _);
            pillTt.Y = HiddenOffsetY;
            pillSt.ScaleX = 1;
            pillSt.ScaleY = 1;
            PillContentHost.Opacity = 1;
            _isMainBlurSuspended = false;
            SyncBlurOverlay();
        }
    }

    private async Task ResumeMainBlurAfterDelayAsync(int seq, int delayMs)
    {
        await Task.Delay(delayMs);
        if (!_isClosing && seq == _islandAnimSeq && _currentMode != IslandDisplayMode.Hidden)
        {
            _isMainBlurSuspended = false;
            SyncBlurOverlay();
        }
    }

    private async Task ScheduleShowSettledAsync(int seq, int delayMs)
    {
        await Task.Delay(delayMs);
        if (!_isClosing && seq == _islandAnimSeq && _currentMode != IslandDisplayMode.Hidden)
        {
            if (_currentMode == IslandDisplayMode.Media)
            {
                UpdateTitleMarquee(forceRestart: true);
                UpdateCompactTitleMarquee(forceRestart: true);
            }
        }
    }

    private void UpdateIslandVerticalOffset(bool animate)
    {
        double topOffset = Math.Round(GetActiveIslandTopOffsetDip());
        AnimHelper.EnsureTransforms(IslandPillContainer, out var pillTt, out _, out _);
        if (animate)
        {
            var cts = new CancellationTokenSource();
            _ = AnimHelper.RunPropertyAsync(pillTt, TranslateTransform.YProperty, pillTt.Y, topOffset, 240, AnimHelper.CreateSpring(240, 22), cts.Token);
        }
        else
        {
            pillTt.Y = topOffset;
        }

        SyncBlurOverlay();
        UpdateSatellites(_currentMode, _currentMode, animate: animate);
    }

    private void AnimateTopEventShow()
    {
        int seq = ++_topEventAnimSeq;
        AnimHelper.CancelAndReset(ref _topEventAnimCts);
        AnimHelper.CancelAndReset(ref _topEventDimCts);
        _topEventAnimCts = new CancellationTokenSource();
        var ct = _topEventAnimCts.Token;

        TopEventContainer.IsVisible = true;
        TopEventContainer.Opacity = 0;
        TopEventPill.IsVisible = true;
        TopEventPill.Opacity = 1;
        TopEventPill.IsHitTestVisible = true;
        TopEventPill.Width = 42;
        TopEventPill.Height = 42;

        AnimHelper.EnsureTransforms(TopEventContainer, out var teTt, out var teSt, out _);
        AnimHelper.EnsureTransforms(SystemEventView, out _, out var svSt, out _);

        teTt.Y = -46;
        teSt.ScaleX = 0.72;
        teSt.ScaleY = 0.72;
        svSt.ScaleX = 0.88;
        svSt.ScaleY = 0.88;
        SystemEventView.Opacity = 0;

        double targetY = Math.Round(GetTopEventPillYDip());
        var spring = AnimHelper.CreateSpring(250, 22);
        _ = AnimHelper.RunPropertyAsync(teTt, TranslateTransform.YProperty, -46d, targetY, 260, spring, ct);
        _ = AnimHelper.RunPropertyAsync(teSt, ScaleTransform.ScaleXProperty, 0.72d, 1d, 260, spring, ct);
        _ = AnimHelper.RunPropertyAsync(teSt, ScaleTransform.ScaleYProperty, 0.72d, 1d, 260, spring, ct);
        _ = AnimHelper.RunPropertyAsync(TopEventContainer, OpacityProperty, 0d, 1d, 120, AnimHelper.EaseOutExpo, ct);

        _isTopEventBlurSuspended = true;
        SyncBlurOverlay();
        _ = ResumeTopEventBlurAfterOrbDropAsync(seq);

        _ = AnimHelper.RunPropertyAsync(TopEventPill, WidthProperty, 42d, SystemEventPillWidth, 310, AnimHelper.EaseOutExpo, ct, delayMs: 120);
        _ = AnimHelper.RunPropertyAsync(TopEventPill, HeightProperty, 42d, SystemEventPillHeight, 280, AnimHelper.EaseOutCubic, ct, delayMs: 120);
        _ = AnimHelper.RunPropertyAsync(SystemEventView, OpacityProperty, 0d, 1d, 190, AnimHelper.EaseOutExpo, ct, delayMs: 150);
        _ = AnimHelper.RunPropertyAsync(svSt, ScaleTransform.ScaleXProperty, 0.88d, 1d, 240, spring, ct, delayMs: 145);
        _ = AnimHelper.RunPropertyAsync(svSt, ScaleTransform.ScaleYProperty, 0.88d, 1d, 240, spring, ct, delayMs: 145);
    }

    private void AnimateTopEventHide()
    {
        int seq = ++_topEventAnimSeq;
        AnimHelper.CancelAndReset(ref _topEventAnimCts);
        AnimHelper.CancelAndReset(ref _topEventDimCts);
        _topEventAnimCts = new CancellationTokenSource();
        var ct = _topEventAnimCts.Token;

        double startW = TopEventPill.Bounds.Width > 1 ? TopEventPill.Bounds.Width : SystemEventPillWidth;
        double startH = TopEventPill.Bounds.Height > 1 ? TopEventPill.Bounds.Height : SystemEventPillHeight;
        TopEventPill.Width = startW;
        TopEventPill.Height = startH;
        TopEventPill.IsHitTestVisible = false;

        _isTopEventBlurSuspended = true;
        SyncBlurOverlay();

        _ = RunTopEventHideAsync(seq, ct);
    }

    private async Task RunTopEventHideAsync(int seq, CancellationToken ct)
    {
        AnimHelper.EnsureTransforms(TopEventContainer, out var teTt, out _, out _);

        await Task.WhenAll(
            AnimHelper.RunPropertyAsync(SystemEventView, OpacityProperty, SystemEventView.Opacity, 0d, 85, AnimHelper.EaseOutCubic, ct),
            AnimHelper.RunPropertyAsync(TopEventPill, WidthProperty, TopEventPill.Width, 36d, 255, AnimHelper.EaseInOutQuad, ct),
            AnimHelper.RunPropertyAsync(TopEventPill, HeightProperty, TopEventPill.Height, 36d, 255, AnimHelper.EaseInOutQuad, ct),
            AnimHelper.RunPropertyAsync(teTt, TranslateTransform.YProperty, teTt.Y, -54d, 200, AnimHelper.EaseInOutCubic, ct, delayMs: 140),
            AnimHelper.RunPropertyAsync(TopEventContainer, OpacityProperty, TopEventContainer.Opacity, 0d, 160, AnimHelper.EaseOutCubic, ct, delayMs: 180));

        if (!ct.IsCancellationRequested && seq == _topEventAnimSeq && !_isTopEventVisible && !_isClosing)
        {
            teTt.Y = HiddenOffsetY;
            TopEventPill.Width = SystemEventPillWidth;
            TopEventPill.Height = SystemEventPillHeight;
            TopEventContainer.IsVisible = false;
            _isTopEventBlurSuspended = false;
            SyncBlurOverlay();
        }
    }

    private async Task ResumeTopEventBlurAfterOrbDropAsync(int seq)
    {
        await Task.Delay(135);
        if (!_isClosing && seq == _topEventAnimSeq && _isTopEventVisible)
        {
            _isTopEventBlurSuspended = false;
            SyncBlurOverlay();
        }
    }

    private void UpdateTopEventPosition(bool animate)
    {
        double targetY = Math.Round(GetTopEventPillYDip());
        AnimHelper.EnsureTransforms(TopEventContainer, out var teTt, out _, out _);
        if (animate)
        {
            AnimHelper.CancelAndReset(ref _topEventDimCts);
            _topEventDimCts = new CancellationTokenSource();
            _ = AnimHelper.RunPropertyAsync(teTt, TranslateTransform.YProperty, teTt.Y, targetY, 240, AnimHelper.CreateSpring(240, 22), _topEventDimCts.Token);
        }
        else
        {
            teTt.Y = targetY;
        }

        SyncBlurOverlay();
    }

    private void ApplyPillCornerRadius(double bottomRadius)
    {
        var s = _settingsService.Current;
        bool isNotch = s.AppearanceStyle == IslandAppearanceStyle.Notch;
        IslandPill.CornerRadius = isNotch
            ? new CornerRadius(0, 0, bottomRadius, bottomRadius)
            : new CornerRadius(bottomRadius);
        IslandPill.BorderThickness = s.ShowBorder
            ? (isNotch ? new Thickness(1, 0, 1, 1) : new Thickness(1))
            : new Thickness(0);

        SyncBlurOverlay();
    }

    private void OnIslandPillSizeChanged(object? sender, SizeChangedEventArgs e)
    {
        SyncBlurOverlay();
    }

    private void OnTopEventPillSizeChanged(object? sender, SizeChangedEventArgs e)
    {
        SyncBlurOverlay();
    }

    private void ApplyAppearanceSettings(bool animatePosition)
    {
        var s = _settingsService.Current;
        _blurOverlay?.SetBlurIntensity(s.BlurIntensityPercent);

        byte alpha = (byte)Math.Round(Math.Clamp(s.OpacityPercent, 20.0, 100.0) * 2.55);
        var bgBrush = new SolidColorBrush(Color.FromArgb(alpha, 9, 9, 12));
        IslandPill.Background = bgBrush;
        TopEventPill.Background = bgBrush;
        LeftSatelliteButton.Background = bgBrush;
        RightSatelliteButton.Background = bgBrush;

        Color accent = ResolveEffectiveAccentColor();
        var accentBrush = new SolidColorBrush(accent);
        NotificationAppText.Foreground = accentBrush;
        ApplyControlCenterIconColors(accent);
        ApplyControlCenterSliderAccent(accent);
        if (_currentMode == IslandDisplayMode.Calendar)
        {
            SyncCalendarViewUi();
        }

        if (_currentMode != IslandDisplayMode.Hidden)
        {
            ComputeModePillDimensions(_currentMode, out double nextW, out double nextH, out double nextRadius);
            if (Math.Abs(nextW - _targetPillWidth) > 0.5 ||
                Math.Abs(nextH - _targetPillHeight) > 0.5 ||
                Math.Abs(nextRadius - _currentCornerRadius) > 0.5)
            {
                _targetPillWidth = nextW;
                _targetPillHeight = nextH;
                _currentCornerRadius = nextRadius;
                IslandPill.Width = nextW;
                IslandPill.Height = nextH;
                UpdateSatellites(_currentMode, _currentMode, animate: false);
            }
        }

        ApplyMediaAdaptiveAppearance();
        ApplyBorderAndShadowSettings();
        ApplyPillCornerRadius(_currentCornerRadius);
        SyncBlurOverlay();

        if (animatePosition && _currentMode != IslandDisplayMode.Hidden)
        {
            UpdateIslandVerticalOffset(animate: true);
        }

        if (animatePosition && _isTopEventVisible)
        {
            UpdateTopEventPosition(animate: true);
        }
    }

    private void ApplyMediaAdaptiveAppearance()
    {
        var s = _settingsService.Current;
        byte glassAlpha = (byte)Math.Round(Math.Clamp(s.OpacityPercent, 20.0, 100.0) * 2.55);
        Color effectiveAccent = ResolveEffectiveAccentColor();
        bool useMediaThemeEverywhere = s.UseMediaThemeForAccent && _mediaPalette is not null && _currentMode != IslandDisplayMode.Hidden;
        bool isMediaClosing = _currentMode == IslandDisplayMode.Hidden && MediaView.IsVisible;
        bool isMediaAdaptive = (_currentMode == IslandDisplayMode.Media || isMediaClosing || useMediaThemeEverywhere) && _mediaPalette is not null;

        SyncBlurOverlay();

        if (isMediaAdaptive && _mediaPalette is { } pal)
        {
            Color mediaBaseDark = Color.FromArgb(glassAlpha, 9, 9, 12);
            Color topTint = BlendColor(mediaBaseDark, pal.TintColor, 0.62, glassAlpha);
            Color bottomTint = BlendColor(mediaBaseDark, pal.SecondaryTintColor, 0.44, glassAlpha);

            var gradient = new LinearGradientBrush
            {
                StartPoint = new RelativePoint(0, 0, RelativeUnit.Relative),
                EndPoint = new RelativePoint(1, 1, RelativeUnit.Relative),
                GradientStops =
                {
                    new GradientStop(topTint, 0.0),
                    new GradientStop(bottomTint, 1.0)
                }
            };
            IslandPill.Background = gradient;
            LeftSatelliteButton.Background = gradient;
            RightSatelliteButton.Background = gradient;

            var mediaAccentBrush = new SolidColorBrush(pal.AccentColor);
            var effectiveBrush = new SolidColorBrush(effectiveAccent);
            NotificationAppText.Foreground = effectiveBrush;
            MediaSourceText.Foreground = mediaAccentBrush;
            MediaProgressFill.Background = mediaAccentBrush;
            MediaProgressThumb.Background = mediaAccentBrush;

            var buttonBg = new SolidColorBrush(Color.FromArgb(0x3D, pal.AccentColor.R, pal.AccentColor.G, pal.AccentColor.B));
            PlayPauseButton.Background = buttonBg;
            CompactPlayPauseButton.Background = buttonBg;

            Color brightEq = BlendColor(pal.AccentColor, Color.FromArgb(0xFF, 0xFF, 0xFF, 0xFF), 0.22, 0xFF);
            Color midEq = BlendColor(pal.AccentColor, pal.TintColor, 0.18, 0xFF);
            EqBar1.Background = mediaAccentBrush;
            EqBar2.Background = new SolidColorBrush(brightEq);
            EqBar3.Background = mediaAccentBrush;
            EqBar4.Background = new SolidColorBrush(midEq);

            ApplyMediaTransportButtonColors(pal.AccentColor);
            ApplyControlCenterIconColors(effectiveAccent);
            ApplyControlCenterSliderAccent(effectiveAccent);
            if (_currentMode == IslandDisplayMode.Calendar)
            {
                SyncCalendarViewUi();
            }
        }
        else if (_currentMode == IslandDisplayMode.Hidden)
        {
            ApplyBorderAndShadowSettings();
            return;
        }
        else
        {
            var standardBg = new SolidColorBrush(Color.FromArgb(glassAlpha, 9, 9, 12));
            IslandPill.Background = standardBg;
            LeftSatelliteButton.Background = standardBg;
            RightSatelliteButton.Background = standardBg;

            var accentBrush = new SolidColorBrush(effectiveAccent);
            NotificationAppText.Foreground = accentBrush;
            MediaSourceText.Foreground = accentBrush;
            MediaProgressFill.Background = accentBrush;
            MediaProgressThumb.Background = accentBrush;
            ApplyMediaTransportButtonColors(effectiveAccent);

            PlayPauseButton.ClearValue(BackgroundProperty);
            CompactPlayPauseButton.ClearValue(BackgroundProperty);
            EqBar1.Background = DefaultEqBar1Brush;
            EqBar2.Background = DefaultEqBar2Brush;
            EqBar3.Background = DefaultEqBar3Brush;
            EqBar4.Background = DefaultEqBar4Brush;

            ApplyControlCenterIconColors(effectiveAccent);
            ApplyControlCenterSliderAccent(effectiveAccent);
            if (_currentMode == IslandDisplayMode.Calendar)
            {
                SyncCalendarViewUi();
            }
        }

        ApplyBorderAndShadowSettings();
    }

    private Color ResolveEffectiveAccentColor()
    {
        var s = _settingsService.Current;
        if (s.UseMediaThemeForAccent && _mediaPalette is { } mediaPal)
        {
            return mediaPal.AccentColor;
        }

        if (s.UseWallpaperAccentColor && _wallpaperAccentColor is { } wallColor)
        {
            return wallColor;
        }

        return ParseHexColor(s.AccentColorHex, Color.FromArgb(0xFF, 0x38, 0xBD, 0xF8));
    }

    private async Task RefreshWallpaperAccentAsync(bool forceRefresh = false)
    {
        Color? extracted = await WallpaperAccentHelper.GetWallpaperAccentColorAsync(forceRefresh);
        if (_isClosing)
        {
            return;
        }

        _wallpaperAccentColor = extracted;
        if (_settingsService.Current.UseWallpaperAccentColor)
        {
            ApplyAppearanceSettings(animatePosition: false);
        }
    }

    private void ApplyControlCenterSliderAccent(Color accent)
    {
        foreach (string key in new[]
        {
            "SliderTrackValueFill",
            "SliderTrackValueFillPointerOver",
            "SliderTrackValueFillPressed",
            "SliderThumbBackground",
            "SliderThumbBackgroundPointerOver",
            "SliderThumbBackgroundPressed"
        })
        {
            if (ControlCenterView.Resources.TryGetResource(key, ActualThemeVariant, out object? obj) && obj is SolidColorBrush brush)
            {
                brush.Color = accent;
            }
        }
    }

    private void ApplyControlCenterIconColors(Color effectiveAccent)
    {
        var s = _settingsService.Current;
        ControlIconColorStyle style = s.ApplyAccentToControlIcons
            ? ControlIconColorStyle.Accent
            : s.ControlIconColorStyle;

        if (style == ControlIconColorStyle.Accent)
        {
            var accentBrush = new SolidColorBrush(effectiveAccent);
            foreach (TextBlock icon in new[]
            {
                CtrlIcon1, CtrlIcon2, CtrlIcon3, CtrlIcon4, CtrlVoiceGlyph, CtrlIcon6,
                CtrlDndGlyph, CtrlIcon8, CtrlIcon9, CtrlIcon10, CtrlIcon11, CtrlIcon12
            })
            {
                icon.Foreground = accentBrush;
            }
            return;
        }

        if (style == ControlIconColorStyle.Monochrome)
        {
            var monoBrush = new SolidColorBrush(Color.FromArgb(0xFF, 0xF4, 0xF4, 0xF5));
            foreach (TextBlock icon in new[]
            {
                CtrlIcon1, CtrlIcon2, CtrlIcon3, CtrlIcon4, CtrlVoiceGlyph, CtrlIcon6,
                CtrlDndGlyph, CtrlIcon8, CtrlIcon9, CtrlIcon10, CtrlIcon11, CtrlIcon12
            })
            {
                icon.Foreground = monoBrush;
            }
            return;
        }

        CtrlIcon1.Foreground = new SolidColorBrush(Color.FromArgb(0xFF, 0x38, 0xBD, 0xF8));
        CtrlIcon2.Foreground = new SolidColorBrush(Color.FromArgb(0xFF, 0x34, 0xD3, 0x99));
        CtrlIcon3.Foreground = new SolidColorBrush(Color.FromArgb(0xFF, 0xA7, 0x8B, 0xFA));
        CtrlIcon4.Foreground = new SolidColorBrush(Color.FromArgb(0xFF, 0xF4, 0x72, 0xB6));
        CtrlVoiceGlyph.Foreground = new SolidColorBrush(Color.FromArgb(0xFF, 0xF8, 0x71, 0x71));
        CtrlIcon6.Foreground = new SolidColorBrush(Color.FromArgb(0xFF, 0xFB, 0xBF, 0x24));
        CtrlDndGlyph.Foreground = new SolidColorBrush(Color.FromArgb(0xFF, 0xA7, 0x8B, 0xFA));
        CtrlIcon8.Foreground = new SolidColorBrush(Color.FromArgb(0xFF, 0x38, 0xBD, 0xF8));
        CtrlIcon9.Foreground = new SolidColorBrush(Color.FromArgb(0xFF, 0x60, 0xA5, 0xFA));
        CtrlIcon10.Foreground = new SolidColorBrush(Color.FromArgb(0xFF, 0x34, 0xD3, 0x99));
        CtrlIcon11.Foreground = new SolidColorBrush(Color.FromArgb(0xFF, 0xFB, 0xBF, 0x24));
        CtrlIcon12.Foreground = new SolidColorBrush(Color.FromArgb(0xFF, 0xCB, 0xD5, 0xE1));
    }

    private void ApplyBorderAndShadowSettings()
    {
        var s = _settingsService.Current;
        bool isNotch = s.AppearanceStyle == IslandAppearanceStyle.Notch;

        if (s.ShowBorder)
        {
            byte borderAlpha = (byte)Math.Round(Math.Clamp(s.BorderOpacityPercent, 5.0, 100.0) * 2.55);
            Color pillBorderColor = (_currentMode == IslandDisplayMode.Media && _mediaPalette is { } pal)
                ? Color.FromArgb(borderAlpha, pal.AccentColor.R, pal.AccentColor.G, pal.AccentColor.B)
                : Color.FromArgb(borderAlpha, 0xFF, 0xFF, 0xFF);

            IslandPill.BorderThickness = isNotch ? new Thickness(1, 0, 1, 1) : new Thickness(1);
            IslandPill.BorderBrush = new SolidColorBrush(pillBorderColor);

            var satBorderBrush = new SolidColorBrush(Color.FromArgb(borderAlpha, 0xFF, 0xFF, 0xFF));
            LeftSatelliteButton.BorderThickness = new Thickness(1);
            LeftSatelliteButton.BorderBrush = satBorderBrush;
            RightSatelliteButton.BorderThickness = new Thickness(1);
            RightSatelliteButton.BorderBrush = satBorderBrush;

            TopEventPill.BorderThickness = new Thickness(1);
            if (_activeSystemEvent is not null)
            {
                Color evAccent = ParseHexColor(_activeSystemEvent.AccentHex, Color.FromArgb(0xFF, 0x34, 0xD3, 0x99));
                TopEventPill.BorderBrush = new SolidColorBrush(Color.FromArgb(borderAlpha, evAccent.R, evAccent.G, evAccent.B));
            }
            else
            {
                TopEventPill.BorderBrush = satBorderBrush;
            }
        }
        else
        {
            IslandPill.BorderThickness = new Thickness(0);
            LeftSatelliteButton.BorderThickness = new Thickness(0);
            RightSatelliteButton.BorderThickness = new Thickness(0);
            TopEventPill.BorderThickness = new Thickness(0);
        }

        if (s.ShowShadow)
        {
            double opacityFactor = Math.Clamp(s.ShadowOpacityPercent / 100.0, 0.1, 1.0);
            byte pillAlpha = (byte)Math.Clamp(Math.Round(152 * opacityFactor), 0, 255);
            byte satAlpha = (byte)Math.Clamp(Math.Round(140 * opacityFactor), 0, 255);
            byte topAlpha = (byte)Math.Clamp(Math.Round(148 * opacityFactor), 0, 255);

            IslandPill.BoxShadow = new BoxShadows(new BoxShadow { OffsetX = 0, OffsetY = 2, Blur = 18, Color = Color.FromArgb(pillAlpha, 0, 0, 0) });
            LeftSatelliteContainer.BoxShadow = new BoxShadows(new BoxShadow { OffsetX = 0, OffsetY = 2, Blur = 14, Color = Color.FromArgb(satAlpha, 0, 0, 0) });
            RightSatelliteContainer.BoxShadow = new BoxShadows(new BoxShadow { OffsetX = 0, OffsetY = 2, Blur = 14, Color = Color.FromArgb(satAlpha, 0, 0, 0) });
            TopEventPill.BoxShadow = new BoxShadows(new BoxShadow { OffsetX = 0, OffsetY = 2, Blur = 16, Color = Color.FromArgb(topAlpha, 0, 0, 0) });
        }
        else
        {
            IslandPill.BoxShadow = default;
            LeftSatelliteContainer.BoxShadow = default;
            RightSatelliteContainer.BoxShadow = default;
            TopEventPill.BoxShadow = default;
        }
    }

    private static Color BlendColor(Color a, Color b, double weightB, byte alpha)
    {
        double wB = Math.Clamp(weightB, 0.0, 1.0);
        double wA = 1.0 - wB;
        return Color.FromArgb(
            alpha,
            (byte)Math.Clamp(Math.Round(a.R * wA + b.R * wB), 0, 255),
            (byte)Math.Clamp(Math.Round(a.G * wA + b.G * wB), 0, 255),
            (byte)Math.Clamp(Math.Round(a.B * wA + b.B * wB), 0, 255));
    }

    private static Color ParseHexColor(string hex, Color fallback)
    {
        if (string.IsNullOrWhiteSpace(hex))
        {
            return fallback;
        }

        string clean = hex.Trim().TrimStart('#');
        if (clean.Length == 6 &&
            byte.TryParse(clean.AsSpan(0, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out byte r) &&
            byte.TryParse(clean.AsSpan(2, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out byte g) &&
            byte.TryParse(clean.AsSpan(4, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out byte b))
        {
            return Color.FromArgb(0xFF, r, g, b);
        }

        return fallback;
    }

    private void UpdateClockDisplay()
    {
        var now = DateTime.Now;
        var systemCulture = CultureInfo.CurrentCulture;
        string timeText = now.ToString("t", systemCulture);
        ClockHoursMinutesText.Text = timeText;
        ControlHeaderClockText.Text = timeText;
        CalendarLiveTimeText.Text = timeText;
        CalendarTodayLabelText.Text = $"hoje, {now.ToString("dd MMM", systemCulture)}";
        DateText.Text = now.ToString("ddd, dd MMM", systemCulture).Replace(".", "");
        DateText.Foreground = MutedTextBrush;
    }

    private void OnWeatherUpdated(WeatherInfo weather, string statusMessage)
    {
        if (_isClosing)
        {
            return;
        }

        Color accent = ParseHexColor(weather.AccentHex, Color.FromArgb(0xFF, 0xA1, 0xA1, 0xAA));
        var accentBrush = new SolidColorBrush(accent);
        ClockWeatherIcon.Text = weather.Glyph;
        ClockWeatherIcon.Foreground = accentBrush;
        ClockWeatherTempText.Text = weather.TemperatureText;
        ControlHeaderWeatherGlyph.Text = weather.Glyph;
        ControlHeaderWeatherGlyph.Foreground = accentBrush;
        ControlHeaderWeatherTempText.Text = weather.TemperatureText;

        string tooltip = weather.HasData
            ? $"{weather.LocationName} · {weather.ConditionText}"
            : "Clique para adicionar sua localização";
        ToolTip.SetTip(WeatherSummaryPanel, tooltip);

        WeatherDetailIcon.Text = weather.Glyph;
        WeatherDetailIcon.Foreground = accentBrush;
        WeatherDetailTempText.Text = weather.TemperatureText;
        WeatherDetailLocationText.Text = string.IsNullOrWhiteSpace(weather.LocationName)
            ? "Sem localização"
            : weather.LocationName;
        WeatherDetailConditionText.Text = weather.ConditionText;
        WeatherDetailRainText.Text = $"{weather.PrecipitationProbabilityPercent}%";
        WeatherDetailMinMaxText.Text = weather.MinMaxTempText;
        WeatherDetailHumidityText.Text = weather.HumidityText;
        WeatherDetailWindText.Text = weather.WindSpeedText;

        if (_currentMode == IslandDisplayMode.Weather)
        {
            if (weather.HasData)
            {
                _isWeatherEditingLocation = false;
                HidePillWeatherSuggestions(resizePill: false);
            }
            SyncWeatherViewUi();
            ResizeWeatherPillHeight(animate: true);
        }
    }

    private void UpdateSystemEventUi(SystemEventAlert alert)
    {
        Color accent = ParseHexColor(alert.AccentHex, Color.FromArgb(0xFF, 0x34, 0xD3, 0x99));
        var fgBrush = new SolidColorBrush(accent);
        var bgBrush = new SolidColorBrush(Color.FromArgb(0x28, accent.R, accent.G, accent.B));
        var borderBrush = new SolidColorBrush(Color.FromArgb(0x66, accent.R, accent.G, accent.B));

        SystemEventIconBadge.Background = bgBrush;
        SystemEventIconBadge.BorderBrush = borderBrush;
        SystemEventIconGlyph.Text = alert.Glyph;
        SystemEventIconGlyph.Foreground = fgBrush;

        if (_settingsService.Current.ShowBorder)
        {
            byte borderAlpha = (byte)Math.Round(Math.Clamp(_settingsService.Current.BorderOpacityPercent, 5.0, 100.0) * 2.55);
            TopEventPill.BorderThickness = new Thickness(1);
            TopEventPill.BorderBrush = new SolidColorBrush(Color.FromArgb(borderAlpha, accent.R, accent.G, accent.B));
        }
        else
        {
            TopEventPill.BorderThickness = new Thickness(0);
        }

        SystemEventTitleText.Text = alert.Title;
        SystemEventSubtitleText.Text = alert.Subtitle;

        if (alert.BatteryPercent is int pct)
        {
            SystemEventBatteryBox.IsVisible = true;
            SystemEventBadgePill.IsVisible = false;
            SystemEventBatteryFill.Background = fgBrush;
            SystemEventBatteryPctText.Foreground = fgBrush;
            SystemEventBatteryPctText.Text = $"{pct}%";
        }
        else if (!string.IsNullOrEmpty(alert.BadgeText))
        {
            SystemEventBatteryBox.IsVisible = false;
            SystemEventBadgePill.IsVisible = true;
            SystemEventBadgePill.Background = bgBrush;
            SystemEventBadgePill.BorderBrush = borderBrush;
            SystemEventBadgeText.Foreground = fgBrush;
            SystemEventBadgeText.Text = alert.BadgeText;
        }
        else
        {
            SystemEventBatteryBox.IsVisible = false;
            SystemEventBadgePill.IsVisible = false;
        }
    }

    private void PlaySystemEventAnimations(SystemEventAlert alert, bool delayForOrbDrop)
    {
        AnimHelper.CancelAndReset(ref _sysEventAnimCts);
        _sysEventAnimCts = new CancellationTokenSource();
        var ct = _sysEventAnimCts.Token;
        int delayMs = delayForOrbDrop ? 160 : 0;

        AnimHelper.EnsureTransforms(SystemEventIconBadge, out _, out var badgeSt, out _);
        badgeSt.ScaleX = 0.45;
        badgeSt.ScaleY = 0.45;
        var badgeSpring = AnimHelper.CreateSpring(260, 18);
        _ = AnimHelper.RunPropertyAsync(badgeSt, ScaleTransform.ScaleXProperty, 0.45d, 1d, 280, badgeSpring, ct, delayMs);
        _ = AnimHelper.RunPropertyAsync(badgeSt, ScaleTransform.ScaleYProperty, 0.45d, 1d, 280, badgeSpring, ct, delayMs);

        if (alert.BatteryPercent is int pct)
        {
            double targetScaleX = Math.Clamp(pct / 100.0, 0.06, 1.0);
            AnimHelper.EnsureTransforms(SystemEventBatteryFill, out _, out var batSt, out _);
            batSt.ScaleX = 0.05;
            _ = AnimHelper.RunPropertyAsync(batSt, ScaleTransform.ScaleXProperty, 0.05d, targetScaleX, 480, AnimHelper.EaseOutExpo, ct, delayMs);
        }
    }

    private void OnTopEventPillPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        DismissTopSystemEvent();
    }

    // Gesture & pointer interactions on IslandPill
    private void OnPillPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (_currentMode is IslandDisplayMode.Hidden or IslandDisplayMode.Notification)
        {
            return;
        }

        if (_currentMode == IslandDisplayMode.Weather && _isWeatherEditingLocation)
        {
            return;
        }

        if (_currentMode == IslandDisplayMode.ControlCenter &&
            e.Source is Visual src &&
            (IsDescendantOf(src, ControlVolumeSlider) || IsDescendantOf(src, ControlBrightnessSlider)))
        {
            return;
        }

        if (_currentMode == IslandDisplayMode.Media &&
            _isMediaExpanded &&
            _isLyricsPaneOpen &&
            e.Source is Visual mediaSrc &&
            IsDescendantOf(mediaSrc, MediaLyricsPanel))
        {
            return;
        }

        var point = e.GetCurrentPoint(IslandPill);
        if (!point.Properties.IsLeftButtonPressed)
        {
            return;
        }

        _isPointerTracking = true;
        _isDraggingHorizontally = false;
        _swipeTriggeredDuringDrag = false;
        _trackedPointer = e.Pointer;
        _pointerPressPoint = point.Position;
    }

    private void OnPillPointerMoved(object? sender, PointerEventArgs e)
    {
        if (!_isPointerTracking || !ReferenceEquals(e.Pointer, _trackedPointer))
        {
            return;
        }

        var current = e.GetPosition(IslandPill);
        double dx = current.X - _pointerPressPoint.X;
        double dy = current.Y - _pointerPressPoint.Y;

        if (!_isDraggingHorizontally && Math.Abs(dx) > 12 && Math.Abs(dx) > Math.Abs(dy) * 1.2)
        {
            _isDraggingHorizontally = true;
            e.Pointer.Capture(IslandPill);
        }

        if (_isDraggingHorizontally && !_swipeTriggeredDuringDrag)
        {
            if (_currentActivePanel is not null)
            {
                AnimHelper.EnsureTransforms(_currentActivePanel, out var tt, out _, out _);
                tt.X = Math.Clamp(dx * 0.28, -18.0, 18.0);
            }

            if (Math.Abs(dx) >= 36)
            {
                _swipeTriggeredDuringDrag = true;
                ReleasePointerTracking();
                HandleHorizontalSwipe(dx);
            }
        }
    }

    private void OnPillPointerReleased(object? sender, PointerReleasedEventArgs e)
    {
        if (!_isPointerTracking || !ReferenceEquals(e.Pointer, _trackedPointer))
        {
            return;
        }

        var releasePos = e.GetPosition(IslandPill);
        double dx = releasePos.X - _pointerPressPoint.X;
        double dy = releasePos.Y - _pointerPressPoint.Y;
        bool wasDragging = _isDraggingHorizontally;
        bool alreadySwiped = _swipeTriggeredDuringDrag;

        ReleasePointerTracking();

        if (alreadySwiped)
        {
            return;
        }

        if (wasDragging && Math.Abs(dx) >= 24)
        {
            HandleHorizontalSwipe(dx);
            return;
        }

        if (_currentActivePanel is not null)
        {
            AnimHelper.EnsureTransforms(_currentActivePanel, out var tt, out _, out _);
            if (Math.Abs(tt.X) > 0.1)
            {
                var cts = new CancellationTokenSource();
                _ = AnimHelper.RunPropertyAsync(tt, TranslateTransform.XProperty, tt.X, 0d, 180, AnimHelper.CreateSpring(240, 22), cts.Token);
            }
        }

        if (!wasDragging &&
            Math.Abs(dx) < 10 &&
            Math.Abs(dy) < 10)
        {
            if (_currentMode == IslandDisplayMode.Clock)
            {
                if (IsPointInsideElement(releasePos, ClockSummaryPanel))
                {
                    _isCalendarPageOpen = true;
                    _isWeatherPageOpen = false;
                    _isControlCenterOpen = false;
                    _displayedCalendarMonth = new DateTime(DateTime.Today.Year, DateTime.Today.Month, 1);
                    _pendingSlideFromLeft = true;
                    EvaluateDisplayMode();
                }
                else if (IsPointInsideElement(releasePos, WeatherSummaryPanel))
                {
                    _isWeatherPageOpen = true;
                    _isCalendarPageOpen = false;
                    _isControlCenterOpen = false;
                    _isWeatherEditingLocation = !_weatherService.CurrentWeather.HasData;
                    _pendingSlideFromLeft = false;
                    EvaluateDisplayMode();
                }
                else
                {
                    _isControlCenterOpen = true;
                    _isCalendarPageOpen = false;
                    _isWeatherPageOpen = false;
                    _pendingSlideFromLeft = null;
                    EvaluateDisplayMode();
                }
            }
            else if (_currentMode == IslandDisplayMode.Media)
            {
                Control coverTarget = _isMediaExpanded ? ExpandedAlbumArtBox : CompactAlbumArtBox;
                if (IsPointInsideElement(releasePos, coverTarget))
                {
                    PlayCoverOpenFeedbackAnimation(coverTarget);
                    _ = _mediaService.ActivateSourceAppAsync();
                    return;
                }

                if (!_isMediaExpanded ||
                    (!IsPointInsideElement(releasePos, MediaProgressTrack) &&
                     !(_isLyricsPaneOpen && MediaLyricsPanel.IsVisible && IsPointInsideElement(releasePos, MediaLyricsPanel))))
                {
                    SetMediaExpanded(!_isMediaExpanded);
                }
            }
        }
    }

    private void PlayCoverOpenFeedbackAnimation(Control coverTarget)
    {
        AnimHelper.CancelAndReset(ref _coverBounceCts);
        _coverBounceCts = new CancellationTokenSource();
        AnimHelper.EnsureTransforms(coverTarget, out _, out var st, out _);
        var spring = AnimHelper.CreateSpring(260, 20);
        _ = AnimHelper.RunPropertyAsync(st, ScaleTransform.ScaleXProperty, 0.86d, 1d, 220, spring, _coverBounceCts.Token);
        _ = AnimHelper.RunPropertyAsync(st, ScaleTransform.ScaleYProperty, 0.86d, 1d, 220, spring, _coverBounceCts.Token);
    }

    private bool IsPointInsideElement(Point pillPoint, Control element)
    {
        var topLeft = element.TranslatePoint(new Point(0, 0), IslandPill);
        if (topLeft is not { } origin)
        {
            return false;
        }

        return pillPoint.X >= origin.X - 8 &&
               pillPoint.X <= origin.X + element.Bounds.Width + 12 &&
               pillPoint.Y >= origin.Y - 8 &&
               pillPoint.Y <= origin.Y + element.Bounds.Height + 8;
    }

    private void HandleHorizontalSwipe(double dx)
    {
        bool swipedRight = dx > 0;

        if (_currentMode == IslandDisplayMode.Calendar)
        {
            _isCalendarPageOpen = false;
            _pendingSlideFromLeft = swipedRight;
            EvaluateDisplayMode();
            return;
        }

        if (_currentMode == IslandDisplayMode.ControlCenter)
        {
            SetControlCenterPage(_controlCenterPage == 0 ? 1 : 0, animate: true);
            return;
        }

        if (_currentMode == IslandDisplayMode.Weather)
        {
            _isWeatherPageOpen = false;
            _isWeatherEditingLocation = false;
            _pendingSlideFromLeft = swipedRight;
            EvaluateDisplayMode();
        }
    }

    private void OnPillPointerCaptureLost(object? sender, PointerCaptureLostEventArgs e)
    {
        if (_isPointerTracking)
        {
            ReleasePointerTracking();
            if (_currentActivePanel is not null)
            {
                AnimHelper.EnsureTransforms(_currentActivePanel, out var tt, out _, out _);
                tt.X = 0;
            }
        }
    }

    private void ReleasePointerTracking()
    {
        _isPointerTracking = false;
        _isDraggingHorizontally = false;
        _swipeTriggeredDuringDrag = false;
        _trackedPointer?.Capture(null);
        _trackedPointer = null;
    }

    private void OnPillPointerWheelChanged(object? sender, PointerWheelEventArgs e)
    {
        if (_currentMode != IslandDisplayMode.ControlCenter)
        {
            return;
        }

        if ((DateTime.UtcNow - _lastWheelPageSwitchUtc) < TimeSpan.FromMilliseconds(220))
        {
            return;
        }

        double delta = Math.Abs(e.Delta.X) > Math.Abs(e.Delta.Y) ? -e.Delta.X : e.Delta.Y;
        if (Math.Abs(delta) < 0.2)
        {
            return;
        }

        _lastWheelPageSwitchUtc = DateTime.UtcNow;

        bool goNext = delta < 0;
        if (goNext && _controlCenterPage == 0)
        {
            SetControlCenterPage(1, animate: true);
            e.Handled = true;
        }
        else if (!goNext && _controlCenterPage == 1)
        {
            SetControlCenterPage(0, animate: true);
            e.Handled = true;
        }
    }

    private void OnLeftSatelliteClick(object? sender, RoutedEventArgs e)
    {
        if (_currentMode == IslandDisplayMode.ControlCenter)
        {
            _isControlCenterOpen = false;
            _pendingSlideFromLeft = true;
            EvaluateDisplayMode();
        }
    }

    private void OnRightSatelliteClick(object? sender, RoutedEventArgs e)
    {
        if (_currentMode == IslandDisplayMode.Media)
        {
            _isControlCenterOpen = true;
            _isCalendarPageOpen = false;
            _isWeatherPageOpen = false;
            _isMediaExpanded = false;
            _pendingSlideFromLeft = false;
            EvaluateDisplayMode();
        }
    }

    private void OnSettingsChanged(IslandSettings s)
    {
        Dispatcher.UIThread.Post(() =>
        {
            if (_isClosing)
            {
                return;
            }

            if (_lastAlwaysVisible && !s.AlwaysVisible)
            {
                _isAppearancePreviewPinned = false;
            }
            _lastAlwaysVisible = s.AlwaysVisible;

            _webcamTrigger.SetHandleSize(s.TriggerHandleWidthPx, s.TriggerHandleHeightPx);
            _alertDismissTimer.Interval = TimeSpan.FromSeconds(s.AlertDurationSeconds);
            _systemEventDismissTimer.Interval = TimeSpan.FromSeconds(s.StatusAlertDurationSeconds);
            if (s.UseWallpaperAccentColor && _wallpaperAccentColor is null)
            {
                _ = RefreshWallpaperAccentAsync();
            }
            ApplyAppearanceSettings(animatePosition: true);
            ApplyControlShortcutLabelVisibility();
            UpdateTriggerHandleVisual();
            if (_currentMode == IslandDisplayMode.ControlCenter)
            {
                SyncControlCenterViewUi();
            }
            else if (_currentMode == IslandDisplayMode.Calendar)
            {
                SyncCalendarViewUi();
            }
            UpdateClockDisplay();
            EvaluateDisplayMode();
        });
    }

    private void OnWeatherEditLocationClick(object? sender, RoutedEventArgs e)
    {
        _isWeatherEditingLocation = true;
        HidePillWeatherSuggestions(resizePill: false);
        SyncWeatherViewUi();
        ResizeWeatherPillHeight(animate: true);
    }

    private void OnWeatherCloseClick(object? sender, RoutedEventArgs e)
    {
        _weatherSearchTimer.Stop();
        _weatherSearchCts?.Cancel();
        HidePillWeatherSuggestions(resizePill: false);

        if (_isWeatherEditingLocation && _weatherService.CurrentWeather.HasData)
        {
            _isWeatherEditingLocation = false;
            _isWeatherBoxHovered = false;
            _isWeatherBoxFocused = false;
            SyncWindowActivationStyle();
            SyncWeatherViewUi();
            ResizeWeatherPillHeight(animate: true);
            return;
        }

        _isWeatherPageOpen = false;
        _isWeatherEditingLocation = false;
        _isWeatherBoxHovered = false;
        _isWeatherBoxFocused = false;
        SyncWindowActivationStyle();
        if (_weatherOpenedFromControlCenter)
        {
            _weatherOpenedFromControlCenter = false;
            _isControlCenterOpen = true;
        }
        _pendingSlideFromLeft = true;
        EvaluateDisplayMode();
    }

    private static bool IsDescendantOf(Visual node, Visual target)
    {
        Visual? cur = node;
        while (cur is not null)
        {
            if (ReferenceEquals(cur, target))
            {
                return true;
            }
            cur = cur.GetVisualParent();
        }
        return false;
    }

    private double ComputeCalendarPillHeight()
    {
        int rows = GetCalendarMonthRowCount(_displayedCalendarMonth);
        return rows >= 6 ? CalendarPillBaseHeight + 34.0 : CalendarPillBaseHeight;
    }

    private static int GetCalendarMonthRowCount(DateTime monthStart)
    {
        int firstDow = (int)monthStart.DayOfWeek;
        int days = DateTime.DaysInMonth(monthStart.Year, monthStart.Month);
        return (int)Math.Ceiling((firstDow + days) / 7.0);
    }

    private void SyncCalendarViewUi()
    {
        UpdateClockDisplay();

        var ptCulture = CultureInfo.GetCultureInfo("pt-BR");
        string monthRaw = _displayedCalendarMonth.ToString("MMMM yyyy", ptCulture);
        CalendarMonthTitleText.Text = monthRaw.Length > 0
            ? char.ToUpper(monthRaw[0], ptCulture) + monthRaw[1..]
            : monthRaw;

        Color accent = ResolveEffectiveAccentColor();
        CalendarLiveTimeText.Foreground = new SolidColorBrush(accent);

        int rows = GetCalendarMonthRowCount(_displayedCalendarMonth);
        for (int r = 0; r < CalendarDaysGrid.RowDefinitions.Count; r++)
        {
            CalendarDaysGrid.RowDefinitions[r].Height = r < rows
                ? new GridLength(1, GridUnitType.Star)
                : new GridLength(0);
        }

        CalendarDaysGrid.Children.Clear();

        int firstDow = (int)_displayedCalendarMonth.DayOfWeek;
        int daysInMonth = DateTime.DaysInMonth(_displayedCalendarMonth.Year, _displayedCalendarMonth.Month);
        DateTime today = DateTime.Today;
        bool isCurrentMonth = _displayedCalendarMonth.Year == today.Year && _displayedCalendarMonth.Month == today.Month;

        var todayBg = new SolidColorBrush(accent);
        var todayFg = new SolidColorBrush(Color.FromArgb(0xFF, 0xFF, 0xFF, 0xFF));
        var weekdayFg = new SolidColorBrush(Color.FromArgb(0xFF, 0xF4, 0xF4, 0xF5));
        var weekendFg = new SolidColorBrush(Color.FromArgb(0xFF, 0xA1, 0xA1, 0xAA));

        for (int day = 1; day <= daysInMonth; day++)
        {
            int cellIdx = firstDow + (day - 1);
            int row = cellIdx / 7;
            int col = cellIdx % 7;
            bool isToday = isCurrentMonth && day == today.Day;
            bool isWeekend = col is 0 or 6;

            var cell = new Border
            {
                CornerRadius = new CornerRadius(12),
                Height = 24,
                MinWidth = 28,
                HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Center,
                VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center,
                Padding = new Thickness(6, 0, 6, 0),
                Background = isToday
                    ? todayBg
                    : new SolidColorBrush(Color.FromArgb(0x00, 0x00, 0x00, 0x00))
            };

            var tb = new TextBlock
            {
                Text = day.ToString(CultureInfo.InvariantCulture),
                FontSize = 12,
                FontFamily = WeatherLocationUiHelper.UiFontFamily,
                FontWeight = isToday ? FontWeight.SemiBold : FontWeight.Medium,
                Foreground = isToday ? todayFg : (isWeekend ? weekendFg : weekdayFg),
                HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Center,
                VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center
            };

            cell.Child = tb;
            Grid.SetRow(cell, row);
            Grid.SetColumn(cell, col);
            CalendarDaysGrid.Children.Add(cell);
        }
    }

    private void OnCalendarPrevMonthClick(object? sender, RoutedEventArgs e)
    {
        _displayedCalendarMonth = _displayedCalendarMonth.AddMonths(-1);
        SyncCalendarViewUi();
        ResizeCalendarPillHeight();
    }

    private void OnCalendarNextMonthClick(object? sender, RoutedEventArgs e)
    {
        _displayedCalendarMonth = _displayedCalendarMonth.AddMonths(1);
        SyncCalendarViewUi();
        ResizeCalendarPillHeight();
    }

    private void OnCalendarResetMonthClick(object? sender, RoutedEventArgs e)
    {
        DateTime todayMonth = new(DateTime.Today.Year, DateTime.Today.Month, 1);
        if (_displayedCalendarMonth != todayMonth)
        {
            _displayedCalendarMonth = todayMonth;
            SyncCalendarViewUi();
            ResizeCalendarPillHeight();
        }
    }

    private void ResizeCalendarPillHeight()
    {
        if (_currentMode != IslandDisplayMode.Calendar)
        {
            return;
        }

        ComputeModePillDimensions(IslandDisplayMode.Calendar, out double nextW, out double nextH, out _);
        if (Math.Abs(nextH - _targetPillHeight) > 0.5)
        {
            _targetPillWidth = nextW;
            _targetPillHeight = nextH;
            AnimatePillDimensions(nextW, nextH);
        }
    }

    private void OnCalendarCloseClick(object? sender, RoutedEventArgs e)
    {
        _isCalendarPageOpen = false;
        if (_calendarOpenedFromControlCenter)
        {
            _calendarOpenedFromControlCenter = false;
            _isControlCenterOpen = true;
            _pendingSlideFromLeft = false;
        }
        else
        {
            _pendingSlideFromLeft = false;
        }
        EvaluateDisplayMode();
    }

    private void OnControlHeaderClockClick(object? sender, RoutedEventArgs e)
    {
        _isControlCenterOpen = false;
        _isCalendarPageOpen = true;
        _isWeatherPageOpen = false;
        _calendarOpenedFromControlCenter = true;
        _displayedCalendarMonth = new DateTime(DateTime.Today.Year, DateTime.Today.Month, 1);
        _pendingSlideFromLeft = true;
        EvaluateDisplayMode();
    }

    private void OnControlHeaderWeatherClick(object? sender, RoutedEventArgs e)
    {
        _isControlCenterOpen = false;
        _isWeatherPageOpen = true;
        _isCalendarPageOpen = false;
        _weatherOpenedFromControlCenter = true;
        _isWeatherEditingLocation = !_weatherService.CurrentWeather.HasData;
        _pendingSlideFromLeft = false;
        EvaluateDisplayMode();
    }

    private void SyncControlCenterViewUi()
    {
        ApplyControlShortcutLabelVisibility();
        ApplyControlCenterIconColors(ResolveEffectiveAccentColor());
        SetControlCenterPage(_controlCenterPage, animate: false);
        UpdateVoiceRecorderUi();
        UpdateDndButtonUi();

        _isSyncingControlSliders = true;
        try
        {
            if (_controlCenterService.TryGetVolume(out int volPct, out bool isMuted))
            {
                ControlVolumeSlider.Value = volPct;
                ControlVolumePctText.Text = $"{volPct}%";
                ControlVolumeGlyph.Text = (isMuted || volPct == 0) ? "\uE74F" : "\uE767";
            }
        }
        finally
        {
            _isSyncingControlSliders = false;
        }

        _ = RefreshBrightnessSliderAsync();
    }

    private async Task RefreshBrightnessSliderAsync()
    {
        var (supported, pct) = await _controlCenterService.GetBrightnessAsync(_hwnd);
        if (_isClosing)
        {
            return;
        }

        _isSyncingControlSliders = true;
        try
        {
            ControlBrightnessSlider.IsEnabled = supported;
            ControlBrightnessCard.Opacity = supported ? 1.0 : 0.48;
            ControlBrightnessSlider.Value = pct;
            ControlBrightnessPctText.Text = supported ? $"{pct}%" : "--";
        }
        finally
        {
            _isSyncingControlSliders = false;
        }
    }

    private void ApplyControlShortcutLabelVisibility()
    {
        bool visible = !_settingsService.Current.HideControlShortcutLabels;
        foreach (TextBlock lbl in new[]
        {
            CtrlLabel1, CtrlLabel2, CtrlLabel3, CtrlLabel4, CtrlLabel5, CtrlLabel6,
            CtrlLabel7, CtrlLabel8, CtrlLabel9, CtrlLabel10, CtrlLabel11, CtrlLabel12
        })
        {
            lbl.IsVisible = visible;
        }
    }

    private void SetControlCenterPage(int page, bool animate = false)
    {
        int prevPage = _controlCenterPage;
        _controlCenterPage = page == 1 ? 1 : 0;

        var activeDot = new SolidColorBrush(Color.FromArgb(0xFF, 0xFF, 0xFF, 0xFF));
        var inactiveDot = new SolidColorBrush(Color.FromArgb(0x45, 0xFF, 0xFF, 0xFF));
        ControlPageDot1.Fill = _controlCenterPage == 0 ? activeDot : inactiveDot;
        ControlPageDot2.Fill = _controlCenterPage == 1 ? activeDot : inactiveDot;

        AnimHelper.CancelAndReset(ref _controlPageAnimCts);

        if (!animate || prevPage == _controlCenterPage)
        {
            foreach (var pg in new Control[] { ControlShortcutsPage1, ControlShortcutsPage2 })
            {
                AnimHelper.EnsureTransforms(pg, out var tt, out _, out _);
                tt.X = 0;
                pg.Opacity = 1;
            }
            ControlShortcutsPage1.IsVisible = _controlCenterPage == 0;
            ControlShortcutsPage2.IsVisible = _controlCenterPage == 1;
            return;
        }

        _controlPageAnimCts = new CancellationTokenSource();
        var ct = _controlPageAnimCts.Token;

        bool forward = _controlCenterPage > prevPage;
        Control outgoing = prevPage == 0 ? ControlShortcutsPage1 : ControlShortcutsPage2;
        Control incoming = _controlCenterPage == 0 ? ControlShortcutsPage1 : ControlShortcutsPage2;

        _ = RunControlPageSwapAsync(outgoing, incoming, forward, ct);
    }

    private static async Task RunControlPageSwapAsync(
        Control outgoing,
        Control incoming,
        bool forward,
        CancellationToken ct)
    {
        AnimHelper.EnsureTransforms(outgoing, out var outTt, out _, out _);
        AnimHelper.EnsureTransforms(incoming, out var inTt, out _, out _);

        double outOffset = forward ? -34 : 34;
        double inOffset = forward ? 40 : -40;

        await Task.WhenAll(
            AnimHelper.RunPropertyAsync(outTt, TranslateTransform.XProperty, 0d, outOffset, 130, AnimHelper.EaseOutCubic, ct),
            AnimHelper.RunPropertyAsync(outgoing, OpacityProperty, 1d, 0d, 110, AnimHelper.EaseOutCubic, ct));

        if (ct.IsCancellationRequested)
        {
            return;
        }

        outgoing.IsVisible = false;
        outTt.X = 0;
        outgoing.Opacity = 1;

        incoming.Opacity = 0;
        inTt.X = inOffset;
        incoming.IsVisible = true;

        await Task.WhenAll(
            AnimHelper.RunPropertyAsync(inTt, TranslateTransform.XProperty, inOffset, 0d, 200, AnimHelper.CreateSpring(240, 22), ct),
            AnimHelper.RunPropertyAsync(incoming, OpacityProperty, 0d, 1d, 180, AnimHelper.EaseOutExpo, ct));
    }

    private void UpdateVoiceRecorderUi()
    {
        bool rec = _voiceRecorderService.IsRecording;
        ControlRecorderStatusBadge.IsVisible = rec;

        if (rec)
        {
            TimeSpan elapsed = _voiceRecorderService.Elapsed;
            string formatted = $"{(int)elapsed.TotalMinutes}:{elapsed.Seconds:D2}";
            ControlRecorderBadgeText.Text = formatted;
            CtrlLabel5.Text = formatted;
            CtrlVoiceButton.Background = new SolidColorBrush(Color.FromArgb(0x36, 0xEF, 0x44, 0x44));
            CtrlVoiceButton.BorderBrush = new SolidColorBrush(Color.FromArgb(0x77, 0xEF, 0x44, 0x44));
        }
        else
        {
            CtrlLabel5.Text = "Gravar voz";
            CtrlVoiceButton.Background = new SolidColorBrush(Color.FromArgb(0x14, 0xFF, 0xFF, 0xFF));
            CtrlVoiceButton.BorderBrush = new SolidColorBrush(Color.FromArgb(0x1E, 0xFF, 0xFF, 0xFF));
        }
    }

    private void OnVoiceRecorderStateChanged()
    {
        if (!_isClosing)
        {
            UpdateVoiceRecorderUi();
        }
    }

    private void UpdateDndButtonUi()
    {
        bool dndActive = !_settingsService.Current.ShowNotifications;
        CtrlLabel7.Text = dndActive ? "Silenciado" : "Não perturbe";
        CtrlDndButton.Background = dndActive
            ? new SolidColorBrush(Color.FromArgb(0x32, 0xA7, 0x8B, 0xFA))
            : new SolidColorBrush(Color.FromArgb(0x14, 0xFF, 0xFF, 0xFF));
        CtrlDndButton.BorderBrush = dndActive
            ? new SolidColorBrush(Color.FromArgb(0x77, 0xA7, 0x8B, 0xFA))
            : new SolidColorBrush(Color.FromArgb(0x1E, 0xFF, 0xFF, 0xFF));
    }

    private void OnControlVolumeSliderChanged(object? sender, RangeBaseValueChangedEventArgs e)
    {
        if (_isSyncingControlSliders || ControlVolumePctText is null)
        {
            return;
        }

        int pct = Math.Clamp((int)Math.Round(e.NewValue), 0, 100);
        ControlVolumePctText.Text = $"{pct}%";
        ControlVolumeGlyph.Text = pct == 0 ? "\uE74F" : "\uE767";
        _controlCenterService.TrySetVolume(pct, setMuted: pct > 0 ? false : null);
    }

    private void OnControlBrightnessSliderChanged(object? sender, RangeBaseValueChangedEventArgs e)
    {
        if (_isSyncingControlSliders || ControlBrightnessPctText is null)
        {
            return;
        }

        int pct = Math.Clamp((int)Math.Round(e.NewValue), 0, 100);
        ControlBrightnessPctText.Text = $"{pct}%";
        _controlCenterService.SetBrightnessDebounced(_hwnd, pct);
    }

    private void OnControlMuteClick(object? sender, RoutedEventArgs e)
    {
        if (_controlCenterService.TryToggleMute(out bool muted))
        {
            int vol = (int)Math.Round(ControlVolumeSlider.Value);
            ControlVolumeGlyph.Text = (muted || vol == 0) ? "\uE74F" : "\uE767";
        }
    }

    private void OnControlPagePrevClick(object? sender, RoutedEventArgs e) => SetControlCenterPage(0, animate: true);
    private void OnControlPageNextClick(object? sender, RoutedEventArgs e) => SetControlCenterPage(1, animate: true);

    private void OnControlCenterCloseClick(object? sender, RoutedEventArgs e)
    {
        _isControlCenterOpen = false;
        EvaluateDisplayMode();
    }

    private async void OnCtrlClipboardClick(object? sender, RoutedEventArgs e)
    {
        _isControlCenterOpen = false;
        _isManualToggleVisible = false;
        EvaluateDisplayMode();
        await Task.Delay(160);
        ControlCenterService.TriggerClipboardHistory();
    }

    private void OnCtrlClockAppClick(object? sender, RoutedEventArgs e)
    {
        _isControlCenterOpen = false;
        EvaluateDisplayMode();
        try { Process.Start(new ProcessStartInfo("ms-clock:") { UseShellExecute = true }); } catch { }
    }

    private void OnCtrlCalculatorClick(object? sender, RoutedEventArgs e)
    {
        _isControlCenterOpen = false;
        EvaluateDisplayMode();
        try { Process.Start(new ProcessStartInfo("calc.exe") { UseShellExecute = true }); } catch { }
    }

    private async void OnCtrlPrintClick(object? sender, RoutedEventArgs e)
    {
        _isPrintCaptureHiding = true;
        _isControlCenterOpen = false;
        _isManualToggleVisible = false;
        _isCursorEngaged = false;
        EvaluateDisplayMode();
        await Task.Delay(380);
        try
        {
            await Windows.System.Launcher.LaunchUriAsync(new Uri("ms-screenclip:"));
        }
        catch
        {
        }
        await Task.Delay(2500);
        if (!_isClosing)
        {
            _isPrintCaptureHiding = false;
            EvaluateDisplayMode();
        }
    }

    private void OnCtrlVoiceClick(object? sender, RoutedEventArgs e)
    {
        if (_voiceRecorderService.IsRecording)
        {
            string? saved = _voiceRecorderService.StopAndSave(_settingsService.Current.VoiceRecordingFolder);
            UpdateVoiceRecorderUi();
            if (!string.IsNullOrWhiteSpace(saved))
            {
                OnSystemEventTriggered(new SystemEventAlert(
                    SystemEventKind.AudioDeviceChanged,
                    "Gravação salva",
                    Path.GetFileName(saved),
                    "\uE720",
                    "#34D399"));
            }
        }
        else
        {
            if (!_voiceRecorderService.StartRecording(out string? err) && !string.IsNullOrWhiteSpace(err))
            {
                OnSystemEventTriggered(new SystemEventAlert(
                    SystemEventKind.AudioDeviceChanged,
                    "Gravador de voz",
                    err,
                    "\uE720",
                    "#F87171"));
            }
            UpdateVoiceRecorderUi();
        }
    }

    private void OnCtrlLockClick(object? sender, RoutedEventArgs e)
    {
        _isControlCenterOpen = false;
        EvaluateDisplayMode();
        ControlCenterService.LockScreen();
    }

    private void OnCtrlDndClick(object? sender, RoutedEventArgs e)
    {
        _settingsService.Update(s => s.ShowNotifications = !s.ShowNotifications);
        UpdateDndButtonUi();
    }

    private async void OnCtrlWifiClick(object? sender, RoutedEventArgs e)
    {
        try { await Windows.System.Launcher.LaunchUriAsync(new Uri("ms-settings:network-wifi")); } catch { }
    }

    private async void OnCtrlBluetoothClick(object? sender, RoutedEventArgs e)
    {
        try { await Windows.System.Launcher.LaunchUriAsync(new Uri("ms-settings:bluetooth")); } catch { }
    }

    private async void OnCtrlAudioOutputClick(object? sender, RoutedEventArgs e)
    {
        try { await Windows.System.Launcher.LaunchUriAsync(new Uri("ms-settings:sound")); } catch { }
    }

    private void OnCtrlRecordingsFolderClick(object? sender, RoutedEventArgs e)
    {
        try
        {
            string folder = VoiceRecorderService.ResolveFolder(_settingsService.Current.VoiceRecordingFolder);
            Directory.CreateDirectory(folder);
            Process.Start(new ProcessStartInfo("explorer.exe", folder) { UseShellExecute = true });
        }
        catch
        {
        }
    }

    private void OnCtrlSettingsClick(object? sender, RoutedEventArgs e)
    {
        _isControlCenterOpen = false;
        EvaluateDisplayMode();
        OpenSettingsWindow();
    }

    private void SyncWeatherViewUi()
    {
        bool hasData = _weatherService.CurrentWeather.HasData;
        bool showSearch = !hasData || _isWeatherEditingLocation;

        WeatherDetailsPanel.IsVisible = !showSearch;
        WeatherSearchPanel.IsVisible = showSearch;

        if (showSearch)
        {
            WeatherSearchTitleText.Text = hasData ? "Alterar localização" : "Adicionar localização";
            _isSyncingWeatherBox = true;
            try
            {
                string currentLoc = _settingsService.Current.WeatherLocation ?? string.Empty;
                if (!string.Equals(PillWeatherLocationBox.Text, currentLoc, StringComparison.Ordinal))
                {
                    PillWeatherLocationBox.Text = currentLoc;
                }
            }
            finally
            {
                _isSyncingWeatherBox = false;
            }
        }
    }

    private double ComputeWeatherPillHeight()
    {
        bool showSearch = !_weatherService.CurrentWeather.HasData || _isWeatherEditingLocation;
        if (!showSearch)
        {
            return WeatherDetailsHeight;
        }

        double extra = _weatherSuggestionCount > 0
            ? 14.0 + (_weatherSuggestionCount * WeatherSuggestionRowHeight)
            : 0.0;
        return WeatherSearchBaseHeight + extra;
    }

    private void ResizeWeatherPillHeight(bool animate)
    {
        if (_currentMode != IslandDisplayMode.Weather)
        {
            return;
        }

        ComputeModePillDimensions(IslandDisplayMode.Weather, out double nextW, out double nextH, out _);
        _targetPillWidth = nextW;
        _targetPillHeight = nextH;
        if (animate)
        {
            AnimatePillDimensions(nextW, nextH);
        }
        else
        {
            IslandPill.Width = nextW;
            IslandPill.Height = nextH;
        }
    }

    private bool ShouldAllowKeyboardActivation() =>
        _currentMode == IslandDisplayMode.Weather &&
        (_isWeatherEditingLocation || !_weatherService.CurrentWeather.HasData) &&
        (_isWeatherBoxHovered || _isWeatherBoxFocused);

    private void SyncWindowActivationStyle()
    {
        if (_hwnd == 0 || _isClosing)
        {
            return;
        }

        long exStyle = NativeMethods.GetWindowLongPtr(_hwnd, NativeMethods.GWL_EXSTYLE).ToInt64();
        long desired = ShouldAllowKeyboardActivation()
            ? (exStyle & ~NativeMethods.WS_EX_NOACTIVATE)
            : (exStyle | NativeMethods.WS_EX_NOACTIVATE);

        if (desired != exStyle)
        {
            NativeMethods.SetWindowLongPtr(_hwnd, NativeMethods.GWL_EXSTYLE, new nint(desired));
        }
    }

    private void OnPillWeatherBoxPointerEntered(object? sender, PointerEventArgs e)
    {
        _isWeatherBoxHovered = true;
        SyncWindowActivationStyle();
    }

    private void OnPillWeatherBoxPointerExited(object? sender, PointerEventArgs e)
    {
        _isWeatherBoxHovered = false;
        SyncWindowActivationStyle();
    }

    private void OnPillWeatherBoxGotFocus(object? sender, GotFocusEventArgs e)
    {
        _isWeatherBoxFocused = true;
        SyncWindowActivationStyle();
        if (_hwnd != 0)
        {
            NativeMethods.SetForegroundWindow(_hwnd);
        }
    }

    private void OnPillWeatherBoxLostFocus(object? sender, RoutedEventArgs e)
    {
        _isWeatherBoxFocused = false;
        SyncWindowActivationStyle();
        EvaluateDisplayMode();
    }

    private void OnPillWeatherBoxTextChanged(object? sender, TextChangedEventArgs e)
    {
        if (_isSyncingWeatherBox || _isClosing)
        {
            return;
        }

        string query = PillWeatherLocationBox.Text?.Trim() ?? string.Empty;
        _weatherSearchTimer.Stop();
        _weatherSearchCts?.Cancel();

        if (query.Length < 2)
        {
            HidePillWeatherSuggestions(resizePill: true);
            return;
        }

        _weatherSearchTimer.Start();
    }

    private async Task SearchPillWeatherLocationsAsync()
    {
        string query = PillWeatherLocationBox.Text?.Trim() ?? string.Empty;
        if (_isClosing || _currentMode != IslandDisplayMode.Weather || query.Length < 2)
        {
            HidePillWeatherSuggestions(resizePill: true);
            return;
        }

        _weatherSearchCts?.Cancel();
        _weatherSearchCts = new CancellationTokenSource();
        var token = _weatherSearchCts.Token;

        var results = await _weatherService.SearchLocationsAsync(query, token);
        if (_isClosing || token.IsCancellationRequested ||
            _currentMode != IslandDisplayMode.Weather ||
            !string.Equals(PillWeatherLocationBox.Text?.Trim(), query, StringComparison.Ordinal))
        {
            return;
        }

        RenderPillWeatherSuggestions(results);
    }

    private void RenderPillWeatherSuggestions(IReadOnlyList<LocationSuggestion> suggestions)
    {
        PillWeatherSuggestionsList.Children.Clear();
        _weatherSuggestionCount = suggestions.Count;
        if (suggestions.Count == 0)
        {
            PillWeatherSuggestionsCard.IsVisible = false;
            ResizeWeatherPillHeight(animate: true);
            return;
        }

        var font = WeatherLocationUiHelper.UiFontFamily;
        foreach (var suggestion in suggestions)
        {
            var btn = WeatherLocationUiHelper.CreateSuggestionButton(
                suggestion,
                font,
                s => _ = SelectPillWeatherSuggestionAsync(s));
            PillWeatherSuggestionsList.Children.Add(btn);
        }

        PillWeatherSuggestionsCard.IsVisible = true;
        ResizeWeatherPillHeight(animate: true);
    }

    private async Task SelectPillWeatherSuggestionAsync(LocationSuggestion suggestion)
    {
        _weatherSearchTimer.Stop();
        _weatherSearchCts?.Cancel();
        HidePillWeatherSuggestions(resizePill: false);

        _isWeatherEditingLocation = false;
        _isWeatherBoxHovered = false;
        _isWeatherBoxFocused = false;
        SyncWindowActivationStyle();

        await _weatherService.SelectLocationAsync(suggestion);
    }

    private void HidePillWeatherSuggestions(bool resizePill)
    {
        PillWeatherSuggestionsList.Children.Clear();
        PillWeatherSuggestionsCard.IsVisible = false;
        _weatherSuggestionCount = 0;
        if (resizePill)
        {
            ResizeWeatherPillHeight(animate: true);
        }
    }

    private void OnPillWeatherBoxKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            e.Handled = true;
            SavePillWeatherLocation();
        }
        else if (e.Key == Key.Escape)
        {
            e.Handled = true;
            OnWeatherCloseClick(sender, e);
        }
    }

    private void OnPillWeatherSaveClick(object? sender, RoutedEventArgs e)
    {
        SavePillWeatherLocation();
    }

    private void SavePillWeatherLocation()
    {
        string loc = PillWeatherLocationBox.Text?.Trim() ?? string.Empty;
        _weatherSearchTimer.Stop();
        _weatherSearchCts?.Cancel();
        HidePillWeatherSuggestions(resizePill: false);

        _settingsService.Update(s => s.WeatherLocation = loc);
        _isWeatherEditingLocation = false;
        _isWeatherBoxFocused = false;
        SyncWindowActivationStyle();

        _ = _weatherService.RefreshForNewLocationAsync();
        if (_currentMode == IslandDisplayMode.Weather)
        {
            SyncWeatherViewUi();
            ResizeWeatherPillHeight(animate: true);
        }
    }

    private async Task UpdateMediaUiAsync(MediaInfo media)
    {
        string title = string.IsNullOrEmpty(media.Title) ? "Sem mídia" : media.Title;
        bool titleChanged = !string.Equals(MediaTitleText.Text, title, StringComparison.Ordinal);

        MediaTitleText.Text = title;
        MediaTitleCloneText.Text = title;
        CompactMediaTitleText.Text = title;
        CompactMediaTitleCloneText.Text = title;
        MediaArtistText.Text = string.IsNullOrEmpty(media.Artist) ? media.SourceAppName : media.Artist;
        MediaSourceText.Text = media.SourceAppName;

        string playGlyph = media.IsPlaying ? "\uE769" : "\uE768";
        PlayPauseGlyph.Text = playGlyph;
        CompactPlayPauseGlyph.Text = playGlyph;
        EqualizerBars.IsVisible = media.IsPlaying;
        PausedIndicatorIcon.IsVisible = !media.IsPlaying;

        UpdateMediaCapabilitiesUi(media);
        RefreshLyricsForTrack(media);
        UpdateMediaTimelineUiAndAnimation();

        if (titleChanged)
        {
            if (_isMediaExpanded)
            {
                UpdateTitleMarquee(forceRestart: true);
            }
            else
            {
                UpdateCompactTitleMarquee(forceRestart: true);
            }
        }

        _ = UpdateMediaAppIconAsync(media.SourceAppIconBytes);

        if (media.ThumbnailBytes is { Length: > 0 } bytes)
        {
            if (_lastArtworkBytes is not null &&
                bytes.AsSpan().SequenceEqual(_lastArtworkBytes) &&
                AlbumArtImage.Source is not null)
            {
                ApplyMediaAdaptiveAppearance();
                return;
            }

            int seq = ++_mediaArtSeq;
            var bitmap = await DecodeBitmapAsync(bytes);
            if (seq != _mediaArtSeq)
            {
                return;
            }

            var palette = await MediaColorExtractor.ExtractPaletteAsync(bytes);
            if (seq != _mediaArtSeq)
            {
                return;
            }

            if (bitmap is not null)
            {
                _lastArtworkBytes = bytes;
                _mediaPalette = palette;
                AlbumArtImage.Source = bitmap;
                AlbumArtImage.IsVisible = true;
                MediaFallbackIcon.IsVisible = false;
                CompactAlbumArtImage.Source = bitmap;
                CompactAlbumArtImage.IsVisible = true;
                CompactMediaFallbackIcon.IsVisible = false;
                ApplyMediaAdaptiveAppearance();
                return;
            }
        }

        ++_mediaArtSeq;
        _lastArtworkBytes = null;
        _mediaPalette = null;
        ApplyMediaAdaptiveAppearance();
        AlbumArtImage.Source = null;
        AlbumArtImage.IsVisible = false;
        MediaFallbackIcon.IsVisible = true;
        CompactAlbumArtImage.Source = null;
        CompactAlbumArtImage.IsVisible = false;
        CompactMediaFallbackIcon.IsVisible = true;
    }

    private async Task UpdateMediaAppIconAsync(byte[]? iconBytes)
    {
        if (iconBytes is { Length: > 0 })
        {
            if (_lastMediaAppIconBytes is not null &&
                iconBytes.AsSpan().SequenceEqual(_lastMediaAppIconBytes) &&
                LeftSatelliteAppIcon.Source is not null)
            {
                LeftSatelliteAppIcon.IsVisible = true;
                LeftSatelliteDiscIcon.IsVisible = false;
                UpdateDiscSpinState();
                return;
            }

            int seq = ++_mediaAppIconSeq;
            var bitmap = await DecodeBitmapAsync(iconBytes);
            if (seq != _mediaAppIconSeq)
            {
                return;
            }

            if (bitmap is not null)
            {
                _lastMediaAppIconBytes = iconBytes;
                LeftSatelliteAppIcon.Source = bitmap;
                LeftSatelliteAppIcon.IsVisible = true;
                LeftSatelliteDiscIcon.IsVisible = false;
                UpdateDiscSpinState();
                return;
            }
        }

        ++_mediaAppIconSeq;
        _lastMediaAppIconBytes = null;
        LeftSatelliteAppIcon.Source = null;
        LeftSatelliteAppIcon.IsVisible = false;
        LeftSatelliteDiscIcon.IsVisible = true;
        UpdateDiscSpinState();
    }

    private void SyncMediaExpandedVisibility()
    {
        CompactMediaPanel.IsVisible = !_isMediaExpanded;
        ExpandedMediaPanel.IsVisible = _isMediaExpanded;
        SyncLyricsPaneVisibility();
    }

    private void SyncLyricsPaneVisibility()
    {
        bool showLyrics = _isMediaExpanded && _isLyricsPaneOpen && _currentLyrics.HasLyrics;
        MediaLyricsDivider.IsVisible = showLyrics;
        MediaLyricsPanel.IsVisible = showLyrics;
        ApplyMediaTransportButtonColors(_mediaPalette?.AccentColor ?? ResolveEffectiveAccentColor());
    }

    private void UpdateMediaCapabilitiesUi(MediaInfo media)
    {
        PrevButton.IsEnabled = media.CanPrevious;
        PrevButton.Opacity = media.CanPrevious ? 1.0 : 0.42;
        CompactPrevButton.IsEnabled = media.CanPrevious;
        CompactPrevButton.Opacity = media.CanPrevious ? 1.0 : 0.42;

        NextButton.IsEnabled = media.CanNext;
        NextButton.Opacity = media.CanNext ? 1.0 : 0.42;
        CompactNextButton.IsEnabled = media.CanNext;
        CompactNextButton.Opacity = media.CanNext ? 1.0 : 0.42;

        bool canTogglePlay = media.CanPlayPauseToggle || media.CanPlay || media.CanPause;
        PlayPauseButton.IsEnabled = canTogglePlay;
        CompactPlayPauseButton.IsEnabled = canTogglePlay;

        ShuffleButton.IsVisible = media.CanShuffle;
        RepeatButton.IsVisible = media.CanRepeat;
        RepeatGlyph.Text = media.AutoRepeatMode == MediaPlaybackAutoRepeatMode.Track ? "\uE8ED" : "\uE8EE";

        bool isLiked = _mediaService.IsCurrentTrackLiked();
        LikeButton.IsVisible = media.HasSession && !string.IsNullOrWhiteSpace(media.Title);
        LikeGlyph.Text = isLiked ? "\uEB52" : "\uEB51";

        LyricsButton.IsVisible = _currentLyrics.HasLyrics;
        ApplyMediaTransportButtonColors(_mediaPalette?.AccentColor ?? ResolveEffectiveAccentColor());
    }

    private void ApplyMediaTransportButtonColors(Color accentColor)
    {
        bool isLiked = _mediaService.IsCurrentTrackLiked();
        bool isSpotify = _currentMedia.SourceAppName.Equals("Spotify", StringComparison.OrdinalIgnoreCase);
        Color likeActiveColor = isSpotify
            ? Color.FromArgb(0xFF, 0x1D, 0xB9, 0x54)
            : Color.FromArgb(0xFF, 0xF4, 0x3F, 0x5E);

        LikeGlyph.Foreground = new SolidColorBrush(isLiked ? likeActiveColor : Color.FromArgb(0xFF, 0xD4, 0xD4, 0xD8));
        LikeButton.Background = new SolidColorBrush(isLiked
            ? Color.FromArgb(0x24, likeActiveColor.R, likeActiveColor.G, likeActiveColor.B)
            : Color.FromArgb(0x00, 0x00, 0x00, 0x00));

        var accentBrush = new SolidColorBrush(accentColor);
        var mutedBrush = new SolidColorBrush(Color.FromArgb(0xFF, 0xD4, 0xD4, 0xD8));
        var activeBgBrush = new SolidColorBrush(Color.FromArgb(0x28, accentColor.R, accentColor.G, accentColor.B));
        var clearBgBrush = new SolidColorBrush(Color.FromArgb(0x00, 0x00, 0x00, 0x00));

        ShuffleGlyph.Foreground = _currentMedia.IsShuffleActive ? accentBrush : mutedBrush;
        ShuffleButton.Background = _currentMedia.IsShuffleActive ? activeBgBrush : clearBgBrush;

        bool repeatOn = _currentMedia.AutoRepeatMode != MediaPlaybackAutoRepeatMode.None;
        RepeatGlyph.Foreground = repeatOn ? accentBrush : mutedBrush;
        RepeatButton.Background = repeatOn ? activeBgBrush : clearBgBrush;

        bool lyricsOn = _isLyricsPaneOpen && _currentLyrics.HasLyrics;
        LyricsGlyph.Foreground = lyricsOn ? accentBrush : mutedBrush;
        LyricsButton.Background = lyricsOn ? activeBgBrush : clearBgBrush;
    }

    private void RefreshLyricsForTrack(MediaInfo media)
    {
        string trackKey = media.TrackKey;
        if (string.Equals(_lyricsTrackKey, trackKey, StringComparison.Ordinal))
        {
            LyricsButton.IsVisible = _currentLyrics.HasLyrics;
            return;
        }

        _lyricsTrackKey = trackKey;
        AnimHelper.CancelAndReset(ref _lyricsFetchCts);

        if (!media.HasSession || string.IsNullOrEmpty(trackKey))
        {
            ApplyLoadedLyrics(TrackLyrics.Empty());
            return;
        }

        if (_lyricsService.TryGetCached(trackKey, out var cached))
        {
            ApplyLoadedLyrics(cached);
            return;
        }

        // Hide button immediately until lyrics availability for the new track is confirmed.
        ApplyLoadedLyrics(TrackLyrics.Empty(trackKey));

        _lyricsFetchCts = new CancellationTokenSource();
        var ct = _lyricsFetchCts.Token;
        _ = FetchLyricsAsync(media, trackKey, ct);
    }

    private async Task FetchLyricsAsync(MediaInfo media, string trackKey, CancellationToken ct)
    {
        try
        {
            var result = await _lyricsService.GetLyricsAsync(media, ct);
            if (ct.IsCancellationRequested)
            {
                return;
            }

            Dispatcher.UIThread.Post(() =>
            {
                if (_isClosing || ct.IsCancellationRequested || !string.Equals(_lyricsTrackKey, trackKey, StringComparison.Ordinal))
                {
                    return;
                }

                ApplyLoadedLyrics(result);
            });
        }
        catch (OperationCanceledException)
        {
        }
        catch
        {
        }
    }

    private void ApplyLoadedLyrics(TrackLyrics lyrics)
    {
        bool hadShownLyrics = _isMediaExpanded && _isLyricsPaneOpen && _currentLyrics.HasLyrics;
        _currentLyrics = lyrics;
        _activeLyricIndex = -1;
        LyricsButton.IsVisible = lyrics.HasLyrics;
        BuildLyricsUi(lyrics);

        bool nowShowingLyrics = _isMediaExpanded && _isLyricsPaneOpen && lyrics.HasLyrics;
        SyncLyricsPaneVisibility();

        if (_currentMode == IslandDisplayMode.Media && _isMediaExpanded && hadShownLyrics != nowShowingLyrics)
        {
            ResizeMediaPillForLyricsChange();
        }
        else if (nowShowingLyrics && lyrics.IsSynced)
        {
            UpdateLyricsHighlight(forceScroll: true);
        }
    }

    private void BuildLyricsUi(TrackLyrics lyrics)
    {
        _lyricRowEntries.Clear();
        MediaLyricsStack.Children.Clear();

        if (!lyrics.HasLyrics)
        {
            return;
        }

        MediaLyricsBadgeText.Text = lyrics.IsSynced ? "Sincronizada" : "Letra";

        foreach (var line in lyrics.Lines)
        {
            var tb = new TextBlock
            {
                Text = line.Text,
                FontSize = 12.5,
                FontWeight = FontWeight.Normal,
                Foreground = new SolidColorBrush(Color.FromArgb(0xFF, 0xD4, 0xD4, 0xD8)),
                Opacity = lyrics.IsSynced ? 0.56 : 0.90,
                TextWrapping = TextWrapping.Wrap,
                LineHeight = 18
            };

            var rowBtn = new Button
            {
                Background = Brushes.Transparent,
                BorderThickness = new Thickness(0),
                CornerRadius = new CornerRadius(8),
                Padding = new Thickness(6, 4),
                HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Stretch,
                HorizontalContentAlignment = Avalonia.Layout.HorizontalAlignment.Left,
                IsHitTestVisible = line.Timestamp.HasValue && _currentMedia.CanSeek,
                Content = tb
            };

            if (line.Timestamp is { } ts)
            {
                rowBtn.Click += async (_, _) =>
                {
                    _keepMediaWhileEngaged = true;
                    if (_currentMedia.CanSeek && _currentMedia.HasTimeline)
                    {
                        await _mediaService.SeekAsync(_currentMedia.StartTime + ts);
                    }
                };
            }

            _lyricRowEntries.Add((rowBtn, tb, line.Timestamp));
            MediaLyricsStack.Children.Add(rowBtn);
        }

        MediaLyricsScrollViewer.Offset = new Vector(0, 0);
    }

    private void UpdateLyricsHighlight(bool forceScroll)
    {
        if (!_currentLyrics.HasLyrics || !_currentLyrics.IsSynced || _lyricRowEntries.Count == 0)
        {
            return;
        }

        TimeSpan pos = _currentMedia.ComputePosition(DateTimeOffset.UtcNow);
        int activeIdx = -1;

        for (int i = 0; i < _lyricRowEntries.Count; i++)
        {
            if (_lyricRowEntries[i].Timestamp is { } ts && ts <= pos + TimeSpan.FromMilliseconds(180))
            {
                activeIdx = i;
            }
            else if (_lyricRowEntries[i].Timestamp is { } tsFuture && tsFuture > pos + TimeSpan.FromMilliseconds(180))
            {
                break;
            }
        }

        if (!forceScroll && activeIdx == _activeLyricIndex)
        {
            return;
        }

        _activeLyricIndex = activeIdx;
        Color activeTextColor = Colors.White;
        Color pastTextColor = Color.FromArgb(0xFF, 0xA1, 0xA1, 0xAA);
        Color futureTextColor = Color.FromArgb(0xFF, 0xD4, 0xD4, 0xD8);

        for (int i = 0; i < _lyricRowEntries.Count; i++)
        {
            var (_, tb, _) = _lyricRowEntries[i];
            if (i == activeIdx)
            {
                tb.Foreground = new SolidColorBrush(activeTextColor);
                tb.FontWeight = FontWeight.SemiBold;
                tb.FontSize = 13;
                tb.Opacity = 1.0;
            }
            else if (activeIdx >= 0 && i < activeIdx)
            {
                tb.Foreground = new SolidColorBrush(pastTextColor);
                tb.FontWeight = FontWeight.Normal;
                tb.FontSize = 12;
                tb.Opacity = 0.42;
            }
            else
            {
                tb.Foreground = new SolidColorBrush(futureTextColor);
                tb.FontWeight = FontWeight.Normal;
                tb.FontSize = 12;
                tb.Opacity = 0.62;
            }
        }

        if (activeIdx >= 0 && _isMediaExpanded && _isLyricsPaneOpen && MediaLyricsPanel.IsVisible)
        {
            Dispatcher.UIThread.Post(() => ScrollActiveLyricIntoView(activeIdx), DispatcherPriority.Background);
        }
    }

    private void ScrollActiveLyricIntoView(int activeIdx)
    {
        if (activeIdx < 0 || activeIdx >= _lyricRowEntries.Count)
        {
            return;
        }

        var rowBtn = _lyricRowEntries[activeIdx].RowButton;
        double viewportH = MediaLyricsScrollViewer.Viewport.Height;
        double extentH = MediaLyricsScrollViewer.Extent.Height;
        if (viewportH <= 1 || extentH <= viewportH)
        {
            return;
        }

        var posInStack = rowBtn.TranslatePoint(new Point(0, 0), MediaLyricsStack);
        if (posInStack is not { } origin)
        {
            return;
        }

        double centerY = origin.Y + rowBtn.Bounds.Height * 0.5;
        double targetOffset = Math.Clamp(centerY - viewportH * 0.42, 0.0, extentH - viewportH);
        MediaLyricsScrollViewer.Offset = new Vector(0, targetOffset);
    }

    private void ResizeMediaPillForLyricsChange()
    {
        ComputeModePillDimensions(IslandDisplayMode.Media, out double targetW, out double targetH, out double corner);
        _targetPillWidth = targetW;
        _targetPillHeight = targetH;
        _currentCornerRadius = corner;
        ApplyPillCornerRadius(corner);
        AnimatePillDimensions(targetW, targetH);
        PlayPillMorphBounce(PanelExpandAnchor.Center);
        UpdateSatellites(IslandDisplayMode.Media, IslandDisplayMode.Media, animate: true);

        Dispatcher.UIThread.Post(() =>
        {
            UpdateTitleMarquee(forceRestart: true);
            UpdateMediaTimelineUiAndAnimation();
            if (_isLyricsPaneOpen && _currentLyrics.IsSynced)
            {
                UpdateLyricsHighlight(forceScroll: true);
            }
        }, DispatcherPriority.Background);
    }

    private void SetMediaExpanded(bool expanded)
    {
        if (_isMediaExpanded == expanded)
        {
            return;
        }

        _isMediaExpanded = expanded;
        if (!expanded)
        {
            _isProgressTrackHovered = false;
            AnimateMediaProgressThumbHover(hovered: false, animate: false);
        }
        SyncMediaExpandedVisibility();

        if (_currentMode != IslandDisplayMode.Media)
        {
            return;
        }

        ComputeModePillDimensions(IslandDisplayMode.Media, out double targetW, out double targetH, out double corner);

        _targetPillWidth = targetW;
        _targetPillHeight = targetH;
        _currentCornerRadius = corner;
        ApplyPillCornerRadius(corner);
        AnimatePillDimensions(targetW, targetH);
        PlayPillMorphBounce(PanelExpandAnchor.Center);
        UpdateSatellites(IslandDisplayMode.Media, IslandDisplayMode.Media, animate: true);
        UpdateMediaTimelineTimerState();
        UpdateEqualizerState();
        _webcamTrigger.SetOutsideClickWatchEnabled(_currentMode == IslandDisplayMode.Media && _isMediaExpanded);

        Dispatcher.UIThread.Post(() =>
        {
            if (expanded)
            {
                UpdateTitleMarquee(forceRestart: true);
                UpdateMediaTimelineUiAndAnimation();
                if (_isLyricsPaneOpen && _currentLyrics.IsSynced)
                {
                    UpdateLyricsHighlight(forceScroll: true);
                }
            }
            else
            {
                UpdateCompactTitleMarquee(forceRestart: true);
            }
        }, DispatcherPriority.Background);
    }

    private void UpdateMediaTimelineTimerState()
    {
        bool shouldTick = _currentMode == IslandDisplayMode.Media &&
                          _isMediaExpanded &&
                          _currentMedia.HasTimeline;
        if (shouldTick)
        {
            if (!_mediaTimelineTimer.IsEnabled)
            {
                _mediaTimelineTimer.Start();
            }
        }
        else if (_mediaTimelineTimer.IsEnabled)
        {
            _mediaTimelineTimer.Stop();
        }
    }

    private void UpdateMediaElapsedText()
    {
        if (_currentMode != IslandDisplayMode.Media || !_isMediaExpanded)
        {
            return;
        }

        if (!_currentMedia.HasTimeline)
        {
            MediaElapsedText.Text = "--:--";
            MediaDurationText.Text = "--:--";
            return;
        }

        MediaElapsedText.Text = FormatMediaTime(_currentMedia.ComputePosition(DateTimeOffset.UtcNow));
    }

    private void UpdateMediaTimelineUiAndAnimation()
    {
        AnimHelper.CancelAndReset(ref _mediaTimelineCts);
        AnimHelper.EnsureTransforms(MediaProgressFill, out _, out var fillSt, out _);
        AnimHelper.EnsureTransforms(MediaProgressThumb, out var thumbTt, out _, out _);

        double trackWidth = MediaProgressTrack.Bounds.Width > 1.0 ? MediaProgressTrack.Bounds.Width : 0.0;
        double ComputeThumbX(double ratio) =>
            trackWidth > 10.0
                ? Math.Clamp(ratio * trackWidth, 5.0, trackWidth - 5.0)
                : ratio * trackWidth;

        if (!_currentMedia.HasTimeline)
        {
            fillSt.ScaleX = 0;
            thumbTt.X = 0;
            AnimateMediaProgressThumbHover(_isProgressTrackHovered, animate: false);
            MediaElapsedText.Text = "--:--";
            MediaDurationText.Text = "--:--";
            return;
        }

        DateTimeOffset now = DateTimeOffset.UtcNow;
        TimeSpan currentPos = _currentMedia.ComputePosition(now);
        double progress = _currentMedia.ComputeProgress(now);

        MediaElapsedText.Text = FormatMediaTime(currentPos);
        MediaDurationText.Text = FormatMediaTime(_currentMedia.Duration);
        fillSt.ScaleX = progress;
        double startThumbX = ComputeThumbX(progress);
        thumbTt.X = startThumbX;

        if (_isMediaExpanded &&
            _currentMode == IslandDisplayMode.Media &&
            _currentMedia.IsPlaying &&
            progress < 1.0)
        {
            TimeSpan remaining = _currentMedia.Duration - currentPos;
            if (remaining > TimeSpan.FromMilliseconds(120))
            {
                _mediaTimelineCts = new CancellationTokenSource();
                var ct = _mediaTimelineCts.Token;
                int ms = (int)Math.Min(int.MaxValue, remaining.TotalMilliseconds);
                _ = AnimHelper.RunPropertyAsync(fillSt, ScaleTransform.ScaleXProperty, progress, 1d, ms, AnimHelper.Linear, ct);
                if (trackWidth > 1.0)
                {
                    _ = AnimHelper.RunPropertyAsync(thumbTt, TranslateTransform.XProperty, startThumbX, ComputeThumbX(1.0), ms, AnimHelper.Linear, ct);
                }
            }
        }
    }

    private void OnMediaProgressPointerEntered(object? sender, PointerEventArgs e)
    {
        if (!_currentMedia.HasTimeline)
        {
            return;
        }

        _isProgressTrackHovered = true;
        AnimateMediaProgressThumbHover(hovered: true, animate: true);
    }

    private void OnMediaProgressPointerExited(object? sender, PointerEventArgs e)
    {
        _isProgressTrackHovered = false;
        AnimateMediaProgressThumbHover(hovered: false, animate: true);
    }

    private void AnimateMediaProgressThumbHover(bool hovered, bool animate)
    {
        AnimHelper.CancelAndReset(ref _mediaThumbHoverCts);
        AnimHelper.EnsureTransforms(MediaProgressThumb, out _, out var st, out _);

        bool show = hovered && _isMediaExpanded && _currentMedia.HasTimeline;
        double targetScale = show ? 1.0 : 0.4;
        double targetOpacity = show ? 1.0 : 0.0;

        if (!animate)
        {
            st.ScaleX = targetScale;
            st.ScaleY = targetScale;
            MediaProgressThumb.Opacity = targetOpacity;
            return;
        }

        _mediaThumbHoverCts = new CancellationTokenSource();
        var ct = _mediaThumbHoverCts.Token;
        int ms = show ? 140 : 150;
        _ = AnimHelper.RunPropertyAsync(st, ScaleTransform.ScaleXProperty, st.ScaleX, targetScale, ms, AnimHelper.EaseOutCubic, ct);
        _ = AnimHelper.RunPropertyAsync(st, ScaleTransform.ScaleYProperty, st.ScaleY, targetScale, ms, AnimHelper.EaseOutCubic, ct);
        _ = AnimHelper.RunPropertyAsync(MediaProgressThumb, OpacityProperty, MediaProgressThumb.Opacity, targetOpacity, ms, AnimHelper.EaseOutCubic, ct);
    }

    private static string FormatMediaTime(TimeSpan span)
    {
        if (span < TimeSpan.Zero)
        {
            span = TimeSpan.Zero;
        }

        return span.TotalHours >= 1.0
            ? $"{(int)span.TotalHours}:{span.Minutes:D2}:{span.Seconds:D2}"
            : $"{(int)span.TotalMinutes}:{span.Seconds:D2}";
    }

    private void OnMediaProgressTrackSizeChanged(object? sender, SizeChangedEventArgs e)
    {
        if (_isMediaExpanded && e.NewSize.Width > 1)
        {
            UpdateMediaTimelineUiAndAnimation();
        }
    }

    private async void OnMediaProgressPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        e.Handled = true;
        if (!_currentMedia.HasTimeline || MediaProgressTrack.Bounds.Width <= 1.0)
        {
            return;
        }

        var pt = e.GetPosition(MediaProgressTrack);
        double ratio = Math.Clamp(pt.X / MediaProgressTrack.Bounds.Width, 0.0, 1.0);
        TimeSpan target = _currentMedia.StartTime + TimeSpan.FromTicks((long)(_currentMedia.Duration.Ticks * ratio));
        await _mediaService.SeekAsync(target);
    }

    private void OnMediaTitleViewportSizeChanged(object? sender, SizeChangedEventArgs e)
    {
        if (Math.Abs(e.NewSize.Width - _lastMarqueeViewportWidth) > 0.5)
        {
            UpdateTitleMarquee(forceRestart: false);
        }
    }

    private void OnCompactMediaTitleViewportSizeChanged(object? sender, SizeChangedEventArgs e)
    {
        if (Math.Abs(e.NewSize.Width - _lastCompactMarqueeViewportWidth) > 0.5)
        {
            UpdateCompactTitleMarquee(forceRestart: false);
        }
    }

    private void UpdateTitleMarquee(bool forceRestart) =>
        UpdateMarqueeCore(
            MediaTitleViewport,
            MediaTitleText,
            MediaTitleCloneText,
            MediaTitleSpacer,
            MediaTitleTrack,
            ref _marqueeCts,
            ref _lastMarqueeTitle,
            ref _lastMarqueeViewportWidth,
            gap: 44.0,
            height: 24.0,
            forceRestart);

    private void UpdateCompactTitleMarquee(bool forceRestart) =>
        UpdateMarqueeCore(
            CompactMediaTitleViewport,
            CompactMediaTitleText,
            CompactMediaTitleCloneText,
            CompactMediaTitleSpacer,
            CompactMediaTitleTrack,
            ref _compactMarqueeCts,
            ref _lastCompactMarqueeTitle,
            ref _lastCompactMarqueeViewportWidth,
            gap: 36.0,
            height: 22.0,
            forceRestart);

    private static void UpdateMarqueeCore(
        Control viewport,
        TextBlock primaryText,
        TextBlock cloneText,
        Border spacer,
        StackPanel track,
        ref CancellationTokenSource? cts,
        ref string lastTitle,
        ref double lastViewportWidth,
        double gap,
        double height,
        bool forceRestart)
    {
        double viewportWidth = viewport.Bounds.Width;
        if (viewportWidth <= 0)
        {
            return;
        }

        string title = primaryText.Text ?? string.Empty;
        if (!forceRestart &&
            string.Equals(title, lastTitle, StringComparison.Ordinal) &&
            Math.Abs(viewportWidth - lastViewportWidth) <= 0.5)
        {
            return;
        }

        lastTitle = title;
        lastViewportWidth = viewportWidth;

        primaryText.Measure(new Size(double.PositiveInfinity, height));
        double textWidth = primaryText.DesiredSize.Width;

        AnimHelper.CancelAndReset(ref cts);
        AnimHelper.EnsureTransforms(track, out var tt, out _, out _);
        tt.X = 0;

        if (textWidth <= viewportWidth + 1.0 || string.IsNullOrWhiteSpace(title))
        {
            spacer.IsVisible = false;
            cloneText.IsVisible = false;
            return;
        }

        const double pauseSeconds = 1.35;
        const double speedPxPerSecond = 38.0;

        spacer.Width = gap;
        spacer.IsVisible = true;
        cloneText.Text = title;
        cloneText.IsVisible = true;

        double distance = textWidth + gap;
        int scrollMs = (int)Math.Round(Math.Max(2.2, distance / speedPxPerSecond) * 1000.0);
        int pauseMs = (int)Math.Round(pauseSeconds * 1000.0);

        cts = new CancellationTokenSource();
        var ct = cts.Token;

        _ = RunMarqueeLoopAsync(tt, distance, pauseMs, scrollMs, ct);
    }

    private static async Task RunMarqueeLoopAsync(
        TranslateTransform tt,
        double distance,
        int pauseMs,
        int scrollMs,
        CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            tt.X = 0;
            await AnimHelper.RunPropertyAsync(
                tt,
                TranslateTransform.XProperty,
                0d,
                -distance,
                scrollMs,
                AnimHelper.Linear,
                ct,
                delayMs: pauseMs);
        }
    }

    private void UpdateEqualizerState()
    {
        bool shouldAnimate = _currentMode == IslandDisplayMode.Media && _isMediaExpanded && _currentMedia.IsPlaying;
        if (shouldAnimate && !_isEqualizerRunning)
        {
            _isEqualizerRunning = true;
            StartFluidEqualizerAnimations();
        }
        else if (!shouldAnimate && _isEqualizerRunning)
        {
            _isEqualizerRunning = false;
            StopFluidEqualizerAnimations();
        }
    }

    private void StartFluidEqualizerAnimations()
    {
        AnimHelper.CancelAndReset(ref _eqAnimCts);
        _eqAnimCts = new CancellationTokenSource();
        var ct = _eqAnimCts.Token;

        Border[] bars = [EqBar1, EqBar2, EqBar3, EqBar4];
        (int durationMs, double[] levels)[] profiles =
        [
            (1150, [0.28, 0.92, 0.42, 0.78, 0.28]),
            (1420, [0.86, 0.30, 1.00, 0.44, 0.86]),
            (1260, [0.40, 0.96, 0.28, 0.74, 0.40]),
            (1580, [0.66, 0.26, 0.84, 0.38, 0.66])
        ];

        for (int i = 0; i < bars.Length; i++)
        {
            var (durationMs, levels) = profiles[i];
            AnimHelper.EnsureTransforms(bars[i], out _, out var st, out _);
            _ = RunEqBarLoopAsync(st, durationMs, levels, ct);
        }
    }

    private static async Task RunEqBarLoopAsync(ScaleTransform st, int durationMs, double[] levels, CancellationToken ct)
    {
        int stepMs = durationMs / 4;
        while (!ct.IsCancellationRequested)
        {
            for (int k = 0; k < 4 && !ct.IsCancellationRequested; k++)
            {
                await AnimHelper.RunPropertyAsync(st, ScaleTransform.ScaleYProperty, levels[k], levels[k + 1], stepMs, AnimHelper.WaveEase, ct);
            }
        }
    }

    private void StopFluidEqualizerAnimations()
    {
        AnimHelper.CancelAndReset(ref _eqAnimCts);
        foreach (var eq in new[] { EqBar1, EqBar2, EqBar3, EqBar4 })
        {
            AnimHelper.EnsureTransforms(eq, out _, out var st, out _);
            st.ScaleY = 0.3;
        }
    }

    private async Task UpdateNotificationUiAsync(IslandNotification notification)
    {
        NotificationAppText.Text = notification.AppName;
        NotificationTitleText.Text = notification.Title;
        NotificationBodyText.Text = notification.Body;
        NotificationBodyText.IsVisible = !string.IsNullOrWhiteSpace(notification.Body);

        if (notification.AppLogoBytes is { Length: > 0 } bytes)
        {
            var bitmap = await DecodeBitmapAsync(bytes);
            if (bitmap is not null)
            {
                NotificationLogoBorder.Background = new SolidColorBrush(Color.FromArgb(0x14, 0xFF, 0xFF, 0xFF));
                NotificationLogoBorder.BorderBrush = new SolidColorBrush(Color.FromArgb(0x22, 0xFF, 0xFF, 0xFF));
                NotificationLogoBorder.Padding = new Thickness(4);
                NotificationLogoImage.Source = bitmap;
                NotificationLogoImage.IsVisible = true;
                NotificationFallbackIcon.IsVisible = false;
                return;
            }
        }

        NotificationLogoBorder.Background = new SolidColorBrush(Color.FromArgb(0xFF, 0x1E, 0x3A, 0x5F));
        NotificationLogoBorder.BorderBrush = new SolidColorBrush(Color.FromArgb(0x2E, 0x60, 0xA5, 0xFA));
        NotificationLogoBorder.Padding = new Thickness(0);
        NotificationLogoImage.Source = null;
        NotificationLogoImage.IsVisible = false;
        NotificationFallbackIcon.IsVisible = true;
    }

    private static Task<Bitmap?> DecodeBitmapAsync(byte[] bytes)
    {
        return Task.Run<Bitmap?>(() =>
        {
            try
            {
                using var stream = new MemoryStream(bytes, writable: false);
                return Bitmap.DecodeToWidth(stream, 112);
            }
            catch
            {
                return null;
            }
        });
    }

    private async void OnPreviousClick(object? sender, RoutedEventArgs e)
    {
        _keepMediaWhileEngaged = true;
        await _mediaService.SkipPreviousAsync();
    }

    private async void OnPlayPauseClick(object? sender, RoutedEventArgs e)
    {
        _keepMediaWhileEngaged = true;
        await _mediaService.TogglePlayPauseAsync();
    }

    private async void OnNextClick(object? sender, RoutedEventArgs e)
    {
        _keepMediaWhileEngaged = true;
        await _mediaService.SkipNextAsync();
    }

    private async void OnLikeClick(object? sender, RoutedEventArgs e)
    {
        _keepMediaWhileEngaged = true;
        AnimHelper.CancelAndReset(ref _likeAnimCts);
        _likeAnimCts = new CancellationTokenSource();
        AnimHelper.EnsureTransforms(LikeButton, out _, out var st, out _);
        var spring = AnimHelper.CreateSpring(320, 18);
        _ = AnimHelper.RunPropertyAsync(st, ScaleTransform.ScaleXProperty, 0.72d, 1d, 240, spring, _likeAnimCts.Token);
        _ = AnimHelper.RunPropertyAsync(st, ScaleTransform.ScaleYProperty, 0.72d, 1d, 240, spring, _likeAnimCts.Token);

        await _mediaService.ToggleLikeCurrentTrackAsync();
        bool isLiked = _mediaService.IsCurrentTrackLiked();
        LikeGlyph.Text = isLiked ? "\uEB52" : "\uEB51";
        ApplyMediaTransportButtonColors(_mediaPalette?.AccentColor ?? ResolveEffectiveAccentColor());
    }

    private async void OnShuffleClick(object? sender, RoutedEventArgs e)
    {
        _keepMediaWhileEngaged = true;
        await _mediaService.ToggleShuffleAsync();
    }

    private async void OnRepeatClick(object? sender, RoutedEventArgs e)
    {
        _keepMediaWhileEngaged = true;
        await _mediaService.CycleRepeatAsync();
    }

    private void OnLyricsButtonClick(object? sender, RoutedEventArgs e)
    {
        _keepMediaWhileEngaged = true;
        if (!_currentLyrics.HasLyrics)
        {
            return;
        }

        _isLyricsPaneOpen = !_isLyricsPaneOpen;
        SyncLyricsPaneVisibility();
        if (_currentMode == IslandDisplayMode.Media && _isMediaExpanded)
        {
            ResizeMediaPillForLyricsChange();
        }
    }

    private void OnDismissNotificationClick(object? sender, RoutedEventArgs e)
    {
        _alertDismissTimer.Stop();
        _activeNotification = null;
        EvaluateDisplayMode();
    }

    private void OnTrayToggleVisibility()
    {
        if (_currentMode == IslandDisplayMode.Hidden)
        {
            _isManualToggleVisible = true;
        }
        else
        {
            _settingsService.Update(s => s.AlwaysVisible = false);
            _isManualToggleVisible = false;
            _activeNotification = null;
            _alertDismissTimer.Stop();
            _pendingSystemEvents.Clear();
            DismissTopSystemEvent();
        }

        EvaluateDisplayMode();
    }

    private void OnTrayTogglePin()
    {
        bool nextPinned = !_settingsService.Current.AlwaysVisible;
        _settingsService.Update(s => s.AlwaysVisible = nextPinned);
        if (!nextPinned)
        {
            _isManualToggleVisible = false;
        }
        EvaluateDisplayMode();
    }

    private void OnTrayOpenSettings()
    {
        OpenSettingsWindow();
    }

    public void OpenOnboardingWindow()
    {
        if (_isClosing)
        {
            return;
        }

        if (_onboardingWindow is null)
        {
            _onboardingWindow = new OnboardingWindow(
                _settingsService,
                _weatherService,
                _notificationService);
            _onboardingWindow.PreviewAppearanceRequested += OnSettingsAppearanceInteraction;
            _onboardingWindow.OnboardingFinished += () =>
            {
                _isAppearancePreviewPinned = false;
                if (!_isClosing)
                {
                    EvaluateDisplayMode();
                }
            };
            _onboardingWindow.Closed += (_, _) =>
            {
                _onboardingWindow = null;
                if (_isAppearancePreviewPinned)
                {
                    _isAppearancePreviewPinned = false;
                    if (!_isClosing)
                    {
                        EvaluateDisplayMode();
                    }
                }
            };
            _onboardingWindow.Show();
        }
        else
        {
            _onboardingWindow.Activate();
        }

        nint hwnd = _onboardingWindow.TryGetPlatformHandle()?.Handle ?? 0;
        if (hwnd != 0)
        {
            NativeMethods.SetForegroundWindow(hwnd);
        }
    }

    public void OpenSettingsWindow()
    {
        if (_isClosing)
        {
            return;
        }

        if (_settingsWindow is null)
        {
            _lastAlwaysVisible = _settingsService.Current.AlwaysVisible;
            _settingsWindow = new SettingsWindow(
                _settingsService,
                _weatherService,
                _systemEventsService,
                _notificationService);
            _settingsWindow.AppearanceInteraction += OnSettingsAppearanceInteraction;
            _settingsWindow.AnimationStyleSelected += OnSettingsAnimationStyleSelected;
            _settingsWindow.HandleInteraction += OnSettingsHandleInteraction;
            _settingsWindow.Closed += (_, _) =>
            {
                _settingsWindow = null;
                _handlePreviewTimer.Stop();
                _isHandlePreviewPinned = false;
                if (_isAppearancePreviewPinned)
                {
                    _isAppearancePreviewPinned = false;
                    if (!_isClosing)
                    {
                        EvaluateDisplayMode();
                    }
                }
                else if (!_isClosing)
                {
                    UpdateTriggerHandleVisual();
                }
            };
            _settingsWindow.Show();
        }
        else
        {
            _settingsWindow.Activate();
            _settingsWindow.PlayOpenAnimation();
        }

        nint settingsHwnd = _settingsWindow.TryGetPlatformHandle()?.Handle ?? 0;
        if (settingsHwnd != 0)
        {
            NativeMethods.SetForegroundWindow(settingsHwnd);
        }
    }

    private void OnSettingsAppearanceInteraction()
    {
        if (_isClosing)
        {
            return;
        }

        _handlePreviewTimer.Stop();
        _isHandlePreviewPinned = false;
        if (!_isAppearancePreviewPinned)
        {
            _isAppearancePreviewPinned = true;
            EvaluateDisplayMode();
        }
    }

    private void OnSettingsHandleInteraction()
    {
        if (_isClosing)
        {
            return;
        }

        _isHandlePreviewPinned = true;
        if (_isAppearancePreviewPinned)
        {
            _isAppearancePreviewPinned = false;
            EvaluateDisplayMode();
        }

        UpdateTriggerHandleVisual();
        _handlePreviewTimer.Stop();
        _handlePreviewTimer.Start();
    }

    private void UpdateTriggerHandleVisual()
    {
        if (_isClosing || TriggerHandleBorder is null)
        {
            return;
        }

        var s = _settingsService.Current;
        bool shouldShow = _currentMode == IslandDisplayMode.Hidden &&
                          !_isTopEventVisible &&
                          (s.ShowTriggerHandle || _isHandlePreviewPinned);

        if (!shouldShow)
        {
            TriggerHandleBorder.IsVisible = false;
            return;
        }

        double w = Math.Clamp(s.TriggerHandleWidthPx, 100.0, 440.0);
        double h = Math.Clamp(s.TriggerHandleHeightPx, 6.0, 36.0);
        TriggerHandleBorder.Width = w;
        TriggerHandleBorder.Height = h;
        TriggerHandleBorder.CornerRadius = new CornerRadius(h / 2.0);

        if (_isHandlePreviewPinned)
        {
            Color accent = ParseHexColor(s.AccentColorHex, Color.FromArgb(0xFF, 0x38, 0xBD, 0xF8));
            TriggerHandleBorder.Background = new SolidColorBrush(Color.FromArgb(0x5A, accent.R, accent.G, accent.B));
            TriggerHandleBorder.BorderBrush = new SolidColorBrush(Color.FromArgb(0xD8, accent.R, accent.G, accent.B));
        }
        else
        {
            TriggerHandleBorder.Background = new SolidColorBrush(Color.FromArgb(0x36, 0xFF, 0xFF, 0xFF));
            TriggerHandleBorder.BorderBrush = new SolidColorBrush(Color.FromArgb(0x58, 0xFF, 0xFF, 0xFF));
        }

        TriggerHandleBorder.IsVisible = true;
    }

    private void OnSettingsAnimationStyleSelected()
    {
        if (_isClosing)
        {
            return;
        }

        _isAppearancePreviewPinned = true;
        if (_currentMode == IslandDisplayMode.Hidden)
        {
            EvaluateDisplayMode();
            return;
        }

        ComputeModePillDimensions(_currentMode, out double targetW, out double targetH, out double corner);
        _targetPillWidth = targetW;
        _targetPillHeight = targetH;
        _currentCornerRadius = corner;
        ApplyPillCornerRadius(corner);
        AnimateShow();
        UpdateSatellites(_currentMode, IslandDisplayMode.Hidden, animate: true);
    }

    private void CloseApplication()
    {
        _isClosing = true;
        Close();
    }

    private unsafe void OnWindowClosed(object? sender, EventArgs args)
    {
        _isClosing = true;
        _clockTimer.Stop();
        _alertDismissTimer.Stop();
        _systemEventDismissTimer.Stop();
        _weatherSearchTimer.Stop();
        _weatherSearchCts?.Cancel();
        _weatherSearchCts?.Dispose();
        _mediaTimelineTimer.Stop();
        _handlePreviewTimer.Stop();

        AnimHelper.CancelAndReset(ref _pillAnimCts);
        AnimHelper.CancelAndReset(ref _pillDimAnimCts);
        AnimHelper.CancelAndReset(ref _panelTransCts);
        AnimHelper.CancelAndReset(ref _topEventAnimCts);
        AnimHelper.CancelAndReset(ref _topEventDimCts);
        AnimHelper.CancelAndReset(ref _leftSatAnimCts);
        AnimHelper.CancelAndReset(ref _rightSatAnimCts);
        AnimHelper.CancelAndReset(ref _marqueeCts);
        AnimHelper.CancelAndReset(ref _compactMarqueeCts);
        AnimHelper.CancelAndReset(ref _eqAnimCts);
        AnimHelper.CancelAndReset(ref _discSpinCts);
        AnimHelper.CancelAndReset(ref _mediaTimelineCts);
        AnimHelper.CancelAndReset(ref _mediaThumbHoverCts);
        AnimHelper.CancelAndReset(ref _controlPageAnimCts);
        AnimHelper.CancelAndReset(ref _sysEventAnimCts);
        AnimHelper.CancelAndReset(ref _coverBounceCts);
        AnimHelper.CancelAndReset(ref _lyricsFetchCts);
        AnimHelper.CancelAndReset(ref _likeAnimCts);

        _weatherService.Dispose();
        _systemEventsService.Dispose();
        _voiceRecorderService.Dispose();
        _webcamTrigger.Dispose();
        _mediaService.Dispose();
        _lyricsService.Dispose();
        _notificationService.Dispose();
        _trayIcon?.Dispose();
        _blurOverlay?.Dispose();
        _settingsService.SettingsChanged -= OnSettingsChanged;
        _settingsWindow?.Close();
        _settingsWindow = null;
        _onboardingWindow?.Close();
        _onboardingWindow = null;

        if (_hwnd != 0)
        {
            NativeMethods.RemoveWindowSubclass(_hwnd, &WindowSubclassProc, SubclassId);
        }
        if (ReferenceEquals(_subclassTarget, this))
        {
            _subclassTarget = null;
        }
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static nint WindowSubclassProc(
        nint hWnd,
        uint uMsg,
        nuint wParam,
        nint lParam,
        nuint uIdSubclass,
        nuint dwRefData)
    {
        if (uMsg == NativeMethods.WM_MOUSEACTIVATE)
        {
            return (_subclassTarget?.ShouldAllowKeyboardActivation() ?? false)
                ? NativeMethods.MA_ACTIVATE
                : NativeMethods.MA_NOACTIVATE;
        }

        if (uMsg == NativeMethods.WM_TRAYICON)
        {
            _subclassTarget?._trayIcon?.HandleTrayMessage(lParam);
            return 0;
        }

        return NativeMethods.DefSubclassProc(hWnd, uMsg, wParam, lParam);
    }
}
