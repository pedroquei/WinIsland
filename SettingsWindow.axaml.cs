using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Platform;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using WinIsland.Helpers;
using WinIsland.Models;
using WinIsland.Services;

namespace WinIsland;

internal sealed partial class SettingsWindow : Window
{
    private static readonly SolidColorBrush TabActiveTextBrush = new(Color.FromArgb(0xFF, 0xFF, 0xFF, 0xFF));
    private static readonly SolidColorBrush TabInactiveTextBrush = new(Color.FromArgb(0xFF, 0xA1, 0xA1, 0xAA));
    private static readonly SolidColorBrush SegmentActiveBgBrush = new(Color.FromArgb(0x32, 0xFF, 0xFF, 0xFF));
    private static readonly SolidColorBrush SegmentInactiveBgBrush = new(Color.FromArgb(0x14, 0xFF, 0xFF, 0xFF));
    private static readonly SolidColorBrush SegmentActiveBorderBrush = new(Color.FromArgb(0x55, 0xFF, 0xFF, 0xFF));
    private static readonly SolidColorBrush SegmentInactiveBorderBrush = new(Color.FromArgb(0x20, 0xFF, 0xFF, 0xFF));

    private readonly SettingsService _settingsService;
    private readonly WeatherService _weatherService;
    private readonly SystemEventsService _systemEventsService;
    private readonly NotificationService _notificationService;
    private readonly DispatcherTimer _locationSearchTimer;
    private CancellationTokenSource? _locationSearchCts;
    private CancellationTokenSource? _openAnimCts;
    private CancellationTokenSource? _tabAnimCts;

    private int _activeTabIndex;
    private bool _isSyncingUi;
    private bool _isSyncingStartupUi;
    private bool _isClosed;

    public event Action? AppearanceInteraction;
    public event Action? AnimationStyleSelected;
    public event Action? HandleInteraction;

