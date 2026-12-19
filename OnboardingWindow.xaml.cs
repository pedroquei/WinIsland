using System.Numerics;
using Microsoft.UI;
using Microsoft.UI.Composition;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Hosting;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Windows.Graphics;
using Windows.UI;
using WinIsland.Helpers;
using WinIsland.Interop;
using WinIsland.Models;
using WinIsland.Services;
using WinRT.Interop;

namespace WinIsland;

internal sealed partial class OnboardingWindow : Window
{
    private static readonly SolidColorBrush StepActiveBrush = new(Color.FromArgb(0xFF, 0x38, 0xBD, 0xF8));
    private static readonly SolidColorBrush StepDoneBrush = new(Color.FromArgb(0x88, 0x38, 0xBD, 0xF8));
    private static readonly SolidColorBrush StepInactiveBrush = new(Color.FromArgb(0x24, 0xFF, 0xFF, 0xFF));
    private static readonly SolidColorBrush TabActiveTextBrush = new(Color.FromArgb(0xFF, 0xFF, 0xFF, 0xFF));
    private static readonly SolidColorBrush TabInactiveTextBrush = new(Color.FromArgb(0xFF, 0xA1, 0xA1, 0xAA));
    private static readonly SolidColorBrush SegmentActiveBgBrush = new(Color.FromArgb(0x32, 0xFF, 0xFF, 0xFF));
    private static readonly SolidColorBrush SegmentInactiveBgBrush = new(Color.FromArgb(0x14, 0xFF, 0xFF, 0xFF));
    private static readonly SolidColorBrush SegmentActiveBorderBrush = new(Color.FromArgb(0x55, 0xFF, 0xFF, 0xFF));
    private static readonly SolidColorBrush SegmentInactiveBorderBrush = new(Color.FromArgb(0x20, 0xFF, 0xFF, 0xFF));

    private readonly SettingsService _settingsService;
    private readonly WeatherService _weatherService;
    private readonly NotificationService _notificationService;
    private readonly DispatcherQueueTimer _locationSearchTimer;
    private readonly Compositor _compositor;
    private CancellationTokenSource? _locationSearchCts;

    private int _currentStep;
    private int _animSeq;
    private bool _isSyncingUi;
    private bool _isClosed;

    public event Action? PreviewAppearanceRequested;
    public event Action? OnboardingFinished;

    public OnboardingWindow(
        SettingsService settingsService,
        WeatherService weatherService,
        NotificationService notificationService)
    {
        _settingsService = settingsService;
        _weatherService = weatherService;
        _notificationService = notificationService;

        _locationSearchTimer = DispatcherQueue.CreateTimer();
        _locationSearchTimer.Interval = TimeSpan.FromMilliseconds(280);
        _locationSearchTimer.IsRepeating = false;
        _locationSearchTimer.Tick += (_, _) => _ = SearchLocationsDebouncedAsync();

        InitializeComponent();

        _compositor = ElementCompositionPreview.GetElementVisual(OnboardingRootGrid).Compositor;
        ElementCompositionPreview.SetIsTranslationEnabled(OnboardingRootGrid, true);
        foreach (UIElement p in new UIElement[] { Step0Panel, Step1Panel, Step2Panel, Step3Panel, Step4Panel })
        {
            ElementCompositionPreview.SetIsTranslationEnabled(p, true);
        }

        SystemBackdrop = new MicaBackdrop();
        ConfigureWindow();
        SyncUiFromSettings();
        _ = RefreshStartupToggleAsync();
        SetStep(0, animate: false);
        PlayOpenAnimation();
        StartWelcomeLogoFloatAnimation();

        _weatherService.WeatherUpdated += OnWeatherUpdated;
        Closed += OnWindowClosed;
    }

