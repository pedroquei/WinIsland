using System.Diagnostics;
using System.Globalization;
using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.WindowsRuntime;
using Microsoft.UI.Composition;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Hosting;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Animation;
using Microsoft.UI.Xaml.Media.Imaging;
using Windows.Graphics;
using Windows.Storage.Streams;
using Windows.UI;
using Windows.UI.Notifications.Management;
using WinIsland.Helpers;
using WinIsland.Interop;
using WinIsland.Models;
using WinIsland.Services;
using WinRT.Interop;

namespace WinIsland;

public sealed partial class MainWindow : Window
{
    private const double OverlayWidthDip = 560;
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
    private const double MediaPillExpandedWidth = 392;
    private const double MediaPillExpandedHeight = 192;
    private const double WeatherPillWidth = 392;
    private const double WeatherDetailsHeight = 156;
    private const double CalendarPillWidth = 344;
    private const double CalendarPillBaseHeight = 234;
    private const double ControlCenterPillWidth = 408;
    private const double ControlCenterPillHeight = 240;
    private const double ControlCenterCompactHeight = 200;
    private const double WeatherSearchBaseHeight = 116;
    private const double WeatherSuggestionRowHeight = 36;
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

    private readonly nint _hwnd;
    private readonly Compositor _compositor;
    private readonly Visual _pillVisual;
    private readonly Visual _pillContentVisual;
    private readonly Visual _topEventPillVisual;
    private readonly Visual _systemEventViewVisual;
    private readonly Visual _leftSatelliteVisual;
    private readonly Visual _rightSatelliteVisual;
    private readonly Visual _leftDiscVisual;
    private readonly Visual _rightSatelliteActiveDotVisual;
    private readonly Visual _titleTrackVisual;
    private readonly Visual _compactTitleTrackVisual;
    private readonly Visual _mediaProgressFillVisual;
    private readonly Visual _mediaProgressThumbVisual;
    private readonly Visual _systemEventIconBadgeVisual;
    private readonly Visual _systemEventBatteryFillVisual;
    private readonly Visual[] _eqVisuals;
    private readonly PillShadowRig _pillShadowRig;
    private readonly PillShadowRig _topEventShadowRig;
    private readonly PillShadowRig _leftSatelliteShadowRig;
    private readonly PillShadowRig _rightSatelliteShadowRig;
    private readonly IslandBlurOverlay _blurOverlay;
    private readonly List<IslandBlurOverlay.BlurShapeRect> _blurShapes = new(4);
    private bool _isMainBlurSuspended;
    private bool _isTopEventBlurSuspended;

    private readonly SettingsService _settingsService = new();
    private readonly MediaSessionService _mediaService = new();
    private readonly NotificationService _notificationService = new();
    private readonly SystemEventsService _systemEventsService;
    private readonly WeatherService _weatherService;
    private readonly ControlCenterService _controlCenterService = new();
    private readonly VoiceRecorderService _voiceRecorderService;
    private readonly WebcamTriggerService _webcamTrigger;
    private readonly TrayIconManager _trayIcon;

    private readonly DispatcherQueueTimer _clockTimer;
    private readonly DispatcherQueueTimer _alertDismissTimer;
    private readonly DispatcherQueueTimer _systemEventDismissTimer;
    private readonly DispatcherQueueTimer _weatherSearchTimer;
    private readonly DispatcherQueueTimer _mediaTimelineTimer;
    private readonly DispatcherQueueTimer _handlePreviewTimer;
    private CancellationTokenSource? _weatherSearchCts;

    private IslandDisplayMode _currentMode = IslandDisplayMode.Hidden;
    private UIElement? _currentActivePanel;
    private MediaInfo _currentMedia = MediaInfo.Empty;
    private MediaAdaptivePalette? _mediaPalette;
    private Color? _wallpaperAccentColor;
    private int _controlPageAnimSeq;
    private byte[]? _lastArtworkBytes;
    private int _mediaArtSeq;
    private byte[]? _lastMediaAppIconBytes;
    private int _mediaAppIconSeq;
    private IslandNotification? _activeNotification;
    private SystemEventAlert? _activeSystemEvent;
    private readonly Queue<SystemEventAlert> _pendingSystemEvents = new();
    private Storyboard? _pillStoryboard;
    private int _islandAnimSeq;
    private Storyboard? _topEventStoryboard;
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
    private double _currentCornerRadius = 27;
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
    private uint _trackedPointerId;
    private Windows.Foundation.Point _pointerPressPoint;
    private DateTime _lastWheelPageSwitchUtc = DateTime.MinValue;

    public unsafe MainWindow()
    {
        InitializeComponent();

        SystemBackdrop = new TransparentBackdrop();

        _hwnd = WindowNative.GetWindowHandle(this);
        _subclassTarget = this;

        ConfigureOverlayWindow();
        _blurOverlay = new IslandBlurOverlay(_hwnd);
        _blurOverlay.SetBlurIntensity(_settingsService.Current.BlurIntensityPercent);
        NativeMethods.SetWindowSubclass(_hwnd, &WindowSubclassProc, SubclassId, 0);

        ElementCompositionPreview.SetIsTranslationEnabled(IslandPillContainer, true);
        _pillVisual = ElementCompositionPreview.GetElementVisual(IslandPillContainer);
        _compositor = _pillVisual.Compositor;

        _pillShadowRig = new PillShadowRig(_compositor, IslandShadowHost, blurPx: 18, offsetY: 1, maxAlpha: 152, supportNotch: true);
        _pillShadowRig.Update(_targetPillWidth, _targetPillHeight, _currentCornerRadius);

        _pillContentVisual = ElementCompositionPreview.GetElementVisual(PillContentHost);
        _pillContentVisual.Opacity = 1f;

        ElementCompositionPreview.SetIsTranslationEnabled(LeftSatelliteContainer, true);
        LeftSatelliteContainer.Visibility = Visibility.Collapsed;
        _leftSatelliteVisual = ElementCompositionPreview.GetElementVisual(LeftSatelliteContainer);
        _leftSatelliteVisual.CenterPoint = new Vector3((float)(SatelliteSizeDip / 2.0), (float)(SatelliteSizeDip / 2.0), 0f);
        _leftSatelliteVisual.Properties.InsertVector3("Translation", new Vector3(-160f, (float)HiddenOffsetY, 0f));
        _leftSatelliteVisual.Scale = new Vector3(0.4f, 0.4f, 1f);
        _leftSatelliteVisual.Opacity = 0f;
        _leftSatelliteShadowRig = new PillShadowRig(_compositor, LeftSatelliteShadowHost, blurPx: 14, offsetY: 1, maxAlpha: 140);
        _leftSatelliteShadowRig.Update(SatelliteSizeDip, SatelliteSizeDip, SatelliteSizeDip / 2.0);

        ElementCompositionPreview.SetIsTranslationEnabled(RightSatelliteContainer, true);
        RightSatelliteContainer.Visibility = Visibility.Collapsed;
        _rightSatelliteVisual = ElementCompositionPreview.GetElementVisual(RightSatelliteContainer);
        _rightSatelliteVisual.CenterPoint = new Vector3((float)(SatelliteSizeDip / 2.0), (float)(SatelliteSizeDip / 2.0), 0f);
        _rightSatelliteVisual.Properties.InsertVector3("Translation", new Vector3(160f, (float)HiddenOffsetY, 0f));
        _rightSatelliteVisual.Scale = new Vector3(0.4f, 0.4f, 1f);
        _rightSatelliteVisual.Opacity = 0f;
        _rightSatelliteShadowRig = new PillShadowRig(_compositor, RightSatelliteShadowHost, blurPx: 14, offsetY: 1, maxAlpha: 140);
        _rightSatelliteShadowRig.Update(SatelliteSizeDip, SatelliteSizeDip, SatelliteSizeDip / 2.0);

        _leftDiscVisual = ElementCompositionPreview.GetElementVisual(LeftSatelliteDiscIcon);
        _leftDiscVisual.CenterPoint = new Vector3(11f, 11f, 0f);
        _rightSatelliteActiveDotVisual = ElementCompositionPreview.GetElementVisual(RightSatelliteActiveDot);
        _rightSatelliteActiveDotVisual.Opacity = 0f;

        ElementCompositionPreview.SetIsTranslationEnabled(MediaTitleTrack, true);
        _titleTrackVisual = ElementCompositionPreview.GetElementVisual(MediaTitleTrack);

        ElementCompositionPreview.SetIsTranslationEnabled(CompactMediaTitleTrack, true);
        _compactTitleTrackVisual = ElementCompositionPreview.GetElementVisual(CompactMediaTitleTrack);

        _mediaProgressFillVisual = ElementCompositionPreview.GetElementVisual(MediaProgressFill);
        _mediaProgressFillVisual.CenterPoint = new Vector3(0f, 2.5f, 0f);
        _mediaProgressFillVisual.Scale = new Vector3(0f, 1f, 1f);

        ElementCompositionPreview.SetIsTranslationEnabled(MediaProgressThumb, true);
        _mediaProgressThumbVisual = ElementCompositionPreview.GetElementVisual(MediaProgressThumb);
        _mediaProgressThumbVisual.CenterPoint = new Vector3(5f, 5f, 0f);
        _mediaProgressThumbVisual.Properties.InsertVector3("Translation", Vector3.Zero);
        _mediaProgressThumbVisual.Scale = new Vector3(0.4f, 0.4f, 1f);
        _mediaProgressThumbVisual.Opacity = 0f;

        _systemEventIconBadgeVisual = ElementCompositionPreview.GetElementVisual(SystemEventIconBadge);
        _systemEventIconBadgeVisual.CenterPoint = new Vector3(18f, 18f, 0f);
        _systemEventBatteryFillVisual = ElementCompositionPreview.GetElementVisual(SystemEventBatteryFill);
        _systemEventBatteryFillVisual.CenterPoint = Vector3.Zero;

        ElementCompositionPreview.SetIsTranslationEnabled(TopEventContainer, true);
        TopEventContainer.Visibility = Visibility.Collapsed;
        _topEventPillVisual = ElementCompositionPreview.GetElementVisual(TopEventContainer);
        _topEventPillVisual.CenterPoint = new Vector3(21f, 21f, 0f);
        _topEventPillVisual.Properties.InsertVector3("Translation", new Vector3(0f, (float)HiddenOffsetY, 0f));
        _topEventPillVisual.Scale = new Vector3(0.65f, 0.65f, 1f);
        _topEventPillVisual.Opacity = 0f;
        _topEventShadowRig = new PillShadowRig(_compositor, TopEventShadowHost, blurPx: 16, offsetY: 1, maxAlpha: 148);
        _topEventShadowRig.Update(SystemEventPillWidth, SystemEventPillHeight, SystemEventPillHeight / 2.0);

        _systemEventViewVisual = ElementCompositionPreview.GetElementVisual(SystemEventView);
        _systemEventViewVisual.CenterPoint = new Vector3((float)(SystemEventPillWidth / 2.0), (float)(SystemEventPillHeight / 2.0), 0f);
        _systemEventViewVisual.Opacity = 0f;

        foreach (UIElement panel in new UIElement[]
        {
            ClockView, MediaView, WeatherView, CalendarView, ControlCenterView, NotificationView,
            ControlShortcutsPage1, ControlShortcutsPage2
        })
        {
            ElementCompositionPreview.SetIsTranslationEnabled(panel, true);
        }

        _eqVisuals =
        [
            ElementCompositionPreview.GetElementVisual(EqBar1),
            ElementCompositionPreview.GetElementVisual(EqBar2),
            ElementCompositionPreview.GetElementVisual(EqBar3),
            ElementCompositionPreview.GetElementVisual(EqBar4)
        ];
        foreach (var eqVisual in _eqVisuals)
        {
            eqVisual.CenterPoint = new Vector3(1.4f, 10f, 0f);
            eqVisual.Scale = new Vector3(1f, 0.3f, 1f);
        }

        // Start smoothly tucked above the top screen edge (hidden)
        _pillVisual.Properties.InsertVector3("Translation", new Vector3(0f, (float)HiddenOffsetY, 0f));
        _pillVisual.Scale = new Vector3(0.86f, 0.74f, 1f);
        _pillVisual.Opacity = 0f;
        IslandPillContainer.Visibility = Visibility.Collapsed;
        SyncBlurOverlay();

        _systemEventsService = new SystemEventsService(DispatcherQueue, _settingsService);
        _systemEventsService.EventTriggered += OnSystemEventTriggered;

        _weatherService = new WeatherService(DispatcherQueue, _settingsService);
        _weatherService.WeatherUpdated += OnWeatherUpdated;

        _voiceRecorderService = new VoiceRecorderService(DispatcherQueue);
        _voiceRecorderService.StateChanged += OnVoiceRecorderStateChanged;

        // System tray icon + window icon using standardized WinIsland logo
        string iconPath = Path.Combine(AppContext.BaseDirectory, "Assets", "AppIcon.ico");
        if (File.Exists(iconPath))
        {
            AppWindow.SetIcon(iconPath);
        }
        _trayIcon = new TrayIconManager(_hwnd, iconPath, "WinIsland — Clique para abrir configurações");
        _trayIcon.IsPinnedProvider = () => _settingsService.Current.AlwaysVisible;
        _trayIcon.ToggleVisibilityRequested += OnTrayToggleVisibility;
        _trayIcon.TogglePinRequested += OnTrayTogglePin;
        _trayIcon.OpenSettingsRequested += OnTrayOpenSettings;
        _trayIcon.TestNotificationRequested += () => _notificationService.EmitDemoNotification();
        _trayIcon.TestSystemEventRequested += () => _systemEventsService.EmitDemoEvent();
        _trayIcon.NotificationSettingsRequested += () => _ = _notificationService.RetryAccessAsync();
        _trayIcon.ExitRequested += CloseApplication;

        // Top-center webcam trigger & dynamic click-through hit testing
        _webcamTrigger = new WebcamTriggerService(
            DispatcherQueue,
            GetVisibleHitBounds,
            () => _currentMode != IslandDisplayMode.Hidden || _isTopEventVisible,
            GetDpiScale);
        _webcamTrigger.SetHandleSize(_settingsService.Current.TriggerHandleWidthPx, _settingsService.Current.TriggerHandleHeightPx);
        _webcamTrigger.EngagementChanged += OnCursorEngagementChanged;
        _webcamTrigger.PointerOverPillChanged += OnPointerOverPillChanged;
        _webcamTrigger.ClickedOutsideInteractiveArea += OnClickedOutsideIsland;
        _webcamTrigger.EnsureTopMostTick += () => EnsureAlwaysOnTop(force: false);

        // Clock timer (1s)
        _clockTimer = DispatcherQueue.CreateTimer();
        _clockTimer.Interval = TimeSpan.FromSeconds(1);
        _clockTimer.IsRepeating = true;
        _clockTimer.Tick += (_, _) => UpdateClockDisplay();

        // Notification auto-hide timer
        _alertDismissTimer = DispatcherQueue.CreateTimer();
        _alertDismissTimer.Interval = TimeSpan.FromSeconds(_settingsService.Current.AlertDurationSeconds);
        _alertDismissTimer.IsRepeating = false;
        _alertDismissTimer.Tick += OnAlertTimeout;

        // Top system event pill auto-hide timer
        _systemEventDismissTimer = DispatcherQueue.CreateTimer();
        _systemEventDismissTimer.Interval = TimeSpan.FromSeconds(_settingsService.Current.StatusAlertDurationSeconds);
        _systemEventDismissTimer.IsRepeating = false;
        _systemEventDismissTimer.Tick += OnSystemEventTimeout;

        // Pill weather autocomplete debounce timer
        _weatherSearchTimer = DispatcherQueue.CreateTimer();
        _weatherSearchTimer.Interval = TimeSpan.FromMilliseconds(280);
        _weatherSearchTimer.IsRepeating = false;
        _weatherSearchTimer.Tick += (_, _) => _ = SearchPillWeatherLocationsAsync();

        // Expanded media playback timestamp refresh timer
        _mediaTimelineTimer = DispatcherQueue.CreateTimer();
        _mediaTimelineTimer.Interval = TimeSpan.FromMilliseconds(500);
        _mediaTimelineTimer.IsRepeating = true;
        _mediaTimelineTimer.Tick += (_, _) => UpdateMediaElapsedText();

        // Temporary handle preview timer while editing handle settings
        _handlePreviewTimer = DispatcherQueue.CreateTimer();
        _handlePreviewTimer.Interval = TimeSpan.FromMilliseconds(2600);
        _handlePreviewTimer.IsRepeating = false;
        _handlePreviewTimer.Tick += (_, _) =>
        {
            _isHandlePreviewPinned = false;
            UpdateTriggerHandleVisual();
        };

        _settingsService.SettingsChanged += OnSettingsChanged;
        _mediaService.MediaChanged += OnMediaChanged;
        _notificationService.NotificationReceived += OnNotificationReceived;

        AppWindow.Changed += OnAppWindowChanged;
        Activated += OnWindowActivated;
        RootCanvas.Loaded += OnRootLoaded;
        Closed += OnWindowClosed;

        ApplyAppearanceSettings(animatePosition: false);
        UpdateClockDisplay();
    }