    public SettingsWindow(
        SettingsService settingsService,
        WeatherService weatherService,
        SystemEventsService systemEventsService,
        NotificationService notificationService)
    {
        _settingsService = settingsService;
        _weatherService = weatherService;
        _systemEventsService = systemEventsService;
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
        SetActiveSettingsTab(0, animate: false);
        SyncUiFromState();
        _ = RefreshStartupStateAsync();

        _weatherService.WeatherUpdated += OnWeatherUpdated;
        _settingsService.SettingsChanged += OnSettingsChanged;
        Opened += (_, _) => PlayOpenAnimation();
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

    private void OnSettingsChanged(IslandSettings _)
    {
        if (!_isClosed)
        {
            SyncUiFromState();
        }
    }

    private void OnWeatherUpdated(WeatherInfo _, string statusMessage)
    {
        if (!_isClosed)
        {
            WeatherStatusText.Text = statusMessage;
        }
    }

    private void SyncUiFromState()
    {
        _isSyncingUi = true;
        try
        {
            var s = _settingsService.Current;

            ShowMediaToggle.IsChecked = s.ShowMedia;
            ShowNotificationsToggle.IsChecked = s.ShowNotifications;

            if (!string.Equals(WeatherLocationBox.Text, s.WeatherLocation, StringComparison.Ordinal))
            {
                WeatherLocationBox.Text = s.WeatherLocation ?? string.Empty;
            }
            WeatherStatusText.Text = _weatherService.LastStatusMessage;

            EventPowerToggle.IsChecked = s.EventPowerCharger;
            EventEnergySaverToggle.IsChecked = s.EventEnergySaver;
            EventInternetToggle.IsChecked = s.EventInternetStatus;
            EventLowBatteryToggle.IsChecked = s.EventLowBattery;
            EventBluetoothToggle.IsChecked = s.EventBluetooth;
            EventAudioToggle.IsChecked = s.EventAudioDevice;

            AlwaysVisibleToggle.IsChecked = s.AlwaysVisible;
            ShowTriggerHandleToggle.IsChecked = s.ShowTriggerHandle;
            HandleWidthSlider.Value = Math.Clamp(Math.Round(s.TriggerHandleWidthPx), 100.0, 440.0);
            HandleWidthValueText.Text = $"{(int)Math.Round(HandleWidthSlider.Value)} px";
            HandleHeightSlider.Value = Math.Clamp(Math.Round(s.TriggerHandleHeightPx), 6.0, 36.0);
            HandleHeightValueText.Text = $"{(int)Math.Round(HandleHeightSlider.Value)} px";
            EnableBlurToggle.IsChecked = s.EnableBlur;

            BlurIntensitySlider.Value = Math.Clamp(Math.Round(s.BlurIntensityPercent), 10.0, 100.0);
            BlurIntensityValueText.Text = $"{(int)Math.Round(BlurIntensitySlider.Value)}%";
            BlurIntensitySlider.IsEnabled = s.EnableBlur;
            BlurIntensityRow.Opacity = s.EnableBlur ? 1.0 : 0.45;

            double transparency = Math.Clamp(Math.Round(100.0 - s.OpacityPercent), 0.0, 80.0);
            OpacitySlider.Value = transparency;
            OpacityValueText.Text = $"{(int)transparency}%";

            PillWidthSlider.Value = Math.Clamp(Math.Round(s.PillWidthPx), 220.0, 380.0);
            PillWidthValueText.Text = $"{(int)Math.Round(PillWidthSlider.Value)} px";

            PillHeightSlider.Value = Math.Clamp(Math.Round(s.PillHeightPx), 44.0, 76.0);
            PillHeightValueText.Text = $"{(int)Math.Round(PillHeightSlider.Value)} px";

            ShowBorderToggle.IsChecked = s.ShowBorder;
            double borderTrans = Math.Clamp(Math.Round(100.0 - s.BorderOpacityPercent), 0.0, 95.0);
            BorderTransparencySlider.Value = borderTrans;
            BorderTransparencyValueText.Text = $"{(int)borderTrans}%";
            BorderTransparencySlider.IsEnabled = s.ShowBorder;
            BorderTransparencyRow.Opacity = s.ShowBorder ? 1.0 : 0.45;

            ShowShadowToggle.IsChecked = s.ShowShadow;
            HideControlShortcutLabelsToggle.IsChecked = s.HideControlShortcutLabels;
            string resolvedFolder = VoiceRecorderService.ResolveFolder(s.VoiceRecordingFolder);
            if (!string.Equals(VoiceRecordingPathBox.Text, resolvedFolder, StringComparison.Ordinal))
            {
                VoiceRecordingPathBox.Text = resolvedFolder;
            }
            ShadowIntensitySlider.Value = Math.Clamp(Math.Round(s.ShadowOpacityPercent), 10.0, 100.0);
            ShadowIntensityValueText.Text = $"{(int)Math.Round(ShadowIntensitySlider.Value)}%";
            ShadowIntensitySlider.IsEnabled = s.ShowShadow;
            ShadowIntensityRow.Opacity = s.ShowShadow ? 1.0 : 0.45;

            SetSegmentSelected(StylePillButton, s.AppearanceStyle == IslandAppearanceStyle.Pill);
            SetSegmentSelected(StyleNotchButton, s.AppearanceStyle == IslandAppearanceStyle.Notch);

            SetSegmentSelected(AnimOrbButton, s.AnimationStyle == IslandAnimationStyle.OrbDrop);
            SetSegmentSelected(AnimSlideButton, s.AnimationStyle == IslandAnimationStyle.SmoothSlide);
            SetSegmentSelected(AnimZoomButton, s.AnimationStyle == IslandAnimationStyle.ElasticZoom);

            SetSegmentSelected(Alert3sButton, s.AlertDurationSeconds == 3);
            SetSegmentSelected(Alert5sButton, s.AlertDurationSeconds == 5);
            SetSegmentSelected(Alert8sButton, s.AlertDurationSeconds == 8);

            HideIslandDuringStatusAlertToggle.IsChecked = s.HideIslandDuringStatusAlert;
            SetSegmentSelected(StatusAlert3sButton, s.StatusAlertDurationSeconds == 3);
            SetSegmentSelected(StatusAlert5sButton, s.StatusAlertDurationSeconds == 5);
            SetSegmentSelected(StatusAlert8sButton, s.StatusAlertDurationSeconds == 8);

            UseWallpaperAccentToggle.IsChecked = s.UseWallpaperAccentColor;
            UseMediaThemeToggle.IsChecked = s.UseMediaThemeForAccent;

            ControlIconColorStyle effectiveIconStyle = s.ApplyAccentToControlIcons
                ? ControlIconColorStyle.Accent
                : s.ControlIconColorStyle;
            SetSegmentSelected(CtrlIconStyleMultiButton, effectiveIconStyle == ControlIconColorStyle.Multicolor);
            SetSegmentSelected(CtrlIconStyleMonoButton, effectiveIconStyle == ControlIconColorStyle.Monochrome);
            SetSegmentSelected(CtrlIconStyleAccentButton, effectiveIconStyle == ControlIconColorStyle.Accent);

            foreach (var child in AccentColorPanel.Children)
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
            AccentColorPanel.Opacity = (s.UseWallpaperAccentColor || s.UseMediaThemeForAccent) ? 0.55 : 1.0;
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

    private void OnSettingToggleChanged(object? sender, RoutedEventArgs e)
    {
        if (_isSyncingUi)
        {
            return;
        }

        bool isBlurToggle = ReferenceEquals(sender, EnableBlurToggle);
        bool isBorderToggle = ReferenceEquals(sender, ShowBorderToggle);
        bool isShadowToggle = ReferenceEquals(sender, ShowShadowToggle);
        bool isShortcutLabelToggle = ReferenceEquals(sender, HideControlShortcutLabelsToggle);
        bool isHandleToggle = ReferenceEquals(sender, ShowTriggerHandleToggle);
        bool isAccentSwitch = ReferenceEquals(sender, UseWallpaperAccentToggle) ||
                              ReferenceEquals(sender, UseMediaThemeToggle);

        _settingsService.Update(s =>
        {
            s.ShowMedia = ShowMediaToggle.IsChecked == true;
            s.ShowNotifications = ShowNotificationsToggle.IsChecked == true;
            s.EventPowerCharger = EventPowerToggle.IsChecked == true;
            s.EventEnergySaver = EventEnergySaverToggle.IsChecked == true;
            s.EventInternetStatus = EventInternetToggle.IsChecked == true;
            s.EventLowBattery = EventLowBatteryToggle.IsChecked == true;
            s.EventBluetooth = EventBluetoothToggle.IsChecked == true;
            s.EventAudioDevice = EventAudioToggle.IsChecked == true;
            s.HideIslandDuringStatusAlert = HideIslandDuringStatusAlertToggle.IsChecked == true;
            s.AlwaysVisible = AlwaysVisibleToggle.IsChecked == true;
            s.ShowTriggerHandle = ShowTriggerHandleToggle.IsChecked == true;
            s.EnableBlur = EnableBlurToggle.IsChecked == true;
            s.ShowBorder = ShowBorderToggle.IsChecked == true;
            s.ShowShadow = ShowShadowToggle.IsChecked == true;
            s.HideControlShortcutLabels = HideControlShortcutLabelsToggle.IsChecked == true;
            s.UseWallpaperAccentColor = UseWallpaperAccentToggle.IsChecked == true;
            s.UseMediaThemeForAccent = UseMediaThemeToggle.IsChecked == true;
        });

        if (isHandleToggle)
        {
            HandleInteraction?.Invoke();
        }
        else if (isBlurToggle || isBorderToggle || isShadowToggle || isShortcutLabelToggle || isAccentSwitch)
        {
            AppearanceInteraction?.Invoke();
        }
    }

    private void OnLocationBoxTextChanged(object? sender, TextChangedEventArgs e)
    {
        if (_isSyncingUi || _isClosed)
        {
            return;
        }

        string query = WeatherLocationBox.Text?.Trim() ?? string.Empty;
        _locationSearchTimer.Stop();
        _locationSearchCts?.Cancel();

        if (query.Length < 2)
        {
            HideSuggestions();
            return;
        }

        _locationSearchTimer.Start();
    }

    private async Task SearchLocationsDebouncedAsync()
    {
        string query = WeatherLocationBox.Text?.Trim() ?? string.Empty;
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
            !string.Equals(WeatherLocationBox.Text?.Trim(), query, StringComparison.Ordinal))
        {
            return;
        }

        RenderLocationSuggestions(results);
    }

    private void RenderLocationSuggestions(IReadOnlyList<LocationSuggestion> suggestions)
    {
        WeatherSuggestionsList.Children.Clear();
        if (suggestions.Count == 0)
        {
            WeatherSuggestionsCard.IsVisible = false;
            return;
        }

        var font = WeatherLocationUiHelper.UiFontFamily;
        foreach (var suggestion in suggestions)
        {
            var itemBtn = WeatherLocationUiHelper.CreateSuggestionButton(
                suggestion,
                font,
                s => _ = SelectSuggestionAsync(s));
            WeatherSuggestionsList.Children.Add(itemBtn);
        }

        WeatherSuggestionsCard.IsVisible = true;
    }

    private async Task SelectSuggestionAsync(LocationSuggestion suggestion)
    {
        _locationSearchTimer.Stop();
        _locationSearchCts?.Cancel();
        HideSuggestions();

        _isSyncingUi = true;
        try
        {
            WeatherLocationBox.Text = suggestion.DisplayName;
        }
        finally
        {
            _isSyncingUi = false;
        }

        WeatherStatusText.Text = $"Buscando clima para {suggestion.DisplayName}...";
        await _weatherService.SelectLocationAsync(suggestion);
    }

    private void HideSuggestions()
    {
        WeatherSuggestionsList.Children.Clear();
        WeatherSuggestionsCard.IsVisible = false;
    }

    private void OnLocationBoxKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            e.Handled = true;
            HideSuggestions();
            SaveWeatherLocation(WeatherLocationBox.Text?.Trim() ?? string.Empty);
        }
        else if (e.Key == Key.Escape)
        {
            e.Handled = true;
            HideSuggestions();
        }
    }