    private void ConfigureWindow()
    {
        string iconPath = Path.Combine(AppContext.BaseDirectory, "Assets", "AppIcon.ico");
        if (File.Exists(iconPath))
        {
            AppWindow.SetIcon(iconPath);
        }

        ExtendsContentIntoTitleBar = true;
        SetTitleBar(AppTitleBar);

        if (AppWindow.TitleBar is { } titleBar)
        {
            titleBar.BackgroundColor = Colors.Transparent;
            titleBar.InactiveBackgroundColor = Colors.Transparent;
            titleBar.ButtonBackgroundColor = Colors.Transparent;
            titleBar.ButtonInactiveBackgroundColor = Colors.Transparent;
            titleBar.ButtonForegroundColor = Color.FromArgb(0xFF, 0xE4, 0xE4, 0xE7);
            titleBar.ButtonHoverBackgroundColor = Color.FromArgb(0x22, 0xFF, 0xFF, 0xFF);
            titleBar.ButtonPressedBackgroundColor = Color.FromArgb(0x36, 0xFF, 0xFF, 0xFF);
        }

        var display = DisplayArea.GetFromWindowId(AppWindow.Id, DisplayAreaFallback.Primary);
        var workArea = display.WorkArea;
        nint hwnd = WindowNative.GetWindowHandle(this);
        double dpiScale = hwnd != 0 ? Math.Max(1.0, NativeMethods.GetDpiForWindow(hwnd) / 96.0) : 1.0;
        int width = Math.Min(workArea.Width - 32, (int)Math.Round(640 * dpiScale));
        int height = Math.Min(workArea.Height - 32, (int)Math.Round(660 * dpiScale));
        AppWindow.Resize(new SizeInt32(width, height));

        int x = workArea.X + Math.Max(0, (workArea.Width - width) / 2);
        int y = workArea.Y + Math.Max(0, (workArea.Height - height) / 2);
        AppWindow.Move(new PointInt32(x, y));
    }

    private void PlayOpenAnimation()
    {
        var rootVisual = ElementCompositionPreview.GetElementVisual(OnboardingRootGrid);
        rootVisual.CenterPoint = new Vector3(320f, 320f, 0f);
        rootVisual.Properties.InsertVector3("Translation", new Vector3(0f, -20f, 0f));
        rootVisual.Scale = new Vector3(0.94f, 0.94f, 1f);
        rootVisual.Opacity = 0f;

        var slideSpring = _compositor.CreateSpringVector3Animation();
        slideSpring.FinalValue = Vector3.Zero;
        slideSpring.DampingRatio = 0.78f;
        slideSpring.Period = TimeSpan.FromMilliseconds(38);

        var scaleSpring = _compositor.CreateSpringVector3Animation();
        scaleSpring.FinalValue = Vector3.One;
        scaleSpring.DampingRatio = 0.78f;
        scaleSpring.Period = TimeSpan.FromMilliseconds(38);

        var opacityAnim = _compositor.CreateScalarKeyFrameAnimation();
        opacityAnim.InsertKeyFrame(1f, 1f, _compositor.CreateCubicBezierEasingFunction(new Vector2(0.16f, 1f), new Vector2(0.3f, 1f)));
        opacityAnim.Duration = TimeSpan.FromMilliseconds(220);

        rootVisual.StartAnimation("Translation", slideSpring);
        rootVisual.StartAnimation(nameof(Visual.Scale), scaleSpring);
        rootVisual.StartAnimation(nameof(Visual.Opacity), opacityAnim);
    }

    private void StartWelcomeLogoFloatAnimation()
    {
        var visual = ElementCompositionPreview.GetElementVisual(WelcomeLogoBadge);
        visual.CenterPoint = new Vector3(46f, 46f, 0f);
        var ease = _compositor.CreateCubicBezierEasingFunction(new Vector2(0.45f, 0.05f), new Vector2(0.55f, 0.95f));
        var pulse = _compositor.CreateVector3KeyFrameAnimation();
        pulse.InsertKeyFrame(0f, Vector3.One, ease);
        pulse.InsertKeyFrame(0.5f, new Vector3(1.05f, 1.05f, 1f), ease);
        pulse.InsertKeyFrame(1f, Vector3.One, ease);
        pulse.Duration = TimeSpan.FromMilliseconds(2600);
        pulse.IterationBehavior = AnimationIterationBehavior.Forever;
        visual.StartAnimation(nameof(Visual.Scale), pulse);
    }

