using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Platform;
using Avalonia.Threading;
using WinIsland.Helpers;
using WinIsland.Models;
using WinIsland.Services;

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
    private readonly DispatcherTimer _locationSearchTimer;
    private CancellationTokenSource? _locationSearchCts;
    private CancellationTokenSource? _openAnimCts;
    private CancellationTokenSource? _stepAnimCts;
    private CancellationTokenSource? _logoFloatCts;

    private int _currentStep;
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

        _locationSearchTimer = new DispatcherTimer
        {
            Interval = TimeSpan.FromMilliseconds(280)
        };
        _locationSearchTimer.Tick += (_, _) =>
        {
            _locationSearchTimer.Stop();
            _ = SearchLocationsDebouncedAsync();
        };

        InitializeComponent();
        RenderOptions.SetTextRenderingMode(this, TextRenderingMode.Antialias);
        ConfigureWindow();
        SyncUiFromSettings();
        _ = RefreshStartupToggleAsync();
        SetStep(0, animate: false);

        _weatherService.WeatherUpdated += OnWeatherUpdated;
        Opened += (_, _) =>
        {
            PlayOpenAnimation();
            StartWelcomeLogoFloatAnimation();
        };
        Closed += OnWindowClosed;
    }

    private void ConfigureWindow()
    {
        try
        {
            using var iconStream = AssetLoader.Open(new Uri("avares://WinIsland/Assets/AppIcon.ico"));
            Icon = new WindowIcon(iconStream);
        }
        catch
        {
        }
    }

    private void OnTitleBarPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
        {
            BeginMoveDrag(e);
        }
    }

    private void PlayOpenAnimation()
    {
        AnimHelper.CancelAndReset(ref _openAnimCts);
        _openAnimCts = new CancellationTokenSource();
        var ct = _openAnimCts.Token;

        AnimHelper.EnsureTransforms(OnboardingRootGrid, out var tt, out var st, out _);
        _ = AnimHelper.RunPropertyAsync(tt, TranslateTransform.YProperty, -16d, 0d, 260, AnimHelper.EaseOutExpo, ct);
        _ = AnimHelper.RunPropertyAsync(st, ScaleTransform.ScaleXProperty, 0.95d, 1d, 260, AnimHelper.EaseOutExpo, ct);
        _ = AnimHelper.RunPropertyAsync(st, ScaleTransform.ScaleYProperty, 0.95d, 1d, 260, AnimHelper.EaseOutExpo, ct);
        _ = AnimHelper.RunPropertyAsync(OnboardingRootGrid, OpacityProperty, 0d, 1d, 220, AnimHelper.EaseOutExpo, ct);
    }

    private void StartWelcomeLogoFloatAnimation()
    {
        AnimHelper.CancelAndReset(ref _logoFloatCts);
        _logoFloatCts = new CancellationTokenSource();
        var ct = _logoFloatCts.Token;

        AnimHelper.EnsureTransforms(WelcomeLogoBadge, out _, out var st, out _);
        _ = RunLogoPulseLoopAsync(st, ct);
    }

    private static async Task RunLogoPulseLoopAsync(ScaleTransform st, CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            await AnimHelper.RunPropertyAsync(st, ScaleTransform.ScaleXProperty, 1d, 1.05d, 1300, AnimHelper.WaveEase, ct);
            await AnimHelper.RunPropertyAsync(st, ScaleTransform.ScaleYProperty, 1d, 1.05d, 1300, AnimHelper.WaveEase, ct);
            await AnimHelper.RunPropertyAsync(st, ScaleTransform.ScaleXProperty, 1.05d, 1d, 1300, AnimHelper.WaveEase, ct);
            await AnimHelper.RunPropertyAsync(st, ScaleTransform.ScaleYProperty, 1.05d, 1d, 1300, AnimHelper.WaveEase, ct);
        }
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

        BackButton.IsVisible = step > 0;
        SkipStepButton.Content = step == 4 ? "Pular" : "Pular etapa";
        NextButton.Content = step switch
        {
            0 => "Começar",
            4 => "Concluir",
            _ => "Continuar"
        };

        StackPanel[] panels = [Step0Panel, Step1Panel, Step2Panel, Step3Panel, Step4Panel];
        AnimHelper.CancelAndReset(ref _stepAnimCts);

        if (!animate || prevStep == step)
        {
            for (int i = 0; i < panels.Length; i++)
            {
                var p = panels[i];
                AnimHelper.EnsureTransforms(p, out var tt, out _, out _);
                tt.X = 0;
                p.Opacity = 1;
                p.IsVisible = i == step;
            }
            return;
        }

        _stepAnimCts = new CancellationTokenSource();
        var ct = _stepAnimCts.Token;
        bool forward = step > prevStep;
        StackPanel outgoing = panels[prevStep];
        StackPanel incoming = panels[step];

        _ = AnimateStepTransitionAsync(outgoing, incoming, forward, ct);
    }

    private static async Task AnimateStepTransitionAsync(
        StackPanel outgoing,
        StackPanel incoming,
        bool forward,
        CancellationToken ct)
    {
        AnimHelper.EnsureTransforms(outgoing, out var outTt, out _, out _);
        AnimHelper.EnsureTransforms(incoming, out var inTt, out _, out _);

        await Task.WhenAll(
            AnimHelper.RunPropertyAsync(outTt, TranslateTransform.XProperty, 0d, forward ? -28d : 28d, 120, AnimHelper.EaseOutCubic, ct),
            AnimHelper.RunPropertyAsync(outgoing, OpacityProperty, 1d, 0d, 110, AnimHelper.EaseOutCubic, ct));

        if (ct.IsCancellationRequested)
        {
            return;
        }

        outgoing.IsVisible = false;
        outTt.X = 0;
        outgoing.Opacity = 1;

        incoming.Opacity = 0;
        inTt.X = forward ? 32 : -32;
        incoming.IsVisible = true;

        await Task.WhenAll(
            AnimHelper.RunPropertyAsync(inTt, TranslateTransform.XProperty, inTt.X, 0d, 200, AnimHelper.EaseOutExpo, ct),
            AnimHelper.RunPropertyAsync(incoming, OpacityProperty, 0d, 1d, 180, AnimHelper.EaseOutExpo, ct));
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

    private void OnBackClick(object? sender, RoutedEventArgs e) => SetStep(_currentStep - 1, animate: true);

    private void OnSkipStepClick(object? sender, RoutedEventArgs e)
    {
        if (_currentStep >= 4)
        {
            CompleteOnboarding();
            return;
        }
        SetStep(_currentStep + 1, animate: true);
    }

    private void OnSkipAllClick(object? sender, RoutedEventArgs e) => CompleteOnboarding();

    private void OnNextClick(object? sender, RoutedEventArgs e)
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

    private void OnSelectPillStyleClick(object? sender, RoutedEventArgs e)
    {
        _settingsService.Update(s => s.AppearanceStyle = IslandAppearanceStyle.Pill);
        SyncUiFromSettings();
        PreviewAppearanceRequested?.Invoke();
    }

    private void OnSelectNotchStyleClick(object? sender, RoutedEventArgs e)
    {
        _settingsService.Update(s => s.AppearanceStyle = IslandAppearanceStyle.Notch);
        SyncUiFromSettings();
        PreviewAppearanceRequested?.Invoke();
    }

    private void OnSelectAnimOrbClick(object? sender, RoutedEventArgs e)
    {
        _settingsService.Update(s => s.AnimationStyle = IslandAnimationStyle.OrbDrop);
        SyncUiFromSettings();
    }

    private void OnSelectAnimSlideClick(object? sender, RoutedEventArgs e)
    {
        _settingsService.Update(s => s.AnimationStyle = IslandAnimationStyle.SmoothSlide);
        SyncUiFromSettings();
    }

    private void OnSelectAnimZoomClick(object? sender, RoutedEventArgs e)
    {
        _settingsService.Update(s => s.AnimationStyle = IslandAnimationStyle.ElasticZoom);
        SyncUiFromSettings();
    }

    private void OnAccentColorClick(object? sender, RoutedEventArgs e)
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

    private void OnAppearanceToggleChanged(object? sender, RoutedEventArgs e)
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

    private void OnContentToggleChanged(object? sender, RoutedEventArgs e)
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

    private void OnBehaviorToggleChanged(object? sender, RoutedEventArgs e)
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

    private async void OnStartWithWindowsClick(object? sender, RoutedEventArgs e)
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

    private async void OnNotificationPermissionsClick(object? sender, RoutedEventArgs e)
    {
        await _notificationService.RetryAccessAsync();
    }

    private void OnLocationBoxTextChanged(object? sender, TextChangedEventArgs e)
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

    private void OnLocationBoxKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            e.Handled = true;
            HideSuggestions();
            string loc = OnbWeatherLocationBox.Text?.Trim() ?? string.Empty;
            _settingsService.Update(s => s.WeatherLocation = loc);
            OnbWeatherStatusText.Text = string.IsNullOrWhiteSpace(loc) ? "Localização limpa." : $"Buscando clima para {loc}...";
            _ = _weatherService.RefreshForNewLocationAsync();
        }
    }

    private void OnSaveLocationClick(object? sender, RoutedEventArgs e)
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
            OnbWeatherSuggestionsCard.IsVisible = false;
            return;
        }

        var font = WeatherLocationUiHelper.UiFontFamily;
        foreach (var suggestion in suggestions)
        {
            var btn = WeatherLocationUiHelper.CreateSuggestionButton(
                suggestion,
                font,
                s => _ = SelectSuggestionAsync(s));
            OnbWeatherSuggestionsList.Children.Add(btn);
        }

        OnbWeatherSuggestionsCard.IsVisible = true;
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
        OnbWeatherSuggestionsCard.IsVisible = false;
    }

    private void OnWeatherUpdated(WeatherInfo info, string statusMessage)
    {
        if (!_isClosed)
        {
            OnbWeatherStatusText.Text = statusMessage;
        }
    }

    private void OnWindowClosed(object? sender, EventArgs args)
    {
        _isClosed = true;
        _locationSearchTimer.Stop();
        _locationSearchCts?.Cancel();
        _locationSearchCts?.Dispose();
        AnimHelper.CancelAndReset(ref _openAnimCts);
        AnimHelper.CancelAndReset(ref _stepAnimCts);
        AnimHelper.CancelAndReset(ref _logoFloatCts);
        _weatherService.WeatherUpdated -= OnWeatherUpdated;

        if (!_settingsService.Current.HasCompletedOnboarding)
        {
            _settingsService.Update(s => s.HasCompletedOnboarding = true);
            OnboardingFinished?.Invoke();
        }
    }
}