    private void OnSaveLocationClick(object? sender, RoutedEventArgs e)
    {
        HideSuggestions();
        SaveWeatherLocation(WeatherLocationBox.Text?.Trim() ?? string.Empty);
    }

    private void OnClearLocationClick(object? sender, RoutedEventArgs e)
    {
        HideSuggestions();
        _isSyncingUi = true;
        try
        {
            WeatherLocationBox.Text = string.Empty;
        }
        finally
        {
            _isSyncingUi = false;
        }
        SaveWeatherLocation(string.Empty);
    }

    private void SaveWeatherLocation(string loc)
    {
        _locationSearchTimer.Stop();
        _locationSearchCts?.Cancel();
        _settingsService.Update(s => s.WeatherLocation = loc);
        WeatherStatusText.Text = string.IsNullOrWhiteSpace(loc)
            ? "Defina sua cidade para mostrar a temperatura no relógio"
            : $"Buscando clima para {loc}...";

        _ = _weatherService.RefreshForNewLocationAsync();
    }

    private void OnSelectPillStyleClick(object? sender, RoutedEventArgs e)
    {
        _settingsService.Update(s => s.AppearanceStyle = IslandAppearanceStyle.Pill);
        AppearanceInteraction?.Invoke();
    }

    private void OnSelectNotchStyleClick(object? sender, RoutedEventArgs e)
    {
        _settingsService.Update(s => s.AppearanceStyle = IslandAppearanceStyle.Notch);
        AppearanceInteraction?.Invoke();
    }