    private void SetStep(int step, bool animate)
    {
        step = Math.Clamp(step, 0, 4);
        int prevStep = _currentStep;
        _currentStep = step;

        Border[] bars = [StepBar0, StepBar1, StepBar2, StepBar3, StepBar4];
        for (int i = 0; i < bars.Length; i++)
        {
            bars[i].Background = i == step
                ? StepActiveBrush
                : (i < step ? StepDoneBrush : StepInactiveBrush);
        }

        BackButton.Visibility = step > 0 ? Visibility.Visible : Visibility.Collapsed;
        SkipStepButton.Content = step == 4 ? "Pular" : "Pular etapa";
        NextButton.Content = step switch
        {
            0 => "Começar",
            4 => "Concluir",
            _ => "Continuar"
        };

        StackPanel[] panels = [Step0Panel, Step1Panel, Step2Panel, Step3Panel, Step4Panel];
        if (!animate || prevStep == step)
        {
            ++_animSeq;
            for (int i = 0; i < panels.Length; i++)
            {
                var p = panels[i];
                var v = ElementCompositionPreview.GetElementVisual(p);
                v.StopAnimation("Translation");
                v.StopAnimation(nameof(Visual.Opacity));
                v.Properties.InsertVector3("Translation", Vector3.Zero);
                v.Opacity = 1f;
                p.Visibility = i == step ? Visibility.Visible : Visibility.Collapsed;
            }
            return;
        }

        int seq = ++_animSeq;
        bool forward = step > prevStep;
        StackPanel outgoing = panels[prevStep];
        StackPanel incoming = panels[step];

        var outVisual = ElementCompositionPreview.GetElementVisual(outgoing);
        var inVisual = ElementCompositionPreview.GetElementVisual(incoming);

        var easeOut = _compositor.CreateCubicBezierEasingFunction(new Vector2(0.4f, 0f), new Vector2(0.2f, 1f));
        var outSlide = _compositor.CreateVector3KeyFrameAnimation();
        outSlide.InsertKeyFrame(1f, new Vector3(forward ? -30f : 30f, 0f, 0f), easeOut);
        outSlide.Duration = TimeSpan.FromMilliseconds(130);

        var outOpacity = _compositor.CreateScalarKeyFrameAnimation();
        outOpacity.InsertKeyFrame(1f, 0f, easeOut);
        outOpacity.Duration = TimeSpan.FromMilliseconds(120);

        var batch = _compositor.CreateScopedBatch(CompositionBatchTypes.Animation);
        outVisual.StartAnimation("Translation", outSlide);
        outVisual.StartAnimation(nameof(Visual.Opacity), outOpacity);
        batch.End();

        batch.Completed += (_, _) =>
        {
            if (seq == _animSeq)
            {
                outgoing.Visibility = Visibility.Collapsed;
                outVisual.Properties.InsertVector3("Translation", Vector3.Zero);
                outVisual.Opacity = 1f;
            }
        };

        incoming.Visibility = Visibility.Visible;
        inVisual.StopAnimation("Translation");
        inVisual.StopAnimation(nameof(Visual.Opacity));
        inVisual.Properties.InsertVector3("Translation", new Vector3(forward ? 36f : -36f, 0f, 0f));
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

    private void SyncUiFromSettings()
    {
        _isSyncingUi = true;
        try
        {
            var s = _settingsService.Current;
            SetSegmentSelected(OnbStylePillButton, s.AppearanceStyle == IslandAppearanceStyle.Pill);
            SetSegmentSelected(OnbStyleNotchButton, s.AppearanceStyle == IslandAppearanceStyle.Notch);
            SetSegmentSelected(OnbAnimOrbButton, s.AnimationStyle == IslandAnimationStyle.OrbDrop);
            SetSegmentSelected(OnbAnimSlideButton, s.AnimationStyle == IslandAnimationStyle.SmoothSlide);
            SetSegmentSelected(OnbAnimZoomButton, s.AnimationStyle == IslandAnimationStyle.ElasticZoom);

            OnbWallpaperAccentToggle.IsChecked = s.UseWallpaperAccentColor;
            OnbMediaThemeToggle.IsChecked = s.UseMediaThemeForAccent;
            foreach (var child in OnbAccentColorPanel.Children)
            {
                if (child is Button b && b.Tag is string hex)
                {
                    bool selected = !s.UseWallpaperAccentColor &&
                                    !s.UseMediaThemeForAccent &&
                                    string.Equals(hex, s.AccentColorHex, StringComparison.OrdinalIgnoreCase);
                    b.BorderBrush = selected
                        ? TabActiveTextBrush
                        : new SolidColorBrush(Color.FromArgb(0, 0, 0, 0));
                }
            }

            OnbWeatherLocationBox.Text = s.WeatherLocation ?? string.Empty;
            OnbShowMediaToggle.IsChecked = s.ShowMedia;
            OnbShowNotificationsToggle.IsChecked = s.ShowNotifications;
            OnbSystemEventsToggle.IsChecked = s.EventPowerCharger || s.EventEnergySaver || s.EventInternetStatus || s.EventBluetooth;
            OnbAlwaysVisibleToggle.IsChecked = s.AlwaysVisible;
            OnbShowHandleToggle.IsChecked = s.ShowTriggerHandle;
        }
        finally
        {
            _isSyncingUi = false;
        }
    }

    private static void SetSegmentSelected(Button btn, bool selected)
    {
        btn.Background = selected ? SegmentActiveBgBrush : SegmentInactiveBgBrush;
        btn.BorderBrush = selected ? SegmentActiveBorderBrush : SegmentInactiveBorderBrush;
        btn.Foreground = selected ? TabActiveTextBrush : TabInactiveTextBrush;
    }

    private void OnBackClick(object sender, RoutedEventArgs e) => SetStep(_currentStep - 1, animate: true);

    private void OnSkipStepClick(object sender, RoutedEventArgs e)
    {
        if (_currentStep >= 4)
        {
            CompleteOnboarding();
            return;
        }
        SetStep(_currentStep + 1, animate: true);
    }

    private void OnSkipAllClick(object sender, RoutedEventArgs e) => CompleteOnboarding();

    private void OnNextClick(object sender, RoutedEventArgs e)
    {
        if (_currentStep >= 4)
        {
            CompleteOnboarding();
            return;
        }
        SetStep(_currentStep + 1, animate: true);
    }

    private void CompleteOnboarding()
    {
        _settingsService.Update(s => s.HasCompletedOnboarding = true);
        OnboardingFinished?.Invoke();
        Close();
    }

    private void OnSelectPillStyleClick(object sender, RoutedEventArgs e)
    {
        _settingsService.Update(s => s.AppearanceStyle = IslandAppearanceStyle.Pill);
        SyncUiFromSettings();
        PreviewAppearanceRequested?.Invoke();
    }

    private void OnSelectNotchStyleClick(object sender, RoutedEventArgs e)
    {
        _settingsService.Update(s => s.AppearanceStyle = IslandAppearanceStyle.Notch);
        SyncUiFromSettings();
        PreviewAppearanceRequested?.Invoke();
    }

    private void OnSelectAnimOrbClick(object sender, RoutedEventArgs e)
    {
        _settingsService.Update(s => s.AnimationStyle = IslandAnimationStyle.OrbDrop);
        SyncUiFromSettings();
    }

    private void OnSelectAnimSlideClick(object sender, RoutedEventArgs e)
    {
        _settingsService.Update(s => s.AnimationStyle = IslandAnimationStyle.SmoothSlide);
        SyncUiFromSettings();
    }

    private void OnSelectAnimZoomClick(object sender, RoutedEventArgs e)
    {
        _settingsService.Update(s => s.AnimationStyle = IslandAnimationStyle.ElasticZoom);
        SyncUiFromSettings();
    }

    private void OnAccentColorClick(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: string hex })
        {
            _settingsService.Update(s =>
            {
                s.AccentColorHex = hex;
                s.UseWallpaperAccentColor = false;
                s.UseMediaThemeForAccent = false;
            });
            SyncUiFromSettings();
            PreviewAppearanceRequested?.Invoke();
        }
    }

    private void OnAppearanceToggleChanged(object sender, RoutedEventArgs e)
    {
        if (_isSyncingUi)
        {
            return;
        }

        _settingsService.Update(s =>
        {
            s.UseWallpaperAccentColor = OnbWallpaperAccentToggle.IsChecked == true;
            s.UseMediaThemeForAccent = OnbMediaThemeToggle.IsChecked == true;
        });
        SyncUiFromSettings();
        PreviewAppearanceRequested?.Invoke();
    }

    private void OnContentToggleChanged(object sender, RoutedEventArgs e)
    {
        if (_isSyncingUi)
        {
            return;
        }

        bool sysEvents = OnbSystemEventsToggle.IsChecked == true;
        _settingsService.Update(s =>
        {
            s.ShowMedia = OnbShowMediaToggle.IsChecked == true;
            s.ShowNotifications = OnbShowNotificationsToggle.IsChecked == true;
            s.EventPowerCharger = sysEvents;
            s.EventEnergySaver = sysEvents;
            s.EventInternetStatus = sysEvents;
            s.EventLowBattery = sysEvents;
            s.EventBluetooth = sysEvents;
            s.EventAudioDevice = sysEvents;
        });
    }

    private void OnBehaviorToggleChanged(object sender, RoutedEventArgs e)
    {
        if (_isSyncingUi)
        {
            return;
        }

        _settingsService.Update(s =>
        {
            s.AlwaysVisible = OnbAlwaysVisibleToggle.IsChecked == true;
            s.ShowTriggerHandle = OnbShowHandleToggle.IsChecked == true;
        });
    }

    private async void OnStartWithWindowsClick(object sender, RoutedEventArgs e)
    {
        if (_isSyncingUi)
        {
            return;
        }

        bool desired = OnbStartWithWindowsToggle.IsChecked == true;
        await StartupService.SetEnabledAsync(desired);
        await RefreshStartupToggleAsync();
    }

    private async Task RefreshStartupToggleAsync()
    {
        var status = await StartupService.GetStatusAsync();
        if (_isClosed)
        {
            return;
        }

        _isSyncingUi = true;
        try
        {
            OnbStartWithWindowsToggle.IsChecked = status.IsEnabled;
        }
        finally
        {
            _isSyncingUi = false;
        }
    }

    private async void OnNotificationPermissionsClick(object sender, RoutedEventArgs e)
    {
        await _notificationService.RetryAccessAsync();
    }

    private void OnLocationBoxTextChanged(object sender, TextChangedEventArgs e)
    {
        if (_isSyncingUi || _isClosed)
        {
            return;
        }

        string query = OnbWeatherLocationBox.Text?.Trim() ?? string.Empty;
        _locationSearchTimer.Stop();
        _locationSearchCts?.Cancel();

        if (query.Length < 2)
        {
            HideSuggestions();
            return;
        }

        _locationSearchTimer.Start();
    }

    private void OnLocationBoxKeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key == Windows.System.VirtualKey.Enter)
        {
            e.Handled = true;
            HideSuggestions();
            string loc = OnbWeatherLocationBox.Text?.Trim() ?? string.Empty;
            _settingsService.Update(s => s.WeatherLocation = loc);
            OnbWeatherStatusText.Text = string.IsNullOrWhiteSpace(loc) ? "Localização limpa." : $"Buscando clima para {loc}...";
            _ = _weatherService.RefreshForNewLocationAsync();
        }
    }

    private void OnSaveLocationClick(object sender, RoutedEventArgs e)
    {
        HideSuggestions();
        string loc = OnbWeatherLocationBox.Text?.Trim() ?? string.Empty;
        _settingsService.Update(s => s.WeatherLocation = loc);
        OnbWeatherStatusText.Text = string.IsNullOrWhiteSpace(loc) ? "Localização limpa." : $"Buscando clima para {loc}...";
        _ = _weatherService.RefreshForNewLocationAsync();
    }

    private async Task SearchLocationsDebouncedAsync()
    {
        string query = OnbWeatherLocationBox.Text?.Trim() ?? string.Empty;
        if (_isClosed || query.Length < 2)
        {
            HideSuggestions();
            return;
        }

        _locationSearchCts?.Cancel();
        _locationSearchCts = new CancellationTokenSource();
        var token = _locationSearchCts.Token;

        var results = await _weatherService.SearchLocationsAsync(query, token);
        if (_isClosed || token.IsCancellationRequested ||
            !string.Equals(OnbWeatherLocationBox.Text?.Trim(), query, StringComparison.Ordinal))
        {
            return;
        }

        RenderLocationSuggestions(results);
    }

    private void RenderLocationSuggestions(IReadOnlyList<LocationSuggestion> suggestions)
    {
        OnbWeatherSuggestionsList.Children.Clear();
        if (suggestions.Count == 0)
        {
            OnbWeatherSuggestionsCard.Visibility = Visibility.Collapsed;
            return;
        }

        var font = Application.Current.Resources["PoppinsRegular"] as FontFamily;
        foreach (var suggestion in suggestions)
        {
            var btn = WeatherLocationUiHelper.CreateSuggestionButton(
                suggestion,
                font,
                s => _ = SelectSuggestionAsync(s));
            OnbWeatherSuggestionsList.Children.Add(btn);
        }

        OnbWeatherSuggestionsCard.Visibility = Visibility.Visible;
    }

    private async Task SelectSuggestionAsync(LocationSuggestion suggestion)
    {
        HideSuggestions();
        _isSyncingUi = true;
        try
        {
            OnbWeatherLocationBox.Text = suggestion.DisplayName;
        }
        finally
        {
            _isSyncingUi = false;
        }

        OnbWeatherStatusText.Text = $"Buscando clima para {suggestion.DisplayName}...";
        await _weatherService.SelectLocationAsync(suggestion);
    }

    private void HideSuggestions()
    {
        OnbWeatherSuggestionsList.Children.Clear();
        OnbWeatherSuggestionsCard.Visibility = Visibility.Collapsed;
    }

    private void OnWeatherUpdated(WeatherInfo info, string statusMessage)
    {
        if (!_isClosed)
        {
            OnbWeatherStatusText.Text = statusMessage;
        }
    }

    private void OnWindowClosed(object sender, WindowEventArgs args)
    {
        _isClosed = true;
        _locationSearchTimer.Stop();
        _locationSearchCts?.Cancel();
        _locationSearchCts?.Dispose();
        _weatherService.WeatherUpdated -= OnWeatherUpdated;

        if (!_settingsService.Current.HasCompletedOnboarding)
        {
            _settingsService.Update(s => s.HasCompletedOnboarding = true);
            OnboardingFinished?.Invoke();
        }
    }
}