    private async void OnRootLoaded(object sender, RoutedEventArgs e)
    {
        ConfigureOverlayWindow();
        EnsureAlwaysOnTop(force: true);
        UpdatePillCenterPoint(_targetPillWidth);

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

    private void OnWindowActivated(object sender, WindowActivatedEventArgs args)
    {
        EnsureAlwaysOnTop(force: true);
    }

    private void OnAppWindowChanged(AppWindow sender, AppWindowChangedEventArgs args)
    {
        if (args.DidZOrderChange)
        {
            EnsureAlwaysOnTop(force: false);
        }
    }

    private void ConfigureOverlayWindow()
    {
        if (AppWindow.Presenter is OverlappedPresenter presenter)
        {
            presenter.IsAlwaysOnTop = true;
            presenter.IsMaximizable = false;
            presenter.IsMinimizable = false;
            presenter.IsResizable = false;
            presenter.SetBorderAndTitleBar(false, false);
        }

        AppWindow.IsShownInSwitchers = false;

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

        var margins = new NativeMethods.MARGINS
        {
            cxLeftWidth = -1,
            cxRightWidth = -1,
            cyTopHeight = -1,
            cyBottomHeight = -1
        };
        NativeMethods.DwmExtendFrameIntoClientArea(_hwnd, ref margins);

        int ncPolicy = NativeMethods.DWMNCRP_DISABLED;
        NativeMethods.DwmSetWindowAttribute(_hwnd, NativeMethods.DWMWA_NCRENDERING_POLICY, ref ncPolicy, sizeof(int));

        int cornerPref = NativeMethods.DWMWCP_DONOTROUND;
        NativeMethods.DwmSetWindowAttribute(_hwnd, NativeMethods.DWMWA_WINDOW_CORNER_PREFERENCE, ref cornerPref, sizeof(int));

        uint noBorder = NativeMethods.DWMWA_COLOR_NONE;
        NativeMethods.DwmSetWindowAttribute(_hwnd, NativeMethods.DWMWA_BORDER_COLOR, ref noBorder, sizeof(uint));

        PositionOverlayAtTopCenter();
    }

    private bool TryGetOverlayBoundsPx(out int x, out int y, out int widthPx, out int heightPx, out double scale)
    {
        var primary = DisplayArea.Primary;
        if (primary is null)
        {
            x = y = widthPx = heightPx = 0;
            scale = 1.0;
            return false;
        }

        scale = GetDpiScale();
        widthPx = (int)Math.Round(OverlayWidthDip * scale);
        heightPx = (int)Math.Round(OverlayHeightDip * scale);
        x = primary.OuterBounds.X + ((primary.OuterBounds.Width - widthPx) / 2);
        y = primary.OuterBounds.Y;
        return true;
    }

    private void PositionOverlayAtTopCenter()
    {
        if (!TryGetOverlayBoundsPx(out int x, out int y, out int widthPx, out int heightPx, out _))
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
            double w = IslandPill.ActualWidth > 1 ? IslandPill.ActualWidth : _targetPillWidth;
            double h = IslandPill.ActualHeight > 1 ? IslandPill.ActualHeight : _targetPillHeight;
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
            // Inset 1 DIP so aliased GDI region never pokes outside anti-aliased WinUI circle edge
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
            double w = TopEventPill.ActualWidth > 1 ? TopEventPill.ActualWidth : SystemEventPillWidth;
            double h = TopEventPill.ActualHeight > 1 ? TopEventPill.ActualHeight : SystemEventPillHeight;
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
            if (AppWindow.Presenter is OverlappedPresenter presenter)
            {
                if (missingTopMostStyle && presenter.IsAlwaysOnTop)
                {
                    presenter.IsAlwaysOnTop = false;
                }
                presenter.IsAlwaysOnTop = true;
            }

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
        uint dpi = NativeMethods.GetDpiForWindow(_hwnd);
        return dpi > 0 ? dpi / 96.0 : 1.0;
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

        double scale = GetDpiScale();
        var winPos = AppWindow.Position;
        var winSize = AppWindow.Size;
        int centerX = winPos.X + (winSize.Width / 2);

        var rects = new List<RectInt32>(4);

        if (_isTopEventVisible)
        {
            int topW = (int)Math.Round(SystemEventPillWidth * scale);
            int topH = (int)Math.Round(SystemEventPillHeight * scale);
            int topX = centerX - (topW / 2);
            int topY = winPos.Y + (int)Math.Round(GetTopEventPillYDip() * scale);
            rects.Add(new RectInt32(topX, topY, topW, topH));
        }

        if (_currentMode != IslandDisplayMode.Hidden)
        {
            double islandTop = GetActiveIslandTopOffsetDip();
            int pillW = (int)Math.Round(_targetPillWidth * scale);
            int pillH = (int)Math.Round(_targetPillHeight * scale);
            int pillX = centerX - (pillW / 2);
            int pillY = winPos.Y + (int)Math.Round(islandTop * scale);
            rects.Add(new RectInt32(pillX, pillY, pillW, pillH));

            int satSize = (int)Math.Round(_currentSatelliteSizeDip * scale);
            int satGap = (int)Math.Round(SatelliteGapDip * scale);

            if (_leftSatelliteVisible)
            {
                int leftX = pillX - satGap - satSize;
                int leftY = winPos.Y + (int)Math.Round((islandTop + _leftSatelliteTopOffsetDip) * scale);
                rects.Add(new RectInt32(leftX, leftY, satSize, satSize));
            }

            if (_rightSatelliteVisible)
            {
                int rightX = pillX + pillW + satGap;
                int rightY = winPos.Y + (int)Math.Round((islandTop + _rightSatelliteTopOffsetDip) * scale);
                rects.Add(new RectInt32(rightX, rightY, satSize, satSize));
            }
        }

        return rects;
    }

    private void SetClickThrough(bool clickThrough)
    {
        if (_isClickThrough == clickThrough)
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
            if (_activeNotification is not null && !_alertDismissTimer.IsRunning)
            {
                _alertDismissTimer.Start();
            }
            if (_isTopEventVisible && _activeSystemEvent is not null && !_systemEventDismissTimer.IsRunning)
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
        DispatcherQueue.TryEnqueue(async () =>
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
        DispatcherQueue.TryEnqueue(async () =>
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
            _topEventStoryboard?.Stop();
            TopEventPill.Width = SystemEventPillWidth;
            TopEventPill.Height = SystemEventPillHeight;
            _systemEventViewVisual.StopAnimation(nameof(Visual.Opacity));
            _systemEventViewVisual.Opacity = 1f;
            _topEventPillVisual.CenterPoint = new Vector3((float)(SystemEventPillWidth / 2.0), (float)(SystemEventPillHeight / 2.0), 0f);
            UpdateTopEventPosition(animate: true);
            _topEventPillVisual.StopAnimation(nameof(Visual.Scale));
            _topEventPillVisual.Scale = new Vector3(0.86f, 0.86f, 1f);
            var swapSpring = _compositor.CreateSpringVector3Animation();
            swapSpring.FinalValue = Vector3.One;
            swapSpring.DampingRatio = 0.68f;
            swapSpring.Period = TimeSpan.FromMilliseconds(42);
            _topEventPillVisual.StartAnimation(nameof(Visual.Scale), swapSpring);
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

    private void OnAlertTimeout(DispatcherQueueTimer sender, object args)
    {
        _activeNotification = null;
        EvaluateDisplayMode();
    }

    private void OnSystemEventTimeout(DispatcherQueueTimer sender, object args)
    {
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
            _isManualToggleVisible = false;
            _isMediaExpanded = false;
            _isProgressTrackHovered = false;
            AnimateMediaProgressThumbHover(hovered: false, animate: false);
            _isWeatherPageOpen = false;
            _isWeatherEditingLocation = false;
            _isCalendarPageOpen = false;
            _isControlCenterOpen = false;
            _calendarOpenedFromControlCenter = false;
            _weatherOpenedFromControlCenter = false;
            _isWeatherBoxHovered = false;
            _isWeatherBoxFocused = false;
            HidePillWeatherSuggestions(resizePill: false);
            SyncWindowActivationStyle();
            _pendingSlideFromLeft = null;
            UpdateMediaTimelineTimerState();
            SetClickThrough(true);
            AnimateHide();
            UpdateSatellites(IslandDisplayMode.Hidden, previousMode, animate: true);
        }
        else
        {
            IslandPillContainer.Opacity = 1.0;
            IslandPillContainer.Visibility = Visibility.Visible;
            PositionOverlayAtTopCenter();
            EnsureAlwaysOnTop(force: true);
            ApplyModeContentAndSize(
                nextMode,
                previousMode,
                animateResize: previousMode != IslandDisplayMode.Hidden);

            if (previousMode == IslandDisplayMode.Hidden)
            {
                AnimateShow();
            }

            UpdateMediaTimelineTimerState();
            UpdateSatellites(nextMode, previousMode, animate: true);
            SetClickThrough(!_isPointerOverPill);
        }

        ApplyMediaAdaptiveAppearance();
        UpdateEqualizerState();
        UpdateDiscSpinState();
        UpdateTriggerHandleVisual();
        if (_isTopEventVisible)
        {
            UpdateTopEventPosition(animate: true);
        }
        _webcamTrigger.SetOutsideClickWatchEnabled(_currentMode == IslandDisplayMode.Media && _isMediaExpanded);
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
                    targetW = Math.Clamp(MediaPillExpandedWidth + widthDelta * 0.5, 360.0, 440.0);
                    targetH = Math.Clamp(MediaPillExpandedHeight + Math.Max(-6.0, heightDelta), 186.0, 226.0);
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
    }

    private void ApplyModeContentAndSize(
        IslandDisplayMode mode,
        IslandDisplayMode previousMode,
        bool animateResize)
    {
        ComputeModePillDimensions(mode, out double targetW, out double targetH, out double bottomCornerRadius);
        UIElement targetPanel;

        switch (mode)
        {
            case IslandDisplayMode.Media:
                SyncMediaExpandedVisibility();
                targetPanel = MediaView;
                DispatcherQueue.TryEnqueue(DispatcherQueuePriority.Low, () =>
                {
                    if (_isMediaExpanded)
                    {
                        UpdateTitleMarquee(forceRestart: true);
                        UpdateMediaTimelineUiAndAnimation();
                    }
                    else
                    {
                        UpdateCompactTitleMarquee(forceRestart: true);
                    }
                });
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
        double prevW = _targetPillWidth;
        double prevH = _targetPillHeight;

        _targetPillWidth = targetW;
        _targetPillHeight = targetH;
        _currentCornerRadius = bottomCornerRadius;
        ApplyPillCornerRadius(bottomCornerRadius);
        UpdatePillCenterPoint(targetW, expandAnchor);

        TransitionToPanel(
            targetPanel,
            animateTransition: animateResize,
            slideFromLeft: slideFromLeft,
            expandAnchor: expandAnchor,
            previousWidth: prevW,
            previousHeight: prevH);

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
        UIElement targetPanel,
        bool animateTransition,
        bool slideFromLeft,
        PanelExpandAnchor expandAnchor = PanelExpandAnchor.Center,
        double previousWidth = 0,
        double previousHeight = 0)
    {
        var previousPanel = _currentActivePanel;
        _currentActivePanel = targetPanel;

        if (!animateTransition || previousPanel is null || ReferenceEquals(previousPanel, targetPanel))
        {
            foreach (UIElement p in new UIElement[] { ClockView, MediaView, WeatherView, CalendarView, ControlCenterView, NotificationView })
            {
                bool isTarget = ReferenceEquals(p, targetPanel);
                p.Opacity = 1.0;
                p.Visibility = isTarget ? Visibility.Visible : Visibility.Collapsed;
                var v = ElementCompositionPreview.GetElementVisual(p);
                v.StopAnimation("Translation");
                v.StopAnimation(nameof(Visual.Opacity));
                v.StopAnimation(nameof(Visual.Scale));
                v.Properties.InsertVector3("Translation", Vector3.Zero);
                v.Scale = Vector3.One;
                v.Opacity = isTarget ? 1f : 0f;
            }
            return;
        }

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

        float prevW = (float)(previousWidth > 1 ? previousWidth : _targetPillWidth);
        float prevH = (float)(previousHeight > 1 ? previousHeight : _targetPillHeight);

        float outOffset = isAnchoredExpand
            ? 0f
            : (isPageSwap
                ? (slideFromLeft ? 95f : -95f)
                : (slideFromLeft ? 38f : -38f));
        Vector3 outTargetScale = isAnchoredExpand
            ? new Vector3(0.76f, 0.80f, 1f)
            : (isPageSwap
                ? new Vector3(0.56f, 0.56f, 1f)
                : new Vector3(0.94f, 0.94f, 1f));

        var outVisual = ElementCompositionPreview.GetElementVisual(previousPanel);
        float outCenterX = expandAnchor switch
        {
            PanelExpandAnchor.Left => 0f,
            PanelExpandAnchor.Right => prevW,
            _ => prevW / 2f
        };
        outVisual.CenterPoint = new Vector3(outCenterX, prevH / 2f, 0f);

        var outEase = _compositor.CreateCubicBezierEasingFunction(new Vector2(0.4f, 0f), new Vector2(0.2f, 1f));
        var outSlide = _compositor.CreateVector3KeyFrameAnimation();
        outSlide.InsertKeyFrame(1f, new Vector3(outOffset, 0f, 0f), outEase);
        outSlide.Duration = TimeSpan.FromMilliseconds(isPageSwap ? 190 : 160);

        var outOpacity = _compositor.CreateScalarKeyFrameAnimation();
        outOpacity.InsertKeyFrame(1f, 0f, outEase);
        outOpacity.Duration = TimeSpan.FromMilliseconds(150);

        var outScale = _compositor.CreateVector3KeyFrameAnimation();
        outScale.InsertKeyFrame(1f, outTargetScale, outEase);
        outScale.Duration = TimeSpan.FromMilliseconds(isPageSwap ? 190 : 160);

        var outBatch = _compositor.CreateScopedBatch(CompositionBatchTypes.Animation);
        outVisual.StartAnimation("Translation", outSlide);
        outVisual.StartAnimation(nameof(Visual.Opacity), outOpacity);
        outVisual.StartAnimation(nameof(Visual.Scale), outScale);
        outBatch.End();

        outBatch.Completed += (_, _) =>
        {
            if (!ReferenceEquals(_currentActivePanel, previousPanel))
            {
                previousPanel.Visibility = Visibility.Collapsed;
                outVisual.Properties.InsertVector3("Translation", Vector3.Zero);
                outVisual.Scale = Vector3.One;
            }
        };

        float inStartOffset = isAnchoredExpand
            ? 0f
            : (isPageSwap
                ? (slideFromLeft ? -115f : 115f)
                : (slideFromLeft ? -44f : 44f));
        Vector3 inStartScale = isAnchoredExpand
            ? new Vector3(0.74f, 0.80f, 1f)
            : (isPageSwap
                ? new Vector3(0.50f, 0.58f, 1f)
                : new Vector3(0.94f, 0.94f, 1f));

        targetPanel.Opacity = 1.0;
        targetPanel.Visibility = Visibility.Visible;
        var inVisual = ElementCompositionPreview.GetElementVisual(targetPanel);
        float inCenterX = expandAnchor switch
        {
            PanelExpandAnchor.Left => 0f,
            PanelExpandAnchor.Right => (float)_targetPillWidth,
            _ => (float)(_targetPillWidth / 2.0)
        };
        inVisual.CenterPoint = new Vector3(inCenterX, (float)(_targetPillHeight / 2.0), 0f);
        inVisual.StopAnimation("Translation");
        inVisual.StopAnimation(nameof(Visual.Opacity));
        inVisual.StopAnimation(nameof(Visual.Scale));
        inVisual.Properties.InsertVector3("Translation", new Vector3(inStartOffset, 0f, 0f));
        inVisual.Scale = inStartScale;
        inVisual.Opacity = 0f;

        var inSlideSpring = _compositor.CreateSpringVector3Animation();
        inSlideSpring.FinalValue = Vector3.Zero;
        inSlideSpring.DampingRatio = 0.76f;
        inSlideSpring.Period = TimeSpan.FromMilliseconds(42);

        var inScaleSpring = _compositor.CreateSpringVector3Animation();
        inScaleSpring.FinalValue = Vector3.One;
        inScaleSpring.DampingRatio = 0.76f;
        inScaleSpring.Period = TimeSpan.FromMilliseconds(42);

        var inOpacity = _compositor.CreateScalarKeyFrameAnimation();
        inOpacity.InsertKeyFrame(1f, 1f, _compositor.CreateCubicBezierEasingFunction(new Vector2(0.16f, 1f), new Vector2(0.3f, 1f)));
        inOpacity.Duration = TimeSpan.FromMilliseconds(240);

        inVisual.StartAnimation("Translation", inSlideSpring);
        inVisual.StartAnimation(nameof(Visual.Scale), inScaleSpring);
        inVisual.StartAnimation(nameof(Visual.Opacity), inOpacity);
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

        float sideOffsetX = (float)(_targetPillWidth / 2.0 + SatelliteGapDip + satSize / 2.0);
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
            ToolTipService.SetToolTip(LeftSatelliteButton, mediaTooltip);

            bool appearing = !_leftSatelliteVisible;
            bool emergingFromCard = isPageSwap && nextPageIdx > prevPageIdx;
            int delayMs = revealDelayMs;
            _leftSatelliteVisible = true;
            LeftSatelliteContainer.Visibility = Visibility.Visible;
            LeftSatelliteButton.IsHitTestVisible = true;
            float targetY = (float)(topBase + _leftSatelliteTopOffsetDip);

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

            AnimateSatelliteIn(LeftSatelliteContainer, _leftSatelliteVisual, -sideOffsetX, targetY, appearing || emergingFromCard, animate, fromCardMorph: emergingFromCard, delayMs: delayMs);
        }
        else if (_leftSatelliteVisible || !animate)
        {
            bool meltingIntoCard = isPageSwap && nextPageIdx < prevPageIdx;
            _leftSatelliteVisible = false;
            ++_leftSatelliteBlurSeq;
            _isLeftSatelliteBlurReady = false;
            LeftSatelliteButton.IsHitTestVisible = false;
            AnimateSatelliteOut(LeftSatelliteContainer, _leftSatelliteVisual, () => !_leftSatelliteVisible, -sideOffsetX, animate, intoCardMorph: meltingIntoCard);
        }

        if (showRight)
        {
            RightSatelliteControlIcon.Visibility = Visibility.Visible;
            RightSatelliteActiveDot.Visibility = _voiceRecorderService.IsRecording ? Visibility.Visible : Visibility.Collapsed;
            ToolTipService.SetToolTip(RightSatelliteButton, "Central de controles");

            bool appearing = !_rightSatelliteVisible;
            bool emergingFromCard = isPageSwap && nextPageIdx < prevPageIdx;
            int delayMs = revealDelayMs;
            _rightSatelliteVisible = true;
            RightSatelliteContainer.Visibility = Visibility.Visible;
            RightSatelliteButton.IsHitTestVisible = true;
            float targetY = (float)(topBase + _rightSatelliteTopOffsetDip);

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

            AnimateSatelliteIn(RightSatelliteContainer, _rightSatelliteVisual, sideOffsetX, targetY, appearing || emergingFromCard, animate, fromCardMorph: emergingFromCard, delayMs: delayMs);
        }
        else if (_rightSatelliteVisible || !animate)
        {
            bool meltingIntoCard = isPageSwap && nextPageIdx > prevPageIdx;
            _rightSatelliteVisible = false;
            ++_rightSatelliteBlurSeq;
            _isRightSatelliteBlurReady = false;
            RightSatelliteButton.IsHitTestVisible = false;
            AnimateSatelliteOut(RightSatelliteContainer, _rightSatelliteVisual, () => !_rightSatelliteVisible, sideOffsetX, animate, intoCardMorph: meltingIntoCard);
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
        var center = new Vector3((float)radius, (float)radius, 0f);

        LeftSatelliteContainer.Width = sizeDip;
        LeftSatelliteContainer.Height = sizeDip;
        LeftSatelliteButton.Width = sizeDip;
        LeftSatelliteButton.Height = sizeDip;
        LeftSatelliteButton.CornerRadius = corner;
        _leftSatelliteVisual.CenterPoint = center;
        _leftSatelliteShadowRig.Update(sizeDip, sizeDip, radius);

        RightSatelliteContainer.Width = sizeDip;
        RightSatelliteContainer.Height = sizeDip;
        RightSatelliteButton.Width = sizeDip;
        RightSatelliteButton.Height = sizeDip;
        RightSatelliteButton.CornerRadius = corner;
        _rightSatelliteVisual.CenterPoint = center;
        _rightSatelliteShadowRig.Update(sizeDip, sizeDip, radius);

        double iconPx = Math.Clamp(Math.Round(sizeDip * 0.42), 14.0, 19.0);
        RightSatelliteControlIcon.Width = iconPx;
        RightSatelliteControlIcon.Height = iconPx;

        double appIconPx = Math.Clamp(Math.Round(sizeDip * 0.52), 18.0, 23.0);
        LeftSatelliteDiscIcon.FontSize = appIconPx;
        LeftSatelliteAppIcon.Width = appIconPx;
        LeftSatelliteAppIcon.Height = appIconPx;
        double discHalf = (appIconPx + 6.0) / 2.0;
        _leftDiscVisual.CenterPoint = new Vector3((float)discHalf, (float)discHalf, 0f);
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
            IslandAnimationStyle.SmoothSlide => 205,
            IslandAnimationStyle.ElasticZoom => 220,
            _ => 310
        };
    }

    private void AnimateSatelliteIn(UIElement element, Visual visual, float targetX, float targetY, bool appearing, bool animate, bool fromCardMorph, int delayMs = 0)
    {
        element.Visibility = Visibility.Visible;

        if (!animate)
        {
            visual.StopAnimation("Translation");
            visual.StopAnimation(nameof(Visual.Scale));
            visual.StopAnimation(nameof(Visual.Opacity));
            visual.Properties.InsertVector3("Translation", new Vector3(targetX, targetY, 0f));
            visual.Scale = Vector3.One;
            visual.Opacity = 1f;
            return;
        }

        if (appearing)
        {
            if (fromCardMorph)
            {
                float cardSideX = targetX > 0 ? 72f : -72f;
                visual.Properties.InsertVector3("Translation", new Vector3(cardSideX, targetY + 14f, 0f));
                visual.Scale = new Vector3(1.58f, 1.58f, 1f);
                visual.Opacity = 0.15f;
            }
            else
            {
                visual.Properties.InsertVector3("Translation", new Vector3(targetX, targetY, 0f));
                visual.Scale = new Vector3(0.08f, 0.08f, 1f);
                visual.Opacity = 0f;
            }
        }

        var delay = TimeSpan.FromMilliseconds(delayMs);

        var transSpring = _compositor.CreateSpringVector3Animation();
        transSpring.DelayTime = delay;
        transSpring.FinalValue = new Vector3(targetX, targetY, 0f);
        transSpring.DampingRatio = 0.72f;
        transSpring.Period = TimeSpan.FromMilliseconds(42);

        var scaleSpring = _compositor.CreateSpringVector3Animation();
        scaleSpring.DelayTime = delay;
        scaleSpring.FinalValue = Vector3.One;
        scaleSpring.DampingRatio = fromCardMorph ? 0.72f : 0.70f;
        scaleSpring.Period = TimeSpan.FromMilliseconds(fromCardMorph ? 42 : 40);

        var opacityAnim = _compositor.CreateScalarKeyFrameAnimation();
        opacityAnim.DelayTime = delay;
        if (appearing)
        {
            opacityAnim.InsertKeyFrame(0f, 0f);
        }
        opacityAnim.InsertKeyFrame(1f, 1f, _compositor.CreateCubicBezierEasingFunction(new Vector2(0.18f, 1f), new Vector2(0.35f, 1f)));
        opacityAnim.Duration = TimeSpan.FromMilliseconds(fromCardMorph ? 200 : 170);

        visual.StartAnimation("Translation", transSpring);
        visual.StartAnimation(nameof(Visual.Scale), scaleSpring);
        visual.StartAnimation(nameof(Visual.Opacity), opacityAnim);
    }

    private void AnimateSatelliteOut(UIElement element, Visual visual, Func<bool> isStillHidden, float sideX, bool animate, bool intoCardMorph)
    {
        double topBase = GetActiveIslandTopOffsetDip();
        double satTopOffset = ReferenceEquals(element, LeftSatelliteContainer)
            ? _leftSatelliteTopOffsetDip
            : _rightSatelliteTopOffsetDip;

        float targetX = intoCardMorph
            ? (sideX > 0 ? 54f : -54f)
            : sideX;
        float targetY = intoCardMorph
            ? (float)(topBase + 18.0)
            : (float)(topBase + satTopOffset);
        Vector3 targetScale = intoCardMorph
            ? new Vector3(1.55f, 1.55f, 1f)
            : new Vector3(0.08f, 0.08f, 1f);

        if (!animate)
        {
            visual.StopAnimation("Translation");
            visual.StopAnimation(nameof(Visual.Scale));
            visual.StopAnimation(nameof(Visual.Opacity));
            visual.Properties.InsertVector3("Translation", new Vector3(targetX, targetY, 0f));
            visual.Scale = targetScale;
            visual.Opacity = 0f;
            element.Visibility = Visibility.Collapsed;
            return;
        }

        var easeOut = _compositor.CreateCubicBezierEasingFunction(new Vector2(0.4f, 0f), new Vector2(0.2f, 1f));

        var scaleAnim = _compositor.CreateVector3KeyFrameAnimation();
        scaleAnim.InsertKeyFrame(1f, targetScale, easeOut);
        scaleAnim.Duration = TimeSpan.FromMilliseconds(intoCardMorph ? 200 : 185);

        var opacityAnim = _compositor.CreateScalarKeyFrameAnimation();
        opacityAnim.InsertKeyFrame(1f, 0f, easeOut);
        opacityAnim.Duration = TimeSpan.FromMilliseconds(intoCardMorph ? 160 : 165);

        var batch = _compositor.CreateScopedBatch(CompositionBatchTypes.Animation);
        if (intoCardMorph)
        {
            var transAnim = _compositor.CreateVector3KeyFrameAnimation();
            transAnim.InsertKeyFrame(1f, new Vector3(targetX, targetY, 0f), easeOut);
            transAnim.Duration = TimeSpan.FromMilliseconds(200);
            visual.StartAnimation("Translation", transAnim);
        }
        visual.StartAnimation(nameof(Visual.Scale), scaleAnim);
        visual.StartAnimation(nameof(Visual.Opacity), opacityAnim);
        batch.End();

        batch.Completed += (_, _) =>
        {
            if (isStillHidden())
            {
                element.Visibility = Visibility.Collapsed;
            }
        };
    }

    private void UpdateDiscSpinState()
    {
        bool shouldSpin = _currentMode == IslandDisplayMode.ControlCenter &&
                          ShouldShowMediaOnPage0() &&
                          _currentMedia.IsPlaying &&
                          LeftSatelliteAppIcon.Visibility != Visibility.Visible;

        if (shouldSpin && !_isDiscSpinning)
        {
            _isDiscSpinning = true;
            var linear = _compositor.CreateLinearEasingFunction();
            var spin = _compositor.CreateScalarKeyFrameAnimation();
            spin.InsertKeyFrame(0f, 0f, linear);
            spin.InsertKeyFrame(1f, 360f, linear);
            spin.Duration = TimeSpan.FromSeconds(4.5);
            spin.IterationBehavior = AnimationIterationBehavior.Forever;
            _leftDiscVisual.StartAnimation(nameof(Visual.RotationAngleInDegrees), spin);
        }
        else if (!shouldSpin && _isDiscSpinning)
        {
            _isDiscSpinning = false;
            _leftDiscVisual.StopAnimation(nameof(Visual.RotationAngleInDegrees));
            _leftDiscVisual.RotationAngleInDegrees = 0f;
        }
    }

    private void AnimatePillDimensions(double targetWidth, double targetHeight)
    {
        ++_islandAnimSeq;
        double startW = IslandPill.ActualWidth > 1 ? IslandPill.ActualWidth : (double.IsNaN(IslandPill.Width) ? targetWidth : IslandPill.Width);
        double startH = IslandPill.ActualHeight > 1 ? IslandPill.ActualHeight : (double.IsNaN(IslandPill.Height) ? targetHeight : IslandPill.Height);
        _pillStoryboard?.Stop();
        IslandPill.Width = startW;
        IslandPill.Height = startH;

        _pillContentVisual.StopAnimation(nameof(Visual.Opacity));
        _pillContentVisual.Opacity = 1f;

        var ease = new ExponentialEase { EasingMode = EasingMode.EaseOut, Exponent = 5 };
        var duration = new Duration(TimeSpan.FromMilliseconds(340));

        var widthAnim = new DoubleAnimation
        {
            From = startW,
            To = targetWidth,
            Duration = duration,
            EasingFunction = ease,
            EnableDependentAnimation = true
        };
        var heightAnim = new DoubleAnimation
        {
            From = startH,
            To = targetHeight,
            Duration = duration,
            EasingFunction = ease,
            EnableDependentAnimation = true
        };

        var sb = new Storyboard();
        Storyboard.SetTarget(widthAnim, IslandPill);
        Storyboard.SetTargetProperty(widthAnim, "Width");
        Storyboard.SetTarget(heightAnim, IslandPill);
        Storyboard.SetTargetProperty(heightAnim, "Height");
        sb.Children.Add(widthAnim);
        sb.Children.Add(heightAnim);
        _pillStoryboard = sb;
        sb.Begin();
    }

    private void PlayPillMorphBounce(PanelExpandAnchor expandAnchor = PanelExpandAnchor.Center)
    {
        if (_currentMode == IslandDisplayMode.Hidden)
        {
            return;
        }

        _pillVisual.Scale = expandAnchor == PanelExpandAnchor.Center
            ? new Vector3(0.965f, 0.965f, 1f)
            : new Vector3(0.90f, 0.90f, 1f);
        var scaleSpring = _compositor.CreateSpringVector3Animation();
        scaleSpring.FinalValue = Vector3.One;
        scaleSpring.DampingRatio = 0.72f;
        scaleSpring.Period = TimeSpan.FromMilliseconds(42);
        _pillVisual.StartAnimation(nameof(Visual.Scale), scaleSpring);
    }

    private void AnimateShow()
    {
        int seq = ++_islandAnimSeq;
        _pillStoryboard?.Stop();
        _isMainBlurSuspended = true;
        SyncBlurOverlay();

        IslandPillContainer.Visibility = Visibility.Visible;
        IslandPillContainer.Opacity = 1.0;

        _pillVisual.StopAnimation("Translation");
        _pillVisual.StopAnimation(nameof(Visual.Scale));
        _pillVisual.StopAnimation(nameof(Visual.Opacity));
        _pillContentVisual.StopAnimation(nameof(Visual.Opacity));
        _pillContentVisual.StopAnimation(nameof(Visual.Scale));

        double topOffset = GetActiveIslandTopOffsetDip();
        bool isNotch = _settingsService.Current.AppearanceStyle == IslandAppearanceStyle.Notch;
        IslandAnimationStyle animStyle = _settingsService.Current.AnimationStyle;

        if (animStyle == IslandAnimationStyle.SmoothSlide)
        {
            IslandPill.Width = _targetPillWidth;
            IslandPill.Height = _targetPillHeight;
            UpdatePillCenterPoint(_targetPillWidth);

            _pillVisual.CenterPoint = new Vector3((float)(_targetPillWidth / 2.0), isNotch ? 0f : (float)(_targetPillHeight / 2.0), 0f);
            _pillVisual.Properties.InsertVector3("Translation", new Vector3(0f, -(float)(_targetPillHeight + 28.0), 0f));
            _pillVisual.Scale = new Vector3(0.96f, 0.96f, 1f);
            _pillVisual.Opacity = 0f;

            _pillContentVisual.CenterPoint = new Vector3((float)(_targetPillWidth / 2.0), (float)(_targetPillHeight / 2.0), 0f);
            _pillContentVisual.Scale = new Vector3(0.96f, 0.96f, 1f);
            _pillContentVisual.Opacity = 0f;

            var slideSpring = _compositor.CreateSpringVector3Animation();
            slideSpring.FinalValue = new Vector3(0f, (float)topOffset, 0f);
            slideSpring.DampingRatio = 0.78f;
            slideSpring.Period = TimeSpan.FromMilliseconds(46);

            var scaleSpring = _compositor.CreateSpringVector3Animation();
            scaleSpring.FinalValue = Vector3.One;
            scaleSpring.DampingRatio = 0.82f;
            scaleSpring.Period = TimeSpan.FromMilliseconds(42);

            var pillOpacity = _compositor.CreateScalarKeyFrameAnimation();
            pillOpacity.InsertKeyFrame(0f, 0f);
            pillOpacity.InsertKeyFrame(1f, 1f, _compositor.CreateCubicBezierEasingFunction(new Vector2(0.16f, 1f), new Vector2(0.3f, 1f)));
            pillOpacity.Duration = TimeSpan.FromMilliseconds(210);

            _pillVisual.StartAnimation("Translation", slideSpring);
            _pillVisual.StartAnimation(nameof(Visual.Scale), scaleSpring);
            _pillVisual.StartAnimation(nameof(Visual.Opacity), pillOpacity);
            AnimateShowContent(opacityDelayMs: 65, opacityDurationMs: 185, scaleDelayMs: 55, dampingRatio: 0.80f);
            _pillShadowRig.FadeIn(delayMs: 70, durationMs: 200);

            _ = ResumeMainBlurAfterDelayAsync(seq, 170);
            _ = ScheduleShowSettledAsync(seq, 240);
            return;
        }

        if (animStyle == IslandAnimationStyle.ElasticZoom)
        {
            IslandPill.Width = _targetPillWidth;
            IslandPill.Height = _targetPillHeight;

            _pillVisual.CenterPoint = new Vector3((float)(_targetPillWidth / 2.0), isNotch ? 0f : (float)(_targetPillHeight / 2.0), 0f);
            _pillVisual.Properties.InsertVector3("Translation", new Vector3(0f, (float)topOffset, 0f));
            _pillVisual.Scale = new Vector3(0.56f, 0.56f, 1f);
            _pillVisual.Opacity = 0f;

            _pillContentVisual.CenterPoint = new Vector3((float)(_targetPillWidth / 2.0), (float)(_targetPillHeight / 2.0), 0f);
            _pillContentVisual.Scale = new Vector3(0.88f, 0.88f, 1f);
            _pillContentVisual.Opacity = 0f;

            var zoomSpring = _compositor.CreateSpringVector3Animation();
            zoomSpring.FinalValue = Vector3.One;
            zoomSpring.DampingRatio = 0.68f;
            zoomSpring.Period = TimeSpan.FromMilliseconds(42);

            var pillOpacity = _compositor.CreateScalarKeyFrameAnimation();
            pillOpacity.InsertKeyFrame(0f, 0f);
            pillOpacity.InsertKeyFrame(1f, 1f, _compositor.CreateCubicBezierEasingFunction(new Vector2(0.16f, 1f), new Vector2(0.3f, 1f)));
            pillOpacity.Duration = TimeSpan.FromMilliseconds(185);

            _pillVisual.StartAnimation(nameof(Visual.Scale), zoomSpring);
            _pillVisual.StartAnimation(nameof(Visual.Opacity), pillOpacity);
            AnimateShowContent(opacityDelayMs: 75, opacityDurationMs: 180, scaleDelayMs: 65, dampingRatio: 0.74f);
            _pillShadowRig.FadeIn(delayMs: 75, durationMs: 200);

            _ = ResumeMainBlurAfterDelayAsync(seq, 175);
            _ = ScheduleShowSettledAsync(seq, 240);
            return;
        }

        IslandPill.Width = 44;
        IslandPill.Height = 44;

        _pillVisual.CenterPoint = new Vector3(22f, 22f, 0f);
        _pillVisual.Properties.InsertVector3("Translation", new Vector3(0f, -48f, 0f));
        _pillVisual.Scale = new Vector3(0.72f, 0.72f, 1f);
        _pillVisual.Opacity = 0f;

        _pillContentVisual.CenterPoint = new Vector3((float)(_targetPillWidth / 2.0), (float)(_targetPillHeight / 2.0), 0f);
        _pillContentVisual.Scale = new Vector3(0.90f, 0.90f, 1f);
        _pillContentVisual.Opacity = 0f;

        // Phase 1 (0..135ms): Orb descends smoothly from top edge to resting Y
        var orbDropSpring = _compositor.CreateSpringVector3Animation();
        orbDropSpring.FinalValue = new Vector3(0f, (float)topOffset, 0f);
        orbDropSpring.DampingRatio = 0.72f;
        orbDropSpring.Period = TimeSpan.FromMilliseconds(38);

        var orbScaleSpring = _compositor.CreateSpringVector3Animation();
        orbScaleSpring.FinalValue = Vector3.One;
        orbScaleSpring.DampingRatio = 0.76f;
        orbScaleSpring.Period = TimeSpan.FromMilliseconds(38);

        var orbOpacityAnim = _compositor.CreateScalarKeyFrameAnimation();
        orbOpacityAnim.InsertKeyFrame(0f, 0f);
        orbOpacityAnim.InsertKeyFrame(1f, 1f, _compositor.CreateCubicBezierEasingFunction(new Vector2(0.16f, 1f), new Vector2(0.3f, 1f)));
        orbOpacityAnim.Duration = TimeSpan.FromMilliseconds(120);

        _pillVisual.StartAnimation("Translation", orbDropSpring);
        _pillVisual.StartAnimation(nameof(Visual.Scale), orbScaleSpring);
        _pillVisual.StartAnimation(nameof(Visual.Opacity), orbOpacityAnim);

        _ = ResumeMainBlurAfterDelayAsync(seq, 135);

        // Phase 2 (starts at 125ms): Orb expands smoothly inside-out into full pill / notch
        var expandEase = new ExponentialEase { EasingMode = EasingMode.EaseOut, Exponent = 5 };
        var expandBegin = TimeSpan.FromMilliseconds(125);
        int durationMs = _targetPillHeight > 200 ? 370 : 320;

        var widthAnim = new DoubleAnimation
        {
            From = 44,
            To = _targetPillWidth,
            BeginTime = expandBegin,
            Duration = new Duration(TimeSpan.FromMilliseconds(durationMs)),
            EasingFunction = expandEase,
            EnableDependentAnimation = true
        };
        var heightAnim = new DoubleAnimation
        {
            From = 44,
            To = _targetPillHeight,
            BeginTime = expandBegin,
            Duration = new Duration(TimeSpan.FromMilliseconds(durationMs)),
            EasingFunction = expandEase,
            EnableDependentAnimation = true
        };

        var sb = new Storyboard();
        Storyboard.SetTarget(widthAnim, IslandPill);
        Storyboard.SetTargetProperty(widthAnim, "Width");
        Storyboard.SetTarget(heightAnim, IslandPill);
        Storyboard.SetTargetProperty(heightAnim, "Height");
        _pillStoryboard = sb;
        sb.Children.Add(widthAnim);
        sb.Children.Add(heightAnim);
        sb.Begin();

        // Fade content in smoothly right as the pill opens
        AnimateShowContent(opacityDelayMs: 155, opacityDurationMs: 210, scaleDelayMs: 150, dampingRatio: 0.75f);
        _pillShadowRig.FadeIn(delayMs: 160, durationMs: 220);

        sb.Completed += (_, _) =>
        {
            if (seq == _islandAnimSeq && _currentMode != IslandDisplayMode.Hidden && !_isClosing)
            {
                UpdatePillCenterPoint(_targetPillWidth);
                if (_currentMode == IslandDisplayMode.Media)
                {
                    UpdateTitleMarquee(forceRestart: true);
                }
            }
        };
    }

    private void AnimateShowContent(int opacityDelayMs, int opacityDurationMs, int scaleDelayMs, float dampingRatio)
    {
        var contentOpacity = _compositor.CreateScalarKeyFrameAnimation();
        contentOpacity.DelayTime = TimeSpan.FromMilliseconds(opacityDelayMs);
        contentOpacity.InsertKeyFrame(0f, 0f);
        contentOpacity.InsertKeyFrame(1f, 1f, _compositor.CreateCubicBezierEasingFunction(new Vector2(0.16f, 1f), new Vector2(0.3f, 1f)));
        contentOpacity.Duration = TimeSpan.FromMilliseconds(opacityDurationMs);

        var contentScale = _compositor.CreateSpringVector3Animation();
        contentScale.DelayTime = TimeSpan.FromMilliseconds(scaleDelayMs);
        contentScale.FinalValue = Vector3.One;
        contentScale.DampingRatio = dampingRatio;
        contentScale.Period = TimeSpan.FromMilliseconds(42);

        _pillContentVisual.StartAnimation(nameof(Visual.Opacity), contentOpacity);
        _pillContentVisual.StartAnimation(nameof(Visual.Scale), contentScale);
    }

    private void AnimateHide()
    {
        int seq = ++_islandAnimSeq;
        double startW = IslandPill.ActualWidth > 1 ? IslandPill.ActualWidth : _targetPillWidth;
        double startH = IslandPill.ActualHeight > 1 ? IslandPill.ActualHeight : _targetPillHeight;
        _pillStoryboard?.Stop();
        IslandPill.Width = startW;
        IslandPill.Height = startH;

        _pillVisual.StopAnimation("Translation");
        _pillVisual.StopAnimation(nameof(Visual.Scale));
        _pillVisual.StopAnimation(nameof(Visual.Opacity));
        _pillVisual.Scale = Vector3.One;

        IslandAnimationStyle animStyle = _settingsService.Current.AnimationStyle;
        bool isNotch = _settingsService.Current.AppearanceStyle == IslandAppearanceStyle.Notch;

        if (animStyle == IslandAnimationStyle.SmoothSlide)
        {
            _pillContentVisual.StopAnimation(nameof(Visual.Opacity));
            var contentFade = _compositor.CreateScalarKeyFrameAnimation();
            contentFade.InsertKeyFrame(1f, 0f, _compositor.CreateCubicBezierEasingFunction(new Vector2(0.4f, 0f), new Vector2(0.2f, 1f)));
            contentFade.Duration = TimeSpan.FromMilliseconds(110);
            _pillContentVisual.StartAnimation(nameof(Visual.Opacity), contentFade);

            var slideOut = _compositor.CreateVector3KeyFrameAnimation();
            slideOut.InsertKeyFrame(1f, new Vector3(0f, -(float)(startH + 28.0), 0f), _compositor.CreateCubicBezierEasingFunction(new Vector2(0.4f, 0f), new Vector2(0.85f, 0.9f)));
            slideOut.Duration = TimeSpan.FromMilliseconds(220);

            var fadeOut = _compositor.CreateScalarKeyFrameAnimation();
            fadeOut.DelayTime = TimeSpan.FromMilliseconds(45);
            fadeOut.InsertKeyFrame(1f, 0f, _compositor.CreateCubicBezierEasingFunction(new Vector2(0.4f, 0f), new Vector2(1f, 1f)));
            fadeOut.Duration = TimeSpan.FromMilliseconds(175);

            var slideBatch = _compositor.CreateScopedBatch(CompositionBatchTypes.Animation);
            _pillVisual.StartAnimation("Translation", slideOut);
            _pillVisual.StartAnimation(nameof(Visual.Opacity), fadeOut);
            slideBatch.End();
            _isMainBlurSuspended = true;
            _pillShadowRig.FadeOut(durationMs: 90);
            SyncBlurOverlay();

            slideBatch.Completed += (_, _) => FinalizeHideAfterBatch(seq);
            return;
        }

        if (animStyle == IslandAnimationStyle.ElasticZoom)
        {
            _pillVisual.CenterPoint = new Vector3((float)(startW / 2.0), isNotch ? 0f : (float)(startH / 2.0), 0f);
            _pillContentVisual.StopAnimation(nameof(Visual.Opacity));
            var contentFade = _compositor.CreateScalarKeyFrameAnimation();
            contentFade.InsertKeyFrame(1f, 0f, _compositor.CreateCubicBezierEasingFunction(new Vector2(0.4f, 0f), new Vector2(0.2f, 1f)));
            contentFade.Duration = TimeSpan.FromMilliseconds(95);
            _pillContentVisual.StartAnimation(nameof(Visual.Opacity), contentFade);

            var easeOut = _compositor.CreateCubicBezierEasingFunction(new Vector2(0.4f, 0f), new Vector2(0.2f, 1f));
            var zoomOut = _compositor.CreateVector3KeyFrameAnimation();
            zoomOut.InsertKeyFrame(1f, new Vector3(0.56f, 0.56f, 1f), easeOut);
            zoomOut.Duration = TimeSpan.FromMilliseconds(210);

            var fadeOut = _compositor.CreateScalarKeyFrameAnimation();
            fadeOut.DelayTime = TimeSpan.FromMilliseconds(35);
            fadeOut.InsertKeyFrame(1f, 0f, easeOut);
            fadeOut.Duration = TimeSpan.FromMilliseconds(175);

            var zoomBatch = _compositor.CreateScopedBatch(CompositionBatchTypes.Animation);
            _pillVisual.StartAnimation(nameof(Visual.Scale), zoomOut);
            _pillVisual.StartAnimation(nameof(Visual.Opacity), fadeOut);
            zoomBatch.End();
            _isMainBlurSuspended = true;
            _pillShadowRig.FadeOut(durationMs: 85);
            SyncBlurOverlay();

            zoomBatch.Completed += (_, _) => FinalizeHideAfterBatch(seq);
            return;
        }

        // Fade inner content out cleanly (0..85ms) before width shrinks into the text
        _pillContentVisual.StopAnimation(nameof(Visual.Opacity));
        var contentFadeOut = _compositor.CreateScalarKeyFrameAnimation();
        contentFadeOut.InsertKeyFrame(1f, 0f, _compositor.CreateCubicBezierEasingFunction(new Vector2(0.4f, 0f), new Vector2(0.2f, 1f)));
        contentFadeOut.Duration = TimeSpan.FromMilliseconds(85);
        _pillContentVisual.StartAnimation(nameof(Visual.Opacity), contentFadeOut);

        // Smooth, even contraction from live rendered size into a 36x36 droplet
        int contractMs = _targetPillHeight > 200 ? 330 : 285;
        var contractEase = new QuadraticEase { EasingMode = EasingMode.EaseInOut };
        var widthAnim = new DoubleAnimation
        {
            From = startW,
            To = 36,
            Duration = new Duration(TimeSpan.FromMilliseconds(contractMs)),
            EasingFunction = contractEase,
            EnableDependentAnimation = true
        };
        var heightAnim = new DoubleAnimation
        {
            From = startH,
            To = 36,
            Duration = new Duration(TimeSpan.FromMilliseconds(contractMs)),
            EasingFunction = contractEase,
            EnableDependentAnimation = true
        };

        var sb = new Storyboard();
        Storyboard.SetTarget(widthAnim, IslandPill);
        Storyboard.SetTargetProperty(widthAnim, "Width");
        Storyboard.SetTarget(heightAnim, IslandPill);
        Storyboard.SetTargetProperty(heightAnim, "Height");
        _pillStoryboard = sb;
        sb.Children.Add(widthAnim);
        sb.Children.Add(heightAnim);
        sb.Begin();

        // Overlap upward glide as the pill nears the 36x36 droplet shape (continuous motion, zero stall)
        var easeAscend = _compositor.CreateCubicBezierEasingFunction(new Vector2(0.35f, 0f), new Vector2(0.85f, 0.9f));
        int ascendDelayMs = _targetPillHeight > 200 ? 185 : 155;

        var ascendAnim = _compositor.CreateVector3KeyFrameAnimation();
        ascendAnim.DelayTime = TimeSpan.FromMilliseconds(ascendDelayMs);
        ascendAnim.InsertKeyFrame(1f, new Vector3(0f, -54f, 0f), easeAscend);
        ascendAnim.Duration = TimeSpan.FromMilliseconds(220);

        var fadeOutAnim = _compositor.CreateScalarKeyFrameAnimation();
        fadeOutAnim.DelayTime = TimeSpan.FromMilliseconds(ascendDelayMs + 45);
        fadeOutAnim.InsertKeyFrame(1f, 0f, _compositor.CreateCubicBezierEasingFunction(new Vector2(0.4f, 0f), new Vector2(1f, 1f)));
        fadeOutAnim.Duration = TimeSpan.FromMilliseconds(175);

        var batch = _compositor.CreateScopedBatch(CompositionBatchTypes.Animation);
        _pillVisual.StartAnimation("Translation", ascendAnim);
        _pillVisual.StartAnimation(nameof(Visual.Opacity), fadeOutAnim);
        batch.End();
        _isMainBlurSuspended = true;
        _pillShadowRig.FadeOut(durationMs: 85);
        SyncBlurOverlay();

        batch.Completed += (_, _) => FinalizeHideAfterBatch(seq);
    }

    private void FinalizeHideAfterBatch(int seq)
    {
        if (seq == _islandAnimSeq && _currentMode == IslandDisplayMode.Hidden && !_isClosing)
        {
            _pillStoryboard?.Stop();
            IslandPillContainer.Visibility = Visibility.Collapsed;
            IslandPill.Width = _targetPillWidth;
            IslandPill.Height = _targetPillHeight;
            _pillVisual.Properties.InsertVector3("Translation", new Vector3(0f, (float)HiddenOffsetY, 0f));
            _pillVisual.Scale = Vector3.One;
            _pillContentVisual.Opacity = 1f;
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
            UpdatePillCenterPoint(_targetPillWidth);
            if (_currentMode == IslandDisplayMode.Media)
            {
                UpdateTitleMarquee(forceRestart: true);
                UpdateCompactTitleMarquee(forceRestart: true);
            }
        }
    }

    private void UpdateIslandVerticalOffset(bool animate)
    {
        double topOffset = GetActiveIslandTopOffsetDip();
        if (animate)
        {
            var translationSpring = _compositor.CreateSpringVector3Animation();
            translationSpring.FinalValue = new Vector3(0f, (float)topOffset, 0f);
            translationSpring.DampingRatio = 0.74f;
            translationSpring.Period = TimeSpan.FromMilliseconds(44);
            _pillVisual.StartAnimation("Translation", translationSpring);
        }
        else
        {
            _pillVisual.StopAnimation("Translation");
            _pillVisual.Properties.InsertVector3("Translation", new Vector3(0f, (float)topOffset, 0f));
        }

        SyncBlurOverlay();
        UpdateSatellites(_currentMode, _currentMode, animate: animate);
    }

    private void AnimateTopEventShow()
    {
        int seq = ++_topEventAnimSeq;
        _topEventStoryboard?.Stop();

        TopEventContainer.Visibility = Visibility.Visible;
        TopEventContainer.Opacity = 1.0;
        TopEventPill.Visibility = Visibility.Visible;
        TopEventPill.Opacity = 1.0;
        TopEventPill.IsHitTestVisible = true;
        TopEventPill.Width = 42;
        TopEventPill.Height = 42;

        _topEventPillVisual.StopAnimation("Translation");
        _topEventPillVisual.StopAnimation(nameof(Visual.Scale));
        _topEventPillVisual.StopAnimation(nameof(Visual.Opacity));
        _systemEventViewVisual.StopAnimation(nameof(Visual.Opacity));
        _systemEventViewVisual.StopAnimation(nameof(Visual.Scale));

        _topEventPillVisual.CenterPoint = new Vector3(21f, 21f, 0f);
        _topEventPillVisual.Properties.InsertVector3("Translation", new Vector3(0f, -46f, 0f));
        _topEventPillVisual.Scale = new Vector3(0.72f, 0.72f, 1f);
        _topEventPillVisual.Opacity = 0f;

        _systemEventViewVisual.CenterPoint = new Vector3((float)(SystemEventPillWidth / 2.0), (float)(SystemEventPillHeight / 2.0), 0f);
        _systemEventViewVisual.Scale = new Vector3(0.88f, 0.88f, 1f);
        _systemEventViewVisual.Opacity = 0f;

        // Phase 1 (0..145ms): Glowing orb descends smoothly from top edge to resting Y
        double targetY = GetTopEventPillYDip();
        var orbDropSpring = _compositor.CreateSpringVector3Animation();
        orbDropSpring.FinalValue = new Vector3(0f, (float)targetY, 0f);
        orbDropSpring.DampingRatio = 0.72f;
        orbDropSpring.Period = TimeSpan.FromMilliseconds(36);

        var orbScaleSpring = _compositor.CreateSpringVector3Animation();
        orbScaleSpring.FinalValue = Vector3.One;
        orbScaleSpring.DampingRatio = 0.76f;
        orbScaleSpring.Period = TimeSpan.FromMilliseconds(36);

        var orbOpacityAnim = _compositor.CreateScalarKeyFrameAnimation();
        orbOpacityAnim.InsertKeyFrame(0f, 0f);
        orbOpacityAnim.InsertKeyFrame(1f, 1f, _compositor.CreateCubicBezierEasingFunction(new Vector2(0.16f, 1f), new Vector2(0.3f, 1f)));
        orbOpacityAnim.Duration = TimeSpan.FromMilliseconds(120);

        _topEventPillVisual.StartAnimation("Translation", orbDropSpring);
        _topEventPillVisual.StartAnimation(nameof(Visual.Scale), orbScaleSpring);
        _topEventPillVisual.StartAnimation(nameof(Visual.Opacity), orbOpacityAnim);
        _isTopEventBlurSuspended = true;
        SyncBlurOverlay();
        _ = ResumeTopEventBlurAfterOrbDropAsync(seq);

        // Phase 2 (starts at 130ms): Orb expands fluidly inside-out into the full pill
        var expandEase = new ExponentialEase { EasingMode = EasingMode.EaseOut, Exponent = 5 };
        var expandBegin = TimeSpan.FromMilliseconds(130);

        var widthAnim = new DoubleAnimation
        {
            From = 42,
            To = SystemEventPillWidth,
            BeginTime = expandBegin,
            Duration = new Duration(TimeSpan.FromMilliseconds(330)),
            EasingFunction = expandEase,
            EnableDependentAnimation = true
        };
        var heightAnim = new DoubleAnimation
        {
            From = 42,
            To = SystemEventPillHeight,
            BeginTime = expandBegin,
            Duration = new Duration(TimeSpan.FromMilliseconds(290)),
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut },
            EnableDependentAnimation = true
        };

        var sb = new Storyboard();
        Storyboard.SetTarget(widthAnim, TopEventPill);
        Storyboard.SetTargetProperty(widthAnim, "Width");
        Storyboard.SetTarget(heightAnim, TopEventPill);
        Storyboard.SetTargetProperty(heightAnim, "Height");
        sb.Children.Add(widthAnim);
        sb.Children.Add(heightAnim);
        _topEventStoryboard = sb;
        sb.Begin();

        // Fade content in fluidly as the pill opens outward
        var contentOpacity = _compositor.CreateScalarKeyFrameAnimation();
        contentOpacity.DelayTime = TimeSpan.FromMilliseconds(160);
        contentOpacity.InsertKeyFrame(0f, 0f);
        contentOpacity.InsertKeyFrame(1f, 1f, _compositor.CreateCubicBezierEasingFunction(new Vector2(0.16f, 1f), new Vector2(0.3f, 1f)));
        contentOpacity.Duration = TimeSpan.FromMilliseconds(200);

        var contentScale = _compositor.CreateSpringVector3Animation();
        contentScale.DelayTime = TimeSpan.FromMilliseconds(155);
        contentScale.FinalValue = Vector3.One;
        contentScale.DampingRatio = 0.74f;
        contentScale.Period = TimeSpan.FromMilliseconds(42);

        _systemEventViewVisual.StartAnimation(nameof(Visual.Opacity), contentOpacity);
        _systemEventViewVisual.StartAnimation(nameof(Visual.Scale), contentScale);
        _topEventShadowRig.FadeIn(delayMs: 160, durationMs: 210);

        sb.Completed += (_, _) =>
        {
            if (seq == _topEventAnimSeq && _isTopEventVisible)
            {
                _topEventPillVisual.CenterPoint = new Vector3((float)(SystemEventPillWidth / 2.0), (float)(SystemEventPillHeight / 2.0), 0f);
            }
        };
    }

    private void AnimateTopEventHide()
    {
        int seq = ++_topEventAnimSeq;
        double startW = TopEventPill.ActualWidth > 1 ? TopEventPill.ActualWidth : SystemEventPillWidth;
        double startH = TopEventPill.ActualHeight > 1 ? TopEventPill.ActualHeight : SystemEventPillHeight;
        _topEventStoryboard?.Stop();
        TopEventPill.Width = startW;
        TopEventPill.Height = startH;

        TopEventPill.IsHitTestVisible = false;
        _topEventPillVisual.StopAnimation("Translation");
        _topEventPillVisual.StopAnimation(nameof(Visual.Scale));
        _topEventPillVisual.StopAnimation(nameof(Visual.Opacity));
        _topEventPillVisual.Scale = Vector3.One;

        // Fade inner content out cleanly (0..85ms) before contracting
        _systemEventViewVisual.StopAnimation(nameof(Visual.Opacity));
        var contentFadeOut = _compositor.CreateScalarKeyFrameAnimation();
        contentFadeOut.InsertKeyFrame(1f, 0f, _compositor.CreateCubicBezierEasingFunction(new Vector2(0.4f, 0f), new Vector2(0.2f, 1f)));
        contentFadeOut.Duration = TimeSpan.FromMilliseconds(85);
        _systemEventViewVisual.StartAnimation(nameof(Visual.Opacity), contentFadeOut);

        // Smooth, even contraction from live rendered size into a 36x36 droplet
        var contractEase = new QuadraticEase { EasingMode = EasingMode.EaseInOut };
        var widthAnim = new DoubleAnimation
        {
            From = startW,
            To = 36,
            Duration = new Duration(TimeSpan.FromMilliseconds(285)),
            EasingFunction = contractEase,
            EnableDependentAnimation = true
        };
        var heightAnim = new DoubleAnimation
        {
            From = startH,
            To = 36,
            Duration = new Duration(TimeSpan.FromMilliseconds(285)),
            EasingFunction = contractEase,
            EnableDependentAnimation = true
        };

        var sb = new Storyboard();
        Storyboard.SetTarget(widthAnim, TopEventPill);
        Storyboard.SetTargetProperty(widthAnim, "Width");
        Storyboard.SetTarget(heightAnim, TopEventPill);
        Storyboard.SetTargetProperty(heightAnim, "Height");
        _topEventStoryboard = sb;
        sb.Children.Add(widthAnim);
        sb.Children.Add(heightAnim);
        sb.Begin();

        // Smooth overlapping upward glide as it nears the 36x36 droplet
        var easeAscend = _compositor.CreateCubicBezierEasingFunction(new Vector2(0.35f, 0f), new Vector2(0.85f, 0.9f));
        var ascendAnim = _compositor.CreateVector3KeyFrameAnimation();
        ascendAnim.DelayTime = TimeSpan.FromMilliseconds(155);
        ascendAnim.InsertKeyFrame(1f, new Vector3(0f, -54f, 0f), easeAscend);
        ascendAnim.Duration = TimeSpan.FromMilliseconds(220);

        var fadeOutAnim = _compositor.CreateScalarKeyFrameAnimation();
        fadeOutAnim.DelayTime = TimeSpan.FromMilliseconds(200);
        fadeOutAnim.InsertKeyFrame(1f, 0f, _compositor.CreateCubicBezierEasingFunction(new Vector2(0.4f, 0f), new Vector2(1f, 1f)));
        fadeOutAnim.Duration = TimeSpan.FromMilliseconds(175);

        var batch = _compositor.CreateScopedBatch(CompositionBatchTypes.Animation);
        _topEventPillVisual.StartAnimation("Translation", ascendAnim);
        _topEventPillVisual.StartAnimation(nameof(Visual.Opacity), fadeOutAnim);
        batch.End();
        _isTopEventBlurSuspended = true;
        _topEventShadowRig.FadeOut(durationMs: 85);
        SyncBlurOverlay();

        batch.Completed += (_, _) =>
        {
            if (seq == _topEventAnimSeq && !_isTopEventVisible && !_isClosing)
            {
                _topEventStoryboard?.Stop();
                _topEventPillVisual.Properties.InsertVector3("Translation", new Vector3(0f, (float)HiddenOffsetY, 0f));
                TopEventPill.Width = SystemEventPillWidth;
                TopEventPill.Height = SystemEventPillHeight;
                TopEventContainer.Visibility = Visibility.Collapsed;
                _isTopEventBlurSuspended = false;
                SyncBlurOverlay();
            }
        };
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
        double targetY = GetTopEventPillYDip();
        if (animate)
        {
            var translationSpring = _compositor.CreateSpringVector3Animation();
            translationSpring.FinalValue = new Vector3(0f, (float)targetY, 0f);
            translationSpring.DampingRatio = 0.74f;
            translationSpring.Period = TimeSpan.FromMilliseconds(42);
            _topEventPillVisual.StartAnimation("Translation", translationSpring);
        }
        else
        {
            _topEventPillVisual.StopAnimation("Translation");
            _topEventPillVisual.Properties.InsertVector3("Translation", new Vector3(0f, (float)targetY, 0f));
        }

        SyncBlurOverlay();
    }

    private void UpdatePillCenterPoint(double width, PanelExpandAnchor anchor = PanelExpandAnchor.Center)
    {
        float x = anchor switch
        {
            PanelExpandAnchor.Left => 0f,
            PanelExpandAnchor.Right => (float)width,
            _ => (float)(width / 2.0)
        };
        _pillVisual.CenterPoint = new Vector3(x, 0f, 0f);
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

        double w = IslandPill.ActualWidth > 1 ? IslandPill.ActualWidth : _targetPillWidth;
        double h = IslandPill.ActualHeight > 1 ? IslandPill.ActualHeight : _targetPillHeight;
        _pillShadowRig.Update(w, h, bottomRadius, isNotch);
        SyncBlurOverlay();
    }

    private void OnIslandPillSizeChanged(object sender, SizeChangedEventArgs e)
    {
        bool isNotch = _settingsService.Current.AppearanceStyle == IslandAppearanceStyle.Notch;
        _pillShadowRig.Update(e.NewSize.Width, e.NewSize.Height, _currentCornerRadius, isNotch);
        SyncBlurOverlay();
    }

    private void OnTopEventPillSizeChanged(object sender, SizeChangedEventArgs e)
    {
        double radius = Math.Min(e.NewSize.Width, e.NewSize.Height) / 2.0;
        _topEventShadowRig.Update(e.NewSize.Width, e.NewSize.Height, radius);
        SyncBlurOverlay();
    }

    private void ApplyAppearanceSettings(bool animatePosition)
    {
        var s = _settingsService.Current;
        _blurOverlay.SetBlurIntensity(s.BlurIntensityPercent);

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
                UpdatePillCenterPoint(nextW);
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
        bool isMediaClosing = _currentMode == IslandDisplayMode.Hidden && MediaView.Visibility == Visibility.Visible;
        bool isMediaAdaptive = (_currentMode == IslandDisplayMode.Media || isMediaClosing || useMediaThemeEverywhere) && _mediaPalette is not null;

        // Live desktop blur applies to all non-adaptive modes (Clock, Timer, Weather, Notification, and uncolored Media)
        SyncBlurOverlay();

        if (isMediaAdaptive && _mediaPalette is { } pal)
        {
            Color mediaBaseDark = Color.FromArgb(glassAlpha, 9, 9, 12);
            Color topTint = BlendColor(mediaBaseDark, pal.TintColor, 0.62, glassAlpha);
            Color bottomTint = BlendColor(mediaBaseDark, pal.SecondaryTintColor, 0.44, glassAlpha);

            var gradient = new LinearGradientBrush
            {
                StartPoint = new Windows.Foundation.Point(0, 0),
                EndPoint = new Windows.Foundation.Point(1, 1)
            };
            gradient.GradientStops.Add(new GradientStop { Color = topTint, Offset = 0.0 });
            gradient.GradientStops.Add(new GradientStop { Color = bottomTint, Offset = 1.0 });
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

            PlayPauseButton.ClearValue(Control.BackgroundProperty);
            CompactPlayPauseButton.ClearValue(Control.BackgroundProperty);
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
            if (ControlCenterView.Resources.TryGetValue(key, out object? obj) && obj is SolidColorBrush brush)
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

        // Multicolor (padrão)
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
            Color pillBorderColor;
            if (_currentMode == IslandDisplayMode.Media && _mediaPalette is { } pal)
            {
                pillBorderColor = Color.FromArgb(borderAlpha, pal.AccentColor.R, pal.AccentColor.G, pal.AccentColor.B);
            }
            else
            {
                pillBorderColor = Color.FromArgb(borderAlpha, 0xFF, 0xFF, 0xFF);
            }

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

        float shadowOpacity = s.ShowShadow
            ? (float)Math.Clamp(s.ShadowOpacityPercent / 100.0, 0.1, 1.0)
            : 0f;
        _pillShadowRig.SetTargetOpacity(shadowOpacity);
        _topEventShadowRig.SetTargetOpacity(shadowOpacity);
        _leftSatelliteShadowRig.SetTargetOpacity(shadowOpacity);
        _rightSatelliteShadowRig.SetTargetOpacity(shadowOpacity);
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
        ToolTipService.SetToolTip(WeatherSummaryPanel, tooltip);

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

    private static string FormatCompactSpan(TimeSpan span)
    {
        if (span.TotalHours >= 1.0)
        {
            return $"{(int)span.TotalHours:D2}:{span.Minutes:D2}:{span.Seconds:D2}";
        }
        return $"{span.Minutes:D2}:{span.Seconds:D2}";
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
            SystemEventBatteryBox.Visibility = Visibility.Visible;
            SystemEventBadgePill.Visibility = Visibility.Collapsed;
            SystemEventBatteryFill.Background = fgBrush;
            SystemEventBatteryPctText.Foreground = fgBrush;
            SystemEventBatteryPctText.Text = $"{pct}%";
        }
        else if (!string.IsNullOrEmpty(alert.BadgeText))
        {
            SystemEventBatteryBox.Visibility = Visibility.Collapsed;
            SystemEventBadgePill.Visibility = Visibility.Visible;
            SystemEventBadgePill.Background = bgBrush;
            SystemEventBadgePill.BorderBrush = borderBrush;
            SystemEventBadgeText.Foreground = fgBrush;
            SystemEventBadgeText.Text = alert.BadgeText;
        }
        else
        {
            SystemEventBatteryBox.Visibility = Visibility.Collapsed;
            SystemEventBadgePill.Visibility = Visibility.Collapsed;
        }
    }

    private void PlaySystemEventAnimations(SystemEventAlert alert, bool delayForOrbDrop)
    {
        int delayMs = delayForOrbDrop ? 160 : 0;

        // Elastic pop on the icon badge
        _systemEventIconBadgeVisual.StopAnimation(nameof(Visual.Scale));
        _systemEventIconBadgeVisual.Scale = new Vector3(0.45f, 0.45f, 1f);
        var badgeSpring = _compositor.CreateSpringVector3Animation();
        badgeSpring.DelayTime = TimeSpan.FromMilliseconds(delayMs);
        badgeSpring.FinalValue = Vector3.One;
        badgeSpring.DampingRatio = 0.56f;
        badgeSpring.Period = TimeSpan.FromMilliseconds(46);
        _systemEventIconBadgeVisual.StartAnimation(nameof(Visual.Scale), badgeSpring);

        // Smooth battery bar fill animation if battery percent is present
        if (alert.BatteryPercent is int pct)
        {
            float targetScaleX = Math.Clamp(pct / 100f, 0.06f, 1f);
            _systemEventBatteryFillVisual.StopAnimation(nameof(Visual.Scale));
            _systemEventBatteryFillVisual.Scale = new Vector3(0.05f, 1f, 1f);

            var fillAnim = _compositor.CreateVector3KeyFrameAnimation();
            fillAnim.DelayTime = TimeSpan.FromMilliseconds(delayMs);
            fillAnim.InsertKeyFrame(
                1f,
                new Vector3(targetScaleX, 1f, 1f),
                _compositor.CreateCubicBezierEasingFunction(new Vector2(0.16f, 1f), new Vector2(0.3f, 1f)));
            fillAnim.Duration = TimeSpan.FromMilliseconds(520);
            _systemEventBatteryFillVisual.StartAnimation(nameof(Visual.Scale), fillAnim);
        }
    }

    private void OnTopEventPillPointerPressed(object sender, PointerRoutedEventArgs e)
    {
        DismissTopSystemEvent();
    }

    // Gesture & pointer interactions on IslandPill

    private void OnPillPointerPressed(object sender, PointerRoutedEventArgs e)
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
            e.OriginalSource is DependencyObject src &&
            (IsDescendantOf(src, ControlVolumeSlider) || IsDescendantOf(src, ControlBrightnessSlider)))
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
        _trackedPointerId = e.Pointer.PointerId;
        _pointerPressPoint = point.Position;
    }

    private void OnPillPointerMoved(object sender, PointerRoutedEventArgs e)
    {
        if (!_isPointerTracking || e.Pointer.PointerId != _trackedPointerId)
        {
            return;
        }

        var current = e.GetCurrentPoint(IslandPill).Position;
        double dx = current.X - _pointerPressPoint.X;
        double dy = current.Y - _pointerPressPoint.Y;

        if (!_isDraggingHorizontally && Math.Abs(dx) > 12 && Math.Abs(dx) > Math.Abs(dy) * 1.2)
        {
            _isDraggingHorizontally = true;
            IslandPill.CapturePointer(e.Pointer);
        }

        if (_isDraggingHorizontally && !_swipeTriggeredDuringDrag)
        {
            if (_currentActivePanel is not null)
            {
                var visual = ElementCompositionPreview.GetElementVisual(_currentActivePanel);
                float dampened = Math.Clamp((float)(dx * 0.28), -18f, 18f);
                visual.Properties.InsertVector3("Translation", new Vector3(dampened, 0f, 0f));
            }

            if (Math.Abs(dx) >= 36)
            {
                _swipeTriggeredDuringDrag = true;
                ReleasePointerTracking();
                HandleHorizontalSwipe(dx);
            }
        }
    }

    private void OnPillPointerReleased(object sender, PointerRoutedEventArgs e)
    {
        if (!_isPointerTracking || e.Pointer.PointerId != _trackedPointerId)
        {
            return;
        }

        var releasePos = e.GetCurrentPoint(IslandPill).Position;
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
            var visual = ElementCompositionPreview.GetElementVisual(_currentActivePanel);
            var snapBack = _compositor.CreateSpringVector3Animation();
            snapBack.FinalValue = Vector3.Zero;
            snapBack.DampingRatio = 0.75f;
            snapBack.Period = TimeSpan.FromMilliseconds(36);
            visual.StartAnimation("Translation", snapBack);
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
                FrameworkElement coverTarget = _isMediaExpanded ? ExpandedAlbumArtBox : CompactAlbumArtBox;
                if (IsPointInsideElement(releasePos, coverTarget))
                {
                    PlayCoverOpenFeedbackAnimation(coverTarget);
                    _ = _mediaService.ActivateSourceAppAsync();
                    return;
                }

                if (!_isMediaExpanded || !IsPointInsideElement(releasePos, MediaProgressTrack))
                {
                    SetMediaExpanded(!_isMediaExpanded);
                }
            }
        }
    }

    private void PlayCoverOpenFeedbackAnimation(FrameworkElement coverTarget)
    {
        var visual = ElementCompositionPreview.GetElementVisual(coverTarget);
        float w = (float)(coverTarget.ActualWidth > 1 ? coverTarget.ActualWidth : 36);
        float h = (float)(coverTarget.ActualHeight > 1 ? coverTarget.ActualHeight : 36);
        visual.CenterPoint = new Vector3(w / 2f, h / 2f, 0f);
        visual.StopAnimation(nameof(Visual.Scale));
        visual.Scale = new Vector3(0.86f, 0.86f, 1f);

        var spring = _compositor.CreateSpringVector3Animation();
        spring.FinalValue = Vector3.One;
        spring.DampingRatio = 0.62f;
        spring.Period = TimeSpan.FromMilliseconds(36);
        visual.StartAnimation(nameof(Visual.Scale), spring);
    }

    private bool IsPointInsideElement(Windows.Foundation.Point pillPoint, FrameworkElement element)
    {
        try
        {
            var transform = element.TransformToVisual(IslandPill);
            var bounds = transform.TransformBounds(
                new Windows.Foundation.Rect(0, 0, element.ActualWidth, element.ActualHeight));
            return pillPoint.X >= bounds.Left - 8 &&
                   pillPoint.X <= bounds.Right + 12 &&
                   pillPoint.Y >= bounds.Top - 8 &&
                   pillPoint.Y <= bounds.Bottom + 8;
        }
        catch
        {
            return false;
        }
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
            SetControlCenterPage(_controlCenterPage == 0 ? 1 : 0);
            return;
        }

        if (_currentMode == IslandDisplayMode.Weather)
        {
            _isWeatherPageOpen = false;
            _isWeatherEditingLocation = false;
            _pendingSlideFromLeft = swipedRight;
            EvaluateDisplayMode();
            return;
        }

        if (_currentMode == IslandDisplayMode.ControlCenter)
        {
            _isControlCenterOpen = false;
            _pendingSlideFromLeft = swipedRight;
            EvaluateDisplayMode();
            return;
        }
    }

    private void OnPillPointerCaptureLost(object sender, PointerRoutedEventArgs e)
    {
        if (_isPointerTracking)
        {
            ReleasePointerTracking();
            if (_currentActivePanel is not null)
            {
                var visual = ElementCompositionPreview.GetElementVisual(_currentActivePanel);
                visual.Properties.InsertVector3("Translation", Vector3.Zero);
            }
        }
    }

    private void ReleasePointerTracking()
    {
        _isPointerTracking = false;
        _isDraggingHorizontally = false;
        _swipeTriggeredDuringDrag = false;
        IslandPill.ReleasePointerCaptures();
    }

    private void OnPillPointerWheelChanged(object sender, PointerRoutedEventArgs e)
    {
        if (_currentMode != IslandDisplayMode.ControlCenter)
        {
            return;
        }

        var props = e.GetCurrentPoint(IslandPill).Properties;

        if ((DateTime.UtcNow - _lastWheelPageSwitchUtc) < TimeSpan.FromMilliseconds(220))
        {
            return;
        }

        int delta = props.MouseWheelDelta;
        if (Math.Abs(delta) < 20)
        {
            return;
        }

        _lastWheelPageSwitchUtc = DateTime.UtcNow;

        bool goNext = props.IsHorizontalMouseWheel ? delta > 0 : delta < 0;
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

    private void OnLeftSatelliteClick(object sender, RoutedEventArgs e)
    {
        if (_currentMode == IslandDisplayMode.ControlCenter)
        {
            _isControlCenterOpen = false;
            _pendingSlideFromLeft = true;
            EvaluateDisplayMode();
        }
    }

    private void OnRightSatelliteClick(object sender, RoutedEventArgs e)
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
        DispatcherQueue.TryEnqueue(() =>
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

    private void OnWeatherEditLocationClick(object sender, RoutedEventArgs e)
    {
        _isWeatherEditingLocation = true;
        HidePillWeatherSuggestions(resizePill: false);
        SyncWeatherViewUi();
        ResizeWeatherPillHeight(animate: true);
    }

    private void OnWeatherCloseClick(object sender, RoutedEventArgs e)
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
            _pendingSlideFromLeft = true;
        }
        else
        {
            _pendingSlideFromLeft = true;
        }
        EvaluateDisplayMode();
    }

    private static bool IsDescendantOf(DependencyObject node, DependencyObject target)
    {
        DependencyObject? cur = node;
        while (cur is not null)
        {
            if (ReferenceEquals(cur, target))
            {
                return true;
            }
            cur = VisualTreeHelper.GetParent(cur);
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
        int firstDow = (int)monthStart.DayOfWeek; // 0 = Sunday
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
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
                Padding = new Thickness(6, 0, 6, 0),
                Background = isToday
                    ? todayBg
                    : new SolidColorBrush(Color.FromArgb(0x00, 0x00, 0x00, 0x00))
            };

            var tb = new TextBlock
            {
                Text = day.ToString(CultureInfo.InvariantCulture),
                FontSize = 12,
                FontFamily = (FontFamily)Application.Current.Resources["PoppinsRegular"],
                FontWeight = isToday ? Microsoft.UI.Text.FontWeights.SemiBold : Microsoft.UI.Text.FontWeights.Medium,
                Foreground = isToday ? todayFg : (isWeekend ? weekendFg : weekdayFg),
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center
            };

            cell.Child = tb;
            Grid.SetRow(cell, row);
            Grid.SetColumn(cell, col);
            CalendarDaysGrid.Children.Add(cell);
        }
    }

    private void OnCalendarPrevMonthClick(object sender, RoutedEventArgs e)
    {
        _displayedCalendarMonth = _displayedCalendarMonth.AddMonths(-1);
        SyncCalendarViewUi();
        ResizeCalendarPillHeight();
    }

    private void OnCalendarNextMonthClick(object sender, RoutedEventArgs e)
    {
        _displayedCalendarMonth = _displayedCalendarMonth.AddMonths(1);
        SyncCalendarViewUi();
        ResizeCalendarPillHeight();
    }

    private void OnCalendarResetMonthClick(object sender, RoutedEventArgs e)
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

        ComputeModePillDimensions(IslandDisplayMode.Calendar, out double w, out double h, out double r);
        _targetPillWidth = w;
        _targetPillHeight = h;
        _currentCornerRadius = r;
        ApplyPillCornerRadius(r);
        AnimatePillDimensions(w, h);
    }

    private void OnCalendarCloseClick(object sender, RoutedEventArgs e)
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
            _pendingSlideFromLeft = true;
        }
        EvaluateDisplayMode();
    }

    private void OnControlHeaderClockClick(object sender, RoutedEventArgs e)
    {
        _calendarOpenedFromControlCenter = true;
        _weatherOpenedFromControlCenter = false;
        _isControlCenterOpen = false;
        _isCalendarPageOpen = true;
        _isWeatherPageOpen = false;
        _displayedCalendarMonth = new DateTime(DateTime.Today.Year, DateTime.Today.Month, 1);
        _pendingSlideFromLeft = true;
        EvaluateDisplayMode();
    }

    private void OnControlHeaderWeatherClick(object sender, RoutedEventArgs e)
    {
        _weatherOpenedFromControlCenter = true;
        _calendarOpenedFromControlCenter = false;
        _isControlCenterOpen = false;
        _isWeatherPageOpen = true;
        _isCalendarPageOpen = false;
        _isWeatherEditingLocation = false;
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
        Visibility labelVis = _settingsService.Current.HideControlShortcutLabels
            ? Visibility.Collapsed
            : Visibility.Visible;

        foreach (TextBlock lbl in new[]
        {
            CtrlLabel1, CtrlLabel2, CtrlLabel3, CtrlLabel4, CtrlLabel5, CtrlLabel6,
            CtrlLabel7, CtrlLabel8, CtrlLabel9, CtrlLabel10, CtrlLabel11, CtrlLabel12
        })
        {
            lbl.Visibility = labelVis;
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

        if (!animate || prevPage == _controlCenterPage)
        {
            ++_controlPageAnimSeq;
            foreach (UIElement pg in new UIElement[] { ControlShortcutsPage1, ControlShortcutsPage2 })
            {
                var v = ElementCompositionPreview.GetElementVisual(pg);
                v.StopAnimation("Translation");
                v.StopAnimation(nameof(Visual.Opacity));
                v.Properties.InsertVector3("Translation", Vector3.Zero);
                v.Opacity = 1f;
            }
            ControlShortcutsPage1.Visibility = _controlCenterPage == 0 ? Visibility.Visible : Visibility.Collapsed;
            ControlShortcutsPage2.Visibility = _controlCenterPage == 1 ? Visibility.Visible : Visibility.Collapsed;
            return;
        }

        int seq = ++_controlPageAnimSeq;
        bool forward = _controlCenterPage > prevPage;
        UIElement outgoing = prevPage == 0 ? ControlShortcutsPage1 : ControlShortcutsPage2;
        UIElement incoming = _controlCenterPage == 0 ? ControlShortcutsPage1 : ControlShortcutsPage2;

        float outOffset = forward ? -34f : 34f;
        float inOffset = forward ? 40f : -40f;

        var outVisual = ElementCompositionPreview.GetElementVisual(outgoing);
        var inVisual = ElementCompositionPreview.GetElementVisual(incoming);

        outVisual.StopAnimation("Translation");
        outVisual.StopAnimation(nameof(Visual.Opacity));
        var easeOut = _compositor.CreateCubicBezierEasingFunction(new Vector2(0.4f, 0f), new Vector2(0.2f, 1f));
        var outSlide = _compositor.CreateVector3KeyFrameAnimation();
        outSlide.InsertKeyFrame(1f, new Vector3(outOffset, 0f, 0f), easeOut);
        outSlide.Duration = TimeSpan.FromMilliseconds(140);

        var outOpacity = _compositor.CreateScalarKeyFrameAnimation();
        outOpacity.InsertKeyFrame(1f, 0f, easeOut);
        outOpacity.Duration = TimeSpan.FromMilliseconds(120);

        var batch = _compositor.CreateScopedBatch(CompositionBatchTypes.Animation);
        outVisual.StartAnimation("Translation", outSlide);
        outVisual.StartAnimation(nameof(Visual.Opacity), outOpacity);
        batch.End();

        batch.Completed += (_, _) =>
        {
            if (seq == _controlPageAnimSeq)
            {
                outgoing.Visibility = Visibility.Collapsed;
                outVisual.Properties.InsertVector3("Translation", Vector3.Zero);
                outVisual.Opacity = 1f;
            }
        };

        incoming.Opacity = 1.0;
        incoming.Visibility = Visibility.Visible;
        inVisual.StopAnimation("Translation");
        inVisual.StopAnimation(nameof(Visual.Opacity));
        inVisual.Properties.InsertVector3("Translation", new Vector3(inOffset, 0f, 0f));
        inVisual.Opacity = 0f;

        var inSlideSpring = _compositor.CreateSpringVector3Animation();
        inSlideSpring.FinalValue = Vector3.Zero;
        inSlideSpring.DampingRatio = 0.78f;
        inSlideSpring.Period = TimeSpan.FromMilliseconds(36);

        var inOpacity = _compositor.CreateScalarKeyFrameAnimation();
        inOpacity.InsertKeyFrame(1f, 1f, _compositor.CreateCubicBezierEasingFunction(new Vector2(0.16f, 1f), new Vector2(0.3f, 1f)));
        inOpacity.Duration = TimeSpan.FromMilliseconds(190);

        inVisual.StartAnimation("Translation", inSlideSpring);
        inVisual.StartAnimation(nameof(Visual.Opacity), inOpacity);
    }

    private void UpdateVoiceRecorderUi()
    {
        bool rec = _voiceRecorderService.IsRecording;
        ControlRecorderStatusBadge.Visibility = rec ? Visibility.Visible : Visibility.Collapsed;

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

    private void OnControlVolumeSliderChanged(object sender, Microsoft.UI.Xaml.Controls.Primitives.RangeBaseValueChangedEventArgs e)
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

    private void OnControlBrightnessSliderChanged(object sender, Microsoft.UI.Xaml.Controls.Primitives.RangeBaseValueChangedEventArgs e)
    {
        if (_isSyncingControlSliders || ControlBrightnessPctText is null)
        {
            return;
        }

        int pct = Math.Clamp((int)Math.Round(e.NewValue), 0, 100);
        ControlBrightnessPctText.Text = $"{pct}%";
        _controlCenterService.SetBrightnessDebounced(_hwnd, pct);
    }

    private void OnControlMuteClick(object sender, RoutedEventArgs e)
    {
        if (_controlCenterService.TryToggleMute(out bool muted))
        {
            int vol = (int)Math.Round(ControlVolumeSlider.Value);
            ControlVolumeGlyph.Text = (muted || vol == 0) ? "\uE74F" : "\uE767";
        }
    }

    private void OnControlPagePrevClick(object sender, RoutedEventArgs e) => SetControlCenterPage(0, animate: true);
    private void OnControlPageNextClick(object sender, RoutedEventArgs e) => SetControlCenterPage(1, animate: true);

    private void OnControlCenterCloseClick(object sender, RoutedEventArgs e)
    {
        _isControlCenterOpen = false;
        EvaluateDisplayMode();
    }

    private async void OnCtrlClipboardClick(object sender, RoutedEventArgs e)
    {
        _isControlCenterOpen = false;
        _isManualToggleVisible = false;
        EvaluateDisplayMode();
        await Task.Delay(160);
        ControlCenterService.TriggerClipboardHistory();
    }

    private void OnCtrlClockAppClick(object sender, RoutedEventArgs e)
    {
        _isControlCenterOpen = false;
        EvaluateDisplayMode();
        try { Process.Start(new ProcessStartInfo("ms-clock:") { UseShellExecute = true }); } catch { }
    }

    private void OnCtrlCalculatorClick(object sender, RoutedEventArgs e)
    {
        _isControlCenterOpen = false;
        EvaluateDisplayMode();
        try { Process.Start(new ProcessStartInfo("calc.exe") { UseShellExecute = true }); } catch { }
    }

    private async void OnCtrlPrintClick(object sender, RoutedEventArgs e)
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

    private void OnCtrlVoiceClick(object sender, RoutedEventArgs e)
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

    private void OnCtrlLockClick(object sender, RoutedEventArgs e)
    {
        _isControlCenterOpen = false;
        EvaluateDisplayMode();
        ControlCenterService.LockScreen();
    }

    private void OnCtrlDndClick(object sender, RoutedEventArgs e)
    {
        _settingsService.Update(s => s.ShowNotifications = !s.ShowNotifications);
        UpdateDndButtonUi();
    }

    private async void OnCtrlWifiClick(object sender, RoutedEventArgs e)
    {
        try { await Windows.System.Launcher.LaunchUriAsync(new Uri("ms-settings:network-wifi")); } catch { }
    }

    private async void OnCtrlBluetoothClick(object sender, RoutedEventArgs e)
    {
        try { await Windows.System.Launcher.LaunchUriAsync(new Uri("ms-settings:bluetooth")); } catch { }
    }

    private async void OnCtrlAudioOutputClick(object sender, RoutedEventArgs e)
    {
        try { await Windows.System.Launcher.LaunchUriAsync(new Uri("ms-settings:sound")); } catch { }
    }

    private void OnCtrlRecordingsFolderClick(object sender, RoutedEventArgs e)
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

    private void OnCtrlSettingsClick(object sender, RoutedEventArgs e)
    {
        _isControlCenterOpen = false;
        EvaluateDisplayMode();
        OpenSettingsWindow();
    }

    private void SyncWeatherViewUi()
    {
        bool hasData = _weatherService.CurrentWeather.HasData;
        bool showSearch = !hasData || _isWeatherEditingLocation;

        WeatherDetailsPanel.Visibility = showSearch ? Visibility.Collapsed : Visibility.Visible;
        WeatherSearchPanel.Visibility = showSearch ? Visibility.Visible : Visibility.Collapsed;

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

    private void OnPillWeatherBoxPointerEntered(object sender, PointerRoutedEventArgs e)
    {
        _isWeatherBoxHovered = true;
        SyncWindowActivationStyle();
    }

    private void OnPillWeatherBoxPointerExited(object sender, PointerRoutedEventArgs e)
    {
        _isWeatherBoxHovered = false;
        SyncWindowActivationStyle();
    }

    private void OnPillWeatherBoxGotFocus(object sender, RoutedEventArgs e)
    {
        _isWeatherBoxFocused = true;
        SyncWindowActivationStyle();
        NativeMethods.SetForegroundWindow(_hwnd);
    }

    private void OnPillWeatherBoxLostFocus(object sender, RoutedEventArgs e)
    {
        _isWeatherBoxFocused = false;
        SyncWindowActivationStyle();
        EvaluateDisplayMode();
    }

    private void OnPillWeatherBoxTextChanged(object sender, TextChangedEventArgs e)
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
            PillWeatherSuggestionsCard.Visibility = Visibility.Collapsed;
            ResizeWeatherPillHeight(animate: true);
            return;
        }

        var font = Application.Current.Resources["PoppinsRegular"] as FontFamily;
        foreach (var suggestion in suggestions)
        {
            var btn = WeatherLocationUiHelper.CreateSuggestionButton(
                suggestion,
                font,
                s => _ = SelectPillWeatherSuggestionAsync(s));
            PillWeatherSuggestionsList.Children.Add(btn);
        }

        PillWeatherSuggestionsCard.Visibility = Visibility.Visible;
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
        PillWeatherSuggestionsCard.Visibility = Visibility.Collapsed;
        _weatherSuggestionCount = 0;
        if (resizePill)
        {
            ResizeWeatherPillHeight(animate: true);
        }
    }

    private void OnPillWeatherBoxKeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key == Windows.System.VirtualKey.Enter)
        {
            e.Handled = true;
            SavePillWeatherLocation();
        }
        else if (e.Key == Windows.System.VirtualKey.Escape)
        {
            e.Handled = true;
            OnWeatherCloseClick(sender, e);
        }
    }

    private void OnPillWeatherSaveClick(object sender, RoutedEventArgs e)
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
        EqualizerBars.Visibility = media.IsPlaying ? Visibility.Visible : Visibility.Collapsed;
        PausedIndicatorIcon.Visibility = media.IsPlaying ? Visibility.Collapsed : Visibility.Visible;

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
                AlbumArtImage.Visibility = Visibility.Visible;
                MediaFallbackIcon.Visibility = Visibility.Collapsed;
                CompactAlbumArtImage.Source = bitmap;
                CompactAlbumArtImage.Visibility = Visibility.Visible;
                CompactMediaFallbackIcon.Visibility = Visibility.Collapsed;
                ApplyMediaAdaptiveAppearance();
                return;
            }
        }

        ++_mediaArtSeq;
        _lastArtworkBytes = null;
        _mediaPalette = null;
        ApplyMediaAdaptiveAppearance();
        AlbumArtImage.Source = null;
        AlbumArtImage.Visibility = Visibility.Collapsed;
        MediaFallbackIcon.Visibility = Visibility.Visible;
        CompactAlbumArtImage.Source = null;
        CompactAlbumArtImage.Visibility = Visibility.Collapsed;
        CompactMediaFallbackIcon.Visibility = Visibility.Visible;
    }

    private async Task UpdateMediaAppIconAsync(byte[]? iconBytes)
    {
        if (iconBytes is { Length: > 0 })
        {
            if (_lastMediaAppIconBytes is not null &&
                iconBytes.AsSpan().SequenceEqual(_lastMediaAppIconBytes) &&
                LeftSatelliteAppIcon.Source is not null)
            {
                LeftSatelliteAppIcon.Visibility = Visibility.Visible;
                LeftSatelliteDiscIcon.Visibility = Visibility.Collapsed;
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
                LeftSatelliteAppIcon.Visibility = Visibility.Visible;
                LeftSatelliteDiscIcon.Visibility = Visibility.Collapsed;
                UpdateDiscSpinState();
                return;
            }
        }

        ++_mediaAppIconSeq;
        _lastMediaAppIconBytes = null;
        LeftSatelliteAppIcon.Source = null;
        LeftSatelliteAppIcon.Visibility = Visibility.Collapsed;
        LeftSatelliteDiscIcon.Visibility = Visibility.Visible;
        UpdateDiscSpinState();
    }

    private void SyncMediaExpandedVisibility()
    {
        CompactMediaPanel.Visibility = _isMediaExpanded ? Visibility.Collapsed : Visibility.Visible;
        ExpandedMediaPanel.Visibility = _isMediaExpanded ? Visibility.Visible : Visibility.Collapsed;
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
        UpdatePillCenterPoint(targetW, PanelExpandAnchor.Center);
        AnimatePillDimensions(targetW, targetH);
        PlayPillMorphBounce(PanelExpandAnchor.Center);
        UpdateSatellites(IslandDisplayMode.Media, IslandDisplayMode.Media, animate: true);
        UpdateMediaTimelineTimerState();
        UpdateEqualizerState();
        _webcamTrigger.SetOutsideClickWatchEnabled(_currentMode == IslandDisplayMode.Media && _isMediaExpanded);

        DispatcherQueue.TryEnqueue(DispatcherQueuePriority.Low, () =>
        {
            if (expanded)
            {
                UpdateTitleMarquee(forceRestart: true);
                UpdateMediaTimelineUiAndAnimation();
            }
            else
            {
                UpdateCompactTitleMarquee(forceRestart: true);
            }
        });
    }

    private void UpdateMediaTimelineTimerState()
    {
        bool shouldTick = _currentMode == IslandDisplayMode.Media &&
                          _isMediaExpanded &&
                          _currentMedia.HasTimeline;
        if (shouldTick)
        {
            if (!_mediaTimelineTimer.IsRunning)
            {
                _mediaTimelineTimer.Start();
            }
        }
        else if (_mediaTimelineTimer.IsRunning)
        {
            _mediaTimelineTimer.Stop();
        _handlePreviewTimer.Stop();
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
        _mediaProgressFillVisual.StopAnimation(nameof(Visual.Scale));
        _mediaProgressFillVisual.CenterPoint = new Vector3(0f, 2.5f, 0f);
        _mediaProgressThumbVisual.StopAnimation("Translation");

        double trackWidth = MediaProgressTrack.ActualWidth > 1.0 ? MediaProgressTrack.ActualWidth : 0.0;
        float ComputeThumbX(double ratio) =>
            trackWidth > 10.0
                ? (float)Math.Clamp(ratio * trackWidth, 5.0, trackWidth - 5.0)
                : (float)(ratio * trackWidth);

        if (!_currentMedia.HasTimeline)
        {
            _mediaProgressFillVisual.Scale = new Vector3(0f, 1f, 1f);
            _mediaProgressThumbVisual.Properties.InsertVector3("Translation", Vector3.Zero);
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
        _mediaProgressFillVisual.Scale = new Vector3((float)progress, 1f, 1f);
        float startThumbX = ComputeThumbX(progress);
        _mediaProgressThumbVisual.Properties.InsertVector3("Translation", new Vector3(startThumbX, 0f, 0f));

        if (_isMediaExpanded &&
            _currentMode == IslandDisplayMode.Media &&
            _currentMedia.IsPlaying &&
            progress < 1.0)
        {
            TimeSpan remaining = _currentMedia.Duration - currentPos;
            if (remaining > TimeSpan.FromMilliseconds(120))
            {
                var linear = _compositor.CreateLinearEasingFunction();
                var anim = _compositor.CreateVector3KeyFrameAnimation();
                anim.InsertKeyFrame(0f, new Vector3((float)progress, 1f, 1f));
                anim.InsertKeyFrame(1f, new Vector3(1f, 1f, 1f), linear);
                anim.Duration = remaining;
                _mediaProgressFillVisual.StartAnimation(nameof(Visual.Scale), anim);

                if (trackWidth > 1.0)
                {
                    float endThumbX = ComputeThumbX(1.0);
                    var thumbAnim = _compositor.CreateVector3KeyFrameAnimation();
                    thumbAnim.InsertKeyFrame(0f, new Vector3(startThumbX, 0f, 0f));
                    thumbAnim.InsertKeyFrame(1f, new Vector3(endThumbX, 0f, 0f), linear);
                    thumbAnim.Duration = remaining;
                    _mediaProgressThumbVisual.StartAnimation("Translation", thumbAnim);
                }
            }
        }
    }

    private void OnMediaProgressPointerEntered(object sender, PointerRoutedEventArgs e)
    {
        if (!_currentMedia.HasTimeline)
        {
            return;
        }

        _isProgressTrackHovered = true;
        AnimateMediaProgressThumbHover(hovered: true, animate: true);
    }

    private void OnMediaProgressPointerExited(object sender, PointerRoutedEventArgs e)
    {
        _isProgressTrackHovered = false;
        AnimateMediaProgressThumbHover(hovered: false, animate: true);
    }

    private void AnimateMediaProgressThumbHover(bool hovered, bool animate)
    {
        bool show = hovered && _isMediaExpanded && _currentMedia.HasTimeline;
        Vector3 targetScale = show ? Vector3.One : new Vector3(0.4f, 0.4f, 1f);
        float targetOpacity = show ? 1f : 0f;

        if (!animate)
        {
            _mediaProgressThumbVisual.StopAnimation(nameof(Visual.Scale));
            _mediaProgressThumbVisual.StopAnimation(nameof(Visual.Opacity));
            _mediaProgressThumbVisual.Scale = targetScale;
            _mediaProgressThumbVisual.Opacity = targetOpacity;
            return;
        }

        var ease = _compositor.CreateCubicBezierEasingFunction(new Vector2(0.22f, 1f), new Vector2(0.36f, 1f));

        var scaleAnim = _compositor.CreateVector3KeyFrameAnimation();
        scaleAnim.InsertKeyFrame(1f, targetScale, ease);
        scaleAnim.Duration = TimeSpan.FromMilliseconds(show ? 140 : 150);

        var opacityAnim = _compositor.CreateScalarKeyFrameAnimation();
        opacityAnim.InsertKeyFrame(1f, targetOpacity, ease);
        opacityAnim.Duration = TimeSpan.FromMilliseconds(show ? 120 : 140);

        _mediaProgressThumbVisual.StartAnimation(nameof(Visual.Scale), scaleAnim);
        _mediaProgressThumbVisual.StartAnimation(nameof(Visual.Opacity), opacityAnim);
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

    private void OnMediaProgressTrackSizeChanged(object sender, SizeChangedEventArgs e)
    {
        _mediaProgressFillVisual.CenterPoint = new Vector3(0f, 2.5f, 0f);
        if (_isMediaExpanded && e.NewSize.Width > 1)
        {
            UpdateMediaTimelineUiAndAnimation();
        }
    }

    private async void OnMediaProgressPointerPressed(object sender, PointerRoutedEventArgs e)
    {
        e.Handled = true;
        if (!_currentMedia.HasTimeline || MediaProgressTrack.ActualWidth <= 1.0)
        {
            return;
        }

        var pt = e.GetCurrentPoint(MediaProgressTrack).Position;
        double ratio = Math.Clamp(pt.X / MediaProgressTrack.ActualWidth, 0.0, 1.0);
        TimeSpan target = _currentMedia.StartTime + TimeSpan.FromTicks((long)(_currentMedia.Duration.Ticks * ratio));
        await _mediaService.SeekAsync(target);
    }

    private void OnMediaTitleViewportSizeChanged(object sender, SizeChangedEventArgs e)
    {
        MediaTitleClip.Rect = new Windows.Foundation.Rect(0, 0, e.NewSize.Width, e.NewSize.Height);
        if (Math.Abs(e.NewSize.Width - _lastMarqueeViewportWidth) > 0.5)
        {
            UpdateTitleMarquee(forceRestart: false);
        }
    }

    private void OnCompactMediaTitleViewportSizeChanged(object sender, SizeChangedEventArgs e)
    {
        CompactMediaTitleClip.Rect = new Windows.Foundation.Rect(0, 0, e.NewSize.Width, e.NewSize.Height);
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
            _titleTrackVisual,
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
            _compactTitleTrackVisual,
            ref _lastCompactMarqueeTitle,
            ref _lastCompactMarqueeViewportWidth,
            gap: 36.0,
            height: 22.0,
            forceRestart);

    private void UpdateMarqueeCore(
        FrameworkElement viewport,
        TextBlock primaryText,
        TextBlock cloneText,
        FrameworkElement spacer,
        Visual trackVisual,
        ref string lastTitle,
        ref double lastViewportWidth,
        double gap,
        double height,
        bool forceRestart)
    {
        double viewportWidth = viewport.ActualWidth;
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

        primaryText.Measure(new Windows.Foundation.Size(double.PositiveInfinity, height));
        double textWidth = primaryText.DesiredSize.Width;

        trackVisual.StopAnimation("Translation");
        trackVisual.Properties.InsertVector3("Translation", Vector3.Zero);

        if (textWidth <= viewportWidth + 1.0 || string.IsNullOrWhiteSpace(title))
        {
            spacer.Visibility = Visibility.Collapsed;
            cloneText.Visibility = Visibility.Collapsed;
            return;
        }

        const double pauseSeconds = 1.35;
        const double speedPxPerSecond = 38.0;

        spacer.Width = gap;
        spacer.Visibility = Visibility.Visible;
        cloneText.Text = title;
        cloneText.Visibility = Visibility.Visible;

        double distance = textWidth + gap;
        double scrollSeconds = Math.Max(2.2, distance / speedPxPerSecond);
        double totalSeconds = pauseSeconds + scrollSeconds;
        float pauseFraction = (float)(pauseSeconds / totalSeconds);

        var linear = _compositor.CreateLinearEasingFunction();
        var marqueeAnim = _compositor.CreateVector3KeyFrameAnimation();
        marqueeAnim.InsertKeyFrame(0f, Vector3.Zero);
        marqueeAnim.InsertKeyFrame(pauseFraction, Vector3.Zero, linear);
        marqueeAnim.InsertKeyFrame(1f, new Vector3((float)-distance, 0f, 0f), linear);
        marqueeAnim.Duration = TimeSpan.FromSeconds(totalSeconds);
        marqueeAnim.IterationBehavior = AnimationIterationBehavior.Forever;

        trackVisual.StartAnimation("Translation", marqueeAnim);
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
        var waveEase = _compositor.CreateCubicBezierEasingFunction(
            new Vector2(0.45f, 0.05f),
            new Vector2(0.55f, 0.95f));

        (int durationMs, float[] levels)[] profiles =
        [
            (1150, [0.28f, 0.92f, 0.42f, 0.78f, 0.28f]),
            (1420, [0.86f, 0.30f, 1.00f, 0.44f, 0.86f]),
            (1260, [0.40f, 0.96f, 0.28f, 0.74f, 0.40f]),
            (1580, [0.66f, 0.26f, 0.84f, 0.38f, 0.66f])
        ];

        for (int i = 0; i < _eqVisuals.Length; i++)
        {
            var (durationMs, levels) = profiles[i];
            var anim = _compositor.CreateVector3KeyFrameAnimation();
            anim.InsertKeyFrame(0.00f, new Vector3(1f, levels[0], 1f), waveEase);
            anim.InsertKeyFrame(0.25f, new Vector3(1f, levels[1], 1f), waveEase);
            anim.InsertKeyFrame(0.50f, new Vector3(1f, levels[2], 1f), waveEase);
            anim.InsertKeyFrame(0.75f, new Vector3(1f, levels[3], 1f), waveEase);
            anim.InsertKeyFrame(1.00f, new Vector3(1f, levels[4], 1f), waveEase);
            anim.Duration = TimeSpan.FromMilliseconds(durationMs);
            anim.IterationBehavior = AnimationIterationBehavior.Forever;

            _eqVisuals[i].StartAnimation(nameof(Visual.Scale), anim);
        }
    }

    private void StopFluidEqualizerAnimations()
    {
        foreach (var visual in _eqVisuals)
        {
            visual.StopAnimation(nameof(Visual.Scale));
            visual.Scale = new Vector3(1f, 0.3f, 1f);
        }
    }

    private async Task UpdateNotificationUiAsync(IslandNotification notification)
    {
        NotificationAppText.Text = notification.AppName;
        NotificationTitleText.Text = notification.Title;
        NotificationBodyText.Text = notification.Body;
        NotificationBodyText.Visibility = string.IsNullOrWhiteSpace(notification.Body)
            ? Visibility.Collapsed
            : Visibility.Visible;

        if (notification.AppLogoBytes is { Length: > 0 } bytes)
        {
            var bitmap = await DecodeBitmapAsync(bytes);
            if (bitmap is not null)
            {
                NotificationLogoBorder.Background = new SolidColorBrush(Color.FromArgb(0x14, 0xFF, 0xFF, 0xFF));
                NotificationLogoBorder.BorderBrush = new SolidColorBrush(Color.FromArgb(0x22, 0xFF, 0xFF, 0xFF));
                NotificationLogoBorder.Padding = new Thickness(4);
                NotificationLogoImage.Source = bitmap;
                NotificationLogoImage.Visibility = Visibility.Visible;
                NotificationFallbackIcon.Visibility = Visibility.Collapsed;
                return;
            }
        }

        NotificationLogoBorder.Background = new SolidColorBrush(Color.FromArgb(0xFF, 0x1E, 0x3A, 0x5F));
        NotificationLogoBorder.BorderBrush = new SolidColorBrush(Color.FromArgb(0x2E, 0x60, 0xA5, 0xFA));
        NotificationLogoBorder.Padding = new Thickness(0);
        NotificationLogoImage.Source = null;
        NotificationLogoImage.Visibility = Visibility.Collapsed;
        NotificationFallbackIcon.Visibility = Visibility.Visible;
    }

    private static async Task<BitmapImage?> DecodeBitmapAsync(byte[] bytes)
    {
        try
        {
            using var stream = new InMemoryRandomAccessStream();
            await stream.WriteAsync(bytes.AsBuffer());
            stream.Seek(0);

            var bitmap = new BitmapImage
            {
                DecodePixelWidth = 112
            };
            await bitmap.SetSourceAsync(stream);
            return bitmap;
        }
        catch
        {
            return null;
        }
    }

    private async void OnPreviousClick(object sender, RoutedEventArgs e)
    {
        _keepMediaWhileEngaged = true;
        await _mediaService.SkipPreviousAsync();
    }

    private async void OnPlayPauseClick(object sender, RoutedEventArgs e)
    {
        _keepMediaWhileEngaged = true;
        await _mediaService.TogglePlayPauseAsync();
    }

    private async void OnNextClick(object sender, RoutedEventArgs e)
    {
        _keepMediaWhileEngaged = true;
        await _mediaService.SkipNextAsync();
    }

    private void OnDismissNotificationClick(object sender, RoutedEventArgs e)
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
        }

        _onboardingWindow.Activate();
        nint hwnd = WindowNative.GetWindowHandle(_onboardingWindow);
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
        }

        _settingsWindow.Activate();
        _settingsWindow.PlayOpenAnimation();
        nint settingsHwnd = WindowNative.GetWindowHandle(_settingsWindow);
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
            TriggerHandleBorder.Visibility = Visibility.Collapsed;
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

        TriggerHandleBorder.Visibility = Visibility.Visible;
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
        UpdatePillCenterPoint(targetW);
        AnimateShow();
        UpdateSatellites(_currentMode, IslandDisplayMode.Hidden, animate: true);
    }

    private void CloseApplication()
    {
        _isClosing = true;
        Close();
    }

    private unsafe void OnWindowClosed(object sender, WindowEventArgs args)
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
        _mediaProgressFillVisual.StopAnimation(nameof(Visual.Scale));
        _mediaProgressThumbVisual.StopAnimation("Translation");
        StopFluidEqualizerAnimations();
        _pillVisual.StopAnimation("Translation");
        _topEventPillVisual.StopAnimation("Translation");
        _leftDiscVisual.StopAnimation(nameof(Visual.RotationAngleInDegrees));
        _titleTrackVisual.StopAnimation("Translation");
        _compactTitleTrackVisual.StopAnimation("Translation");
        _rightSatelliteActiveDotVisual.StopAnimation(nameof(Visual.Opacity));
        _systemEventIconBadgeVisual.StopAnimation(nameof(Visual.Scale));
        _systemEventBatteryFillVisual.StopAnimation(nameof(Visual.Scale));
        _weatherService.Dispose();
        _systemEventsService.Dispose();
        _voiceRecorderService.Dispose();
        _webcamTrigger.Dispose();
        _mediaService.Dispose();
        _notificationService.Dispose();
        _trayIcon.Dispose();
        _blurOverlay.Dispose();
        _settingsService.SettingsChanged -= OnSettingsChanged;
        _settingsWindow?.Close();
        _settingsWindow = null;
        _onboardingWindow?.Close();
        _onboardingWindow = null;

        AppWindow.Changed -= OnAppWindowChanged;
        Activated -= OnWindowActivated;
        NativeMethods.RemoveWindowSubclass(_hwnd, &WindowSubclassProc, SubclassId);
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

        if (uMsg == NativeMethods.WM_ERASEBKGND)
        {
            if (NativeMethods.GetClientRect(hWnd, out var rect))
            {
                nint blackBrush = NativeMethods.GetStockObject(NativeMethods.BLACK_BRUSH);
                NativeMethods.FillRect((nint)wParam, ref rect, blackBrush);
            }
            return 1;
        }

        if (uMsg == NativeMethods.WM_TRAYICON)
        {
            _subclassTarget?._trayIcon.HandleTrayMessage(lParam);
            return 0;
        }

        return NativeMethods.DefSubclassProc(hWnd, uMsg, wParam, lParam);
    }

    private sealed class PillShadowRig
    {
        private static readonly Dictionary<(bool isNotch, int radius, int blurPx, int offsetY, byte maxAlpha), LoadedImageSurface> SurfaceCache = new();
        private static readonly uint[] CrcTable = BuildCrcTable();

        private readonly Compositor _compositor;
        private readonly SpriteVisual _shadowSprite;
        private readonly int _blurPx;
        private readonly int _offsetY;
        private readonly byte _maxAlpha;
        private readonly bool _supportNotch;
        private (bool isNotch, int radius) _appliedKey = (false, -1);
        private CompositionNineGridBrush? _nineGridBrush;
        private float _targetOpacity = 0.75f;

        public PillShadowRig(
            Compositor compositor,
            UIElement shadowHost,
            int blurPx,
            int offsetY,
            byte maxAlpha,
            bool supportNotch = false)
        {
            _compositor = compositor;
            _blurPx = blurPx;
            _offsetY = offsetY;
            _maxAlpha = maxAlpha;
            _supportNotch = supportNotch;

            _shadowSprite = compositor.CreateSpriteVisual();
            _shadowSprite.Opacity = _targetOpacity;
            ElementCompositionPreview.SetElementChildVisual(shadowHost, _shadowSprite);
        }

        public void SetTargetOpacity(float targetOpacity)
        {
            float clamped = Math.Clamp(targetOpacity, 0f, 1f);
            if (MathF.Abs(clamped - _targetOpacity) < 0.001f)
            {
                return;
            }

            _targetOpacity = clamped;
            _shadowSprite.StopAnimation(nameof(Visual.Opacity));
            _shadowSprite.Opacity = _targetOpacity;
        }

        public void FadeIn(int delayMs, int durationMs)
        {
            _shadowSprite.StopAnimation(nameof(Visual.Opacity));
            if (_targetOpacity <= 0.001f)
            {
                _shadowSprite.Opacity = 0f;
                return;
            }

            _shadowSprite.Opacity = 0f;
            var anim = _compositor.CreateScalarKeyFrameAnimation();
            anim.DelayTime = TimeSpan.FromMilliseconds(delayMs);
            anim.InsertKeyFrame(0f, 0f);
            anim.InsertKeyFrame(1f, _targetOpacity, _compositor.CreateCubicBezierEasingFunction(new Vector2(0.16f, 1f), new Vector2(0.3f, 1f)));
            anim.Duration = TimeSpan.FromMilliseconds(durationMs);
            _shadowSprite.StartAnimation(nameof(Visual.Opacity), anim);
        }

        public void FadeOut(int durationMs)
        {
            _shadowSprite.StopAnimation(nameof(Visual.Opacity));
            var anim = _compositor.CreateScalarKeyFrameAnimation();
            anim.InsertKeyFrame(1f, 0f, _compositor.CreateCubicBezierEasingFunction(new Vector2(0.4f, 0f), new Vector2(0.2f, 1f)));
            anim.Duration = TimeSpan.FromMilliseconds(durationMs);
            _shadowSprite.StartAnimation(nameof(Visual.Opacity), anim);
        }

        public void Update(double width, double height, double bottomRadius, bool isNotch = false)
        {
            float w = (float)Math.Max(1.0, width);
            float h = (float)Math.Max(1.0, height);
            bool notch = _supportNotch && isNotch;
            int r = (int)Math.Clamp(Math.Round(bottomRadius), 4, Math.Max(4, Math.Floor(Math.Min(w, h) / 2.0)));
            int pad = _blurPx + 6;

            if (_appliedKey != (notch, r) || _nineGridBrush is null)
            {
                _appliedKey = (notch, r);
                var surface = GetOrCreateShadowSurface(notch, r, _blurPx, _offsetY, _maxAlpha);
                var surfaceBrush = _compositor.CreateSurfaceBrush(surface);
                surfaceBrush.Stretch = CompositionStretch.Fill;

                var nineGrid = _compositor.CreateNineGridBrush();
                nineGrid.Source = surfaceBrush;
                float inset = pad + r;
                if (notch)
                {
                    nineGrid.SetInsets(inset, 2f, inset, inset);
                }
                else
                {
                    nineGrid.SetInsets(inset, inset, inset, inset);
                }

                _nineGridBrush = nineGrid;
                _shadowSprite.Brush = nineGrid;
            }

            if (notch)
            {
                _shadowSprite.Offset = new Vector3(-pad, 0f, 0f);
                _shadowSprite.Size = new Vector2(w + pad * 2f, h + pad);
            }
            else
            {
                _shadowSprite.Offset = new Vector3(-pad, -pad, 0f);
                _shadowSprite.Size = new Vector2(w + pad * 2f, h + pad * 2f);
            }
        }

        private static LoadedImageSurface GetOrCreateShadowSurface(bool isNotch, int radius, int blurPx, int offsetY, byte maxAlpha)
        {
            var key = (isNotch, radius, blurPx, offsetY, maxAlpha);
            if (SurfaceCache.TryGetValue(key, out var cached))
            {
                return cached;
            }

            int pad = blurPx + 6;
            int topPad = isNotch ? 0 : pad;
            int innerW = Math.Max(8, radius * 2 + 6);
            int innerH = Math.Max(8, radius * 2 + 6);
            int texW = innerW + pad * 2;
            int texH = innerH + topPad + pad;

            byte[] rgba = new byte[texW * texH * 4];
            float topR = isNotch ? 0f : radius;
            float botR = radius;
            float sigma = Math.Max(1.5f, blurPx * 0.42f);
            float denom = 2f * sigma * sigma;

            for (int y = 0; y < texH; y++)
            {
                float py = y + 0.5f;
                for (int x = 0; x < texW; x++)
                {
                    float px = x + 0.5f;
                    float sdfInner = SdRoundedBox(px, py, pad, topPad, innerW, innerH, topR, botR);
                    if (sdfInner <= -0.8f)
                    {
                        // Strictly transparent inside the pill so live frosted glass never darkens
                        continue;
                    }

                    float dShadow = Math.Max(0f, SdRoundedBox(px, py, pad, topPad + offsetY, innerW, innerH, topR, botR));
                    float falloff = MathF.Exp(-(dShadow * dShadow) / denom);
                    float edgeFeather = Math.Clamp((sdfInner + 0.8f) / 0.8f, 0f, 1f);
                    byte a = (byte)Math.Clamp(Math.Round(maxAlpha * falloff * edgeFeather), 0, 255);
                    if (a > 0)
                    {
                        int idx = (y * texW + x) * 4;
                        rgba[idx + 3] = a;
                    }
                }
            }

            byte[] pngBytes = EncodeUncompressedPng(texW, texH, rgba);
            var stream = new Windows.Storage.Streams.InMemoryRandomAccessStream();
            using (var writer = new Windows.Storage.Streams.DataWriter(stream.GetOutputStreamAt(0)))
            {
                writer.WriteBytes(pngBytes);
                writer.StoreAsync().AsTask().GetAwaiter().GetResult();
                writer.DetachStream();
            }

            stream.Seek(0);
            var surface = LoadedImageSurface.StartLoadFromStream(stream);
            SurfaceCache[key] = surface;
            return surface;
        }

        private static float SdRoundedBox(float px, float py, float left, float top, float width, float height, float topRadius, float bottomRadius)
        {
            float cx = left + width * 0.5f;
            float cy = top + height * 0.5f;
            float rx = px - cx;
            float ry = py - cy;
            float r = ry < 0f ? topRadius : bottomRadius;
            float qx = MathF.Abs(rx) - (width * 0.5f - r);
            float qy = MathF.Abs(ry) - (height * 0.5f - r);
            float outside = MathF.Sqrt(MathF.Max(qx, 0f) * MathF.Max(qx, 0f) + MathF.Max(qy, 0f) * MathF.Max(qy, 0f));
            float inside = MathF.Min(MathF.Max(qx, qy), 0f);
            return outside + inside - r;
        }

        private static byte[] EncodeUncompressedPng(int width, int height, byte[] rgba)
        {
            int stride = 1 + width * 4;
            int rawLen = stride * height;
            int numBlocks = Math.Max(1, (rawLen + 65534) / 65535);
            int zlibLen = 2 + rawLen + numBlocks * 5 + 4;

            using var ms = new MemoryStream(64 + zlibLen);
            ms.Write([137, 80, 78, 71, 13, 10, 26, 10]);

            byte[] ihdr = new byte[13];
            WriteBE32(ihdr, 0, (uint)width);
            WriteBE32(ihdr, 4, (uint)height);
            ihdr[8] = 8; // bit depth
            ihdr[9] = 6; // RGBA
            WritePngChunk(ms, "IHDR"u8, ihdr);

            byte[] zlib = new byte[zlibLen];
            zlib[0] = 0x78;
            zlib[1] = 0x01;
            int zPos = 2;

            byte[] raw = new byte[rawLen];
            for (int y = 0; y < height; y++)
            {
                int dstRow = y * stride;
                raw[dstRow] = 0;
                System.Buffer.BlockCopy(rgba, y * width * 4, raw, dstRow + 1, width * 4);
            }

            uint adler = Adler32(raw);
            int srcPos = 0;
            while (srcPos < rawLen)
            {
                int blockLen = Math.Min(65535, rawLen - srcPos);
                bool last = srcPos + blockLen >= rawLen;
                zlib[zPos++] = last ? (byte)1 : (byte)0;
                zlib[zPos++] = (byte)(blockLen & 0xFF);
                zlib[zPos++] = (byte)((blockLen >> 8) & 0xFF);
                int nlen = ~blockLen & 0xFFFF;
                zlib[zPos++] = (byte)(nlen & 0xFF);
                zlib[zPos++] = (byte)((nlen >> 8) & 0xFF);
                System.Buffer.BlockCopy(raw, srcPos, zlib, zPos, blockLen);
                zPos += blockLen;
                srcPos += blockLen;
            }

            WriteBE32(zlib, zPos, adler);
            WritePngChunk(ms, "IDAT"u8, zlib);
            WritePngChunk(ms, "IEND"u8, []);
            return ms.ToArray();
        }

        private static void WritePngChunk(MemoryStream ms, ReadOnlySpan<byte> type, ReadOnlySpan<byte> data)
        {
            Span<byte> lenBytes = stackalloc byte[4];
            WriteBE32(lenBytes, 0, (uint)data.Length);
            ms.Write(lenBytes);
            ms.Write(type);
            ms.Write(data);

            uint crc = 0xFFFFFFFF;
            foreach (byte b in type)
            {
                crc = CrcTable[(crc ^ b) & 0xFF] ^ (crc >> 8);
            }
            foreach (byte b in data)
            {
                crc = CrcTable[(crc ^ b) & 0xFF] ^ (crc >> 8);
            }
            Span<byte> crcBytes = stackalloc byte[4];
            WriteBE32(crcBytes, 0, crc ^ 0xFFFFFFFF);
            ms.Write(crcBytes);
        }

        private static void WriteBE32(Span<byte> dst, int offset, uint value)
        {
            dst[offset] = (byte)(value >> 24);
            dst[offset + 1] = (byte)(value >> 16);
            dst[offset + 2] = (byte)(value >> 8);
            dst[offset + 3] = (byte)value;
        }

        private static uint Adler32(ReadOnlySpan<byte> data)
        {
            uint a = 1, b = 0;
            foreach (byte v in data)
            {
                a = (a + v) % 65521;
                b = (b + a) % 65521;
            }
            return (b << 16) | a;
        }

        private static uint[] BuildCrcTable()
        {
            var table = new uint[256];
            for (uint n = 0; n < 256; n++)
            {
                uint c = n;
                for (int k = 0; k < 8; k++)
                {
                    c = (c & 1) != 0 ? 0xEDB88320u ^ (c >> 1) : c >> 1;
                }
                table[n] = c;
            }
            return table;
        }
    }
}