    private void OnSelectAnimOrbClick(object? sender, RoutedEventArgs e)
    {
        _settingsService.Update(s => s.AnimationStyle = IslandAnimationStyle.OrbDrop);
        AnimationStyleSelected?.Invoke();
    }

    private void OnSelectAnimSlideClick(object? sender, RoutedEventArgs e)
    {
        _settingsService.Update(s => s.AnimationStyle = IslandAnimationStyle.SmoothSlide);
        AnimationStyleSelected?.Invoke();
    }

    private void OnSelectAnimZoomClick(object? sender, RoutedEventArgs e)
    {
        _settingsService.Update(s => s.AnimationStyle = IslandAnimationStyle.ElasticZoom);
        AnimationStyleSelected?.Invoke();
    }

    public void PlayOpenAnimation()
    {
        if (_isClosed)
        {
            return;
        }

        AnimHelper.CancelAndReset(ref _openAnimCts);
        _openAnimCts = new CancellationTokenSource();
        var ct = _openAnimCts.Token;

        AnimHelper.EnsureTransforms(SettingsRootGrid, out var tt, out var st, out _);
        _ = AnimHelper.RunPropertyAsync(tt, TranslateTransform.YProperty, -14d, 0d, 240, AnimHelper.EaseOutExpo, ct);
        _ = AnimHelper.RunPropertyAsync(st, ScaleTransform.ScaleXProperty, 0.95d, 1d, 240, AnimHelper.EaseOutExpo, ct);
        _ = AnimHelper.RunPropertyAsync(st, ScaleTransform.ScaleYProperty, 0.95d, 1d, 240, AnimHelper.EaseOutExpo, ct);
        _ = AnimHelper.RunPropertyAsync(SettingsRootGrid, OpacityProperty, 0d, 1d, 200, AnimHelper.EaseOutExpo, ct);
    }

    private void OnSelectSettingsTabClick(object? sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: string idxStr } && int.TryParse(idxStr, out int idx))
        {
            SetActiveSettingsTab(idx, animate: true);
        }
    }

    private void SetActiveSettingsTab(int index, bool animate)
    {
        index = Math.Clamp(index, 0, 3);
        int prevIndex = _activeTabIndex;
        _activeTabIndex = index;

        SetSegmentSelected(TabGeneralButton, index == 0);
        SetSegmentSelected(TabAppearanceButton, index == 1);
        SetSegmentSelected(TabControlButton, index == 2);
        SetSegmentSelected(TabEventsButton, index == 3);

        StackPanel[] panels = [TabGeneralPanel, TabAppearancePanel, TabControlPanel, TabEventsPanel];
        AnimHelper.CancelAndReset(ref _tabAnimCts);

        if (!animate || prevIndex == index)
        {
            for (int i = 0; i < panels.Length; i++)
            {
                var p = panels[i];
                AnimHelper.EnsureTransforms(p, out var tt, out _, out _);
                tt.X = 0;
                p.Opacity = 1;
                p.IsVisible = i == index;
            }
            return;
        }

        _tabAnimCts = new CancellationTokenSource();
        var ct = _tabAnimCts.Token;
        bool forward = index > prevIndex;
        StackPanel outgoing = panels[prevIndex];
        StackPanel incoming = panels[index];

        _ = AnimateTabTransitionAsync(outgoing, incoming, forward, ct);
    }

    private static async Task AnimateTabTransitionAsync(
        StackPanel outgoing,
        StackPanel incoming,
        bool forward,
        CancellationToken ct)
    {
        AnimHelper.EnsureTransforms(outgoing, out var outTt, out _, out _);
        AnimHelper.EnsureTransforms(incoming, out var inTt, out _, out _);

        await Task.WhenAll(
            AnimHelper.RunPropertyAsync(outTt, TranslateTransform.XProperty, 0d, forward ? -24d : 24d, 110, AnimHelper.EaseOutCubic, ct),
            AnimHelper.RunPropertyAsync(outgoing, OpacityProperty, 1d, 0d, 100, AnimHelper.EaseOutCubic, ct));

        if (ct.IsCancellationRequested)
        {
            return;
        }

        outgoing.IsVisible = false;
        outTt.X = 0;
        outgoing.Opacity = 1;

        incoming.Opacity = 0;
        inTt.X = forward ? 26 : -26;
        incoming.IsVisible = true;

        await Task.WhenAll(
            AnimHelper.RunPropertyAsync(inTt, TranslateTransform.XProperty, inTt.X, 0d, 180, AnimHelper.EaseOutExpo, ct),
            AnimHelper.RunPropertyAsync(incoming, OpacityProperty, 0d, 1d, 160, AnimHelper.EaseOutExpo, ct));
    }

    private void OnSelectCtrlIconStyleClick(object? sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: string tagStr } && int.TryParse(tagStr, out int val))
        {
            var style = Enum.IsDefined(typeof(ControlIconColorStyle), val)
                ? (ControlIconColorStyle)val
                : ControlIconColorStyle.Multicolor;
            _settingsService.Update(s =>
            {
                s.ControlIconColorStyle = style;
                s.ApplyAccentToControlIcons = style == ControlIconColorStyle.Accent;
            });
            AppearanceInteraction?.Invoke();
        }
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
            AppearanceInteraction?.Invoke();
        }
    }

    private void OnBlurIntensitySliderChanged(object? sender, RangeBaseValueChangedEventArgs e)
    {
        if (_isSyncingUi || BlurIntensityValueText is null)
        {
            return;
        }

        double val = Math.Clamp(Math.Round(e.NewValue), 10.0, 100.0);
        BlurIntensityValueText.Text = $"{(int)val}%";
        _settingsService.Update(s => s.BlurIntensityPercent = val);
        AppearanceInteraction?.Invoke();
    }

    private void OnOpacitySliderChanged(object? sender, RangeBaseValueChangedEventArgs e)
    {
        if (_isSyncingUi || OpacityValueText is null)
        {
            return;
        }

        double transparency = Math.Clamp(Math.Round(e.NewValue), 0.0, 80.0);
        OpacityValueText.Text = $"{(int)transparency}%";
        _settingsService.Update(s => s.OpacityPercent = 100.0 - transparency);
        AppearanceInteraction?.Invoke();
    }

    private void OnPillWidthSliderChanged(object? sender, RangeBaseValueChangedEventArgs e)
    {
        if (_isSyncingUi || PillWidthValueText is null)
        {
            return;
        }

        double w = Math.Clamp(Math.Round(e.NewValue), 220.0, 380.0);
        PillWidthValueText.Text = $"{(int)w} px";
        _settingsService.Update(s => s.PillWidthPx = w);
        AppearanceInteraction?.Invoke();
    }

    private void OnPillHeightSliderChanged(object? sender, RangeBaseValueChangedEventArgs e)
    {
        if (_isSyncingUi || PillHeightValueText is null)
        {
            return;
        }

        double h = Math.Clamp(Math.Round(e.NewValue), 44.0, 76.0);
        PillHeightValueText.Text = $"{(int)h} px";
        _settingsService.Update(s => s.PillHeightPx = h);
        AppearanceInteraction?.Invoke();
    }

    private void OnBorderTransparencySliderChanged(object? sender, RangeBaseValueChangedEventArgs e)
    {
        if (_isSyncingUi || BorderTransparencyValueText is null)
        {
            return;
        }

        double transparency = Math.Clamp(Math.Round(e.NewValue), 0.0, 95.0);
        BorderTransparencyValueText.Text = $"{(int)transparency}%";
        _settingsService.Update(s => s.BorderOpacityPercent = 100.0 - transparency);
        AppearanceInteraction?.Invoke();
    }

    private void OnShadowIntensitySliderChanged(object? sender, RangeBaseValueChangedEventArgs e)
    {
        if (_isSyncingUi || ShadowIntensityValueText is null)
        {
            return;
        }

        double intensity = Math.Clamp(Math.Round(e.NewValue), 10.0, 100.0);
        ShadowIntensityValueText.Text = $"{(int)intensity}%";
        _settingsService.Update(s => s.ShadowOpacityPercent = intensity);
        AppearanceInteraction?.Invoke();
    }

    private void OnHandleWidthSliderChanged(object? sender, RangeBaseValueChangedEventArgs e)
    {
        if (_isSyncingUi || HandleWidthValueText is null)
        {
            return;
        }

        double w = Math.Clamp(Math.Round(e.NewValue), 100.0, 440.0);
        HandleWidthValueText.Text = $"{(int)w} px";
        _settingsService.Update(s => s.TriggerHandleWidthPx = w);
        HandleInteraction?.Invoke();
    }

    private void OnHandleHeightSliderChanged(object? sender, RangeBaseValueChangedEventArgs e)
    {
        if (_isSyncingUi || HandleHeightValueText is null)
        {
            return;
        }

        double h = Math.Clamp(Math.Round(e.NewValue), 6.0, 36.0);
        HandleHeightValueText.Text = $"{(int)h} px";
        _settingsService.Update(s => s.TriggerHandleHeightPx = h);
        HandleInteraction?.Invoke();
    }

    private void OnSelectAlertDurationClick(object? sender, RoutedEventArgs e)
    {
        if (sender is Control { Tag: string raw } && int.TryParse(raw, out int secs))
        {
            _settingsService.Update(s => s.AlertDurationSeconds = secs);
        }
    }

    private void OnSelectStatusAlertDurationClick(object? sender, RoutedEventArgs e)
    {
        if (sender is Control { Tag: string raw } && int.TryParse(raw, out int secs))
        {
            _settingsService.Update(s => s.StatusAlertDurationSeconds = secs);
        }
    }

    private async Task RefreshStartupStateAsync()
    {
        var status = await StartupService.GetStatusAsync();
        if (!_isClosed)
        {
            ApplyStartupStatusToUi(status);
        }
    }

    private void ApplyStartupStatusToUi(StartupStatusInfo status)
    {
        _isSyncingStartupUi = true;
        try
        {
            StartWithWindowsToggle.IsChecked = status.IsEnabled;
            StartWithWindowsToggle.IsEnabled = !status.IsBlockedByPolicy;

            bool hasWarning = !string.IsNullOrWhiteSpace(status.WarningMessage);
            StartupWarningPanel.IsVisible = hasWarning;
            StartupWarningText.Text = status.WarningMessage ?? string.Empty;
            OpenStartupSettingsButton.IsVisible = status.IsBlockedByUser;
        }
        finally
        {
            _isSyncingStartupUi = false;
        }
    }

    private async void OnStartWithWindowsClick(object? sender, RoutedEventArgs e)
    {
        if (_isSyncingStartupUi)
        {
            return;
        }

        bool wantEnable = StartWithWindowsToggle.IsChecked == true;
        StartWithWindowsToggle.IsEnabled = false;
        try
        {
            var status = await StartupService.SetEnabledAsync(wantEnable);
            if (!_isClosed)
            {
                ApplyStartupStatusToUi(status);
            }
        }
        finally
        {
            if (!_isClosed)
            {
                StartWithWindowsToggle.IsEnabled = true;
            }
        }
    }

    private void OnOpenStartupSettingsClick(object? sender, RoutedEventArgs e)
    {
        _ = StartupService.OpenWindowsStartupSettingsAsync();
    }

    private void OnTestEventClick(object? sender, RoutedEventArgs e)
    {
        _systemEventsService.EmitDemoEvent();
    }

    private void OnTestNotificationClick(object? sender, RoutedEventArgs e)
    {
        _notificationService.EmitDemoNotification();
    }

    private void OnNotificationPermissionsClick(object? sender, RoutedEventArgs e)
    {
        _ = _notificationService.RetryAccessAsync();
    }

    private void OnVoiceRecordingPathLostFocus(object? sender, RoutedEventArgs e)
    {
        if (_isSyncingUi || _isClosed)
        {
            return;
        }

        string raw = VoiceRecordingPathBox.Text?.Trim() ?? string.Empty;
        string normalized = string.IsNullOrWhiteSpace(raw) ? string.Empty : raw;
        _settingsService.Update(s => s.VoiceRecordingFolder = normalized);
    }

    private async void OnBrowseVoiceFolderClick(object? sender, RoutedEventArgs e)
    {
        try
        {
            var folders = await StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions
            {
                Title = "Selecionar pasta para gravações",
                AllowMultiple = false
            });
            if (folders.Count > 0 && folders[0].TryGetLocalPath() is string localPath && !string.IsNullOrWhiteSpace(localPath))
            {
                _settingsService.Update(s => s.VoiceRecordingFolder = localPath);
            }
        }
        catch
        {
        }
    }

    private void OnResetVoiceFolderClick(object? sender, RoutedEventArgs e)
    {
        _settingsService.Update(s => s.VoiceRecordingFolder = string.Empty);
    }

    private void OnWindowClosed(object? sender, EventArgs args)
    {
        _isClosed = true;
        _locationSearchTimer.Stop();
        _locationSearchCts?.Cancel();
        _locationSearchCts?.Dispose();
        AnimHelper.CancelAndReset(ref _openAnimCts);
        AnimHelper.CancelAndReset(ref _tabAnimCts);
        _weatherService.WeatherUpdated -= OnWeatherUpdated;
        _settingsService.SettingsChanged -= OnSettingsChanged;
    }
}
