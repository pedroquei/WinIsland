using System.Numerics;
using Microsoft.UI;
using Microsoft.UI.Composition;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Hosting;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Windows.Graphics;
using Windows.Storage.Pickers;
using Windows.UI;
using WinIsland.Helpers;
using WinIsland.Models;
using WinIsland.Services;
using WinRT.Interop;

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
    private readonly DispatcherQueueTimer _locationSearchTimer;
    private readonly Compositor _compositor;
    private CancellationTokenSource? _locationSearchCts;

    private int _activeTabIndex;
    private int _tabAnimSeq;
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

        _locationSearchTimer = DispatcherQueue.CreateTimer();
        _locationSearchTimer.Interval = TimeSpan.FromMilliseconds(280);
        _locationSearchTimer.IsRepeating = false;
        _locationSearchTimer.Tick += (_, _) => _ = SearchLocationsDebouncedAsync();

        InitializeComponent();

        _compositor = ElementCompositionPreview.GetElementVisual(TabGeneralPanel).Compositor;
        ElementCompositionPreview.SetIsTranslationEnabled(SettingsRootGrid, true);
        foreach (UIElement p in new UIElement[] { TabGeneralPanel, TabAppearancePanel, TabControlPanel, TabEventsPanel })
        {
            ElementCompositionPreview.SetIsTranslationEnabled(p, true);
        }

        SystemBackdrop = new MicaBackdrop();
        ConfigureWindow();
        SetActiveSettingsTab(0, animate: false);
        SyncUiFromState();
        PlayOpenAnimation();
        _ = RefreshStartupStateAsync();

        _weatherService.WeatherUpdated += OnWeatherUpdated;
        _settingsService.SettingsChanged += OnSettingsChanged;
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

        const int width = 520;
        const int height = 700;
        AppWindow.Resize(new SizeInt32(width, height));

        var display = DisplayArea.GetFromWindowId(AppWindow.Id, DisplayAreaFallback.Primary);
        var workArea = display.WorkArea;
        int x = workArea.X + Math.Max(0, (workArea.Width - width) / 2);
        int y = workArea.Y + Math.Max(0, (workArea.Height - height) / 2);
        AppWindow.Move(new PointInt32(x, y));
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

            ApplyAccentToControlIconsToggle.IsChecked = s.ApplyAccentToControlIcons;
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

    private void OnSettingToggleChanged(object sender, RoutedEventArgs e)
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
        bool isAccentSwitch = ReferenceEquals(sender, ApplyAccentToControlIconsToggle) ||
                              ReferenceEquals(sender, UseWallpaperAccentToggle) ||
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

            bool applyToCtrl = ApplyAccentToControlIconsToggle.IsChecked == true;
            if (ReferenceEquals(sender, ApplyAccentToControlIconsToggle))
            {
                s.ApplyAccentToControlIcons = applyToCtrl;
                s.ControlIconColorStyle = applyToCtrl
                    ? ControlIconColorStyle.Accent
                    : (s.ControlIconColorStyle == ControlIconColorStyle.Accent
                        ? ControlIconColorStyle.Multicolor
                        : s.ControlIconColorStyle);
            }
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

    private void OnLocationBoxTextChanged(object sender, TextChangedEventArgs e)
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
            WeatherSuggestionsCard.Visibility = Visibility.Collapsed;
            return;
        }

        var font = Application.Current.Resources["PoppinsRegular"] as FontFamily;
        foreach (var suggestion in suggestions)
        {
            var itemBtn = WeatherLocationUiHelper.CreateSuggestionButton(
                suggestion,
                font,
                s => _ = SelectSuggestionAsync(s));
            WeatherSuggestionsList.Children.Add(itemBtn);
        }

        WeatherSuggestionsCard.Visibility = Visibility.Visible;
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
        WeatherSuggestionsCard.Visibility = Visibility.Collapsed;
    }

    private void OnLocationBoxKeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key == Windows.System.VirtualKey.Enter)
        {
            e.Handled = true;
            HideSuggestions();
            SaveWeatherLocation(WeatherLocationBox.Text?.Trim() ?? string.Empty);
        }
        else if (e.Key == Windows.System.VirtualKey.Escape)
        {
            e.Handled = true;
            HideSuggestions();
        }
    }

    private void OnSaveLocationClick(object sender, RoutedEventArgs e)
    {
        HideSuggestions();
        SaveWeatherLocation(WeatherLocationBox.Text?.Trim() ?? string.Empty);
    }

    private void OnClearLocationClick(object sender, RoutedEventArgs e)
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

    private void OnSelectPillStyleClick(object sender, RoutedEventArgs e)
    {
        _settingsService.Update(s => s.AppearanceStyle = IslandAppearanceStyle.Pill);
        AppearanceInteraction?.Invoke();
    }

    private void OnSelectNotchStyleClick(object sender, RoutedEventArgs e)
    {
        _settingsService.Update(s => s.AppearanceStyle = IslandAppearanceStyle.Notch);
        AppearanceInteraction?.Invoke();
    }

    private void OnSelectAnimOrbClick(object sender, RoutedEventArgs e)
    {
        _settingsService.Update(s => s.AnimationStyle = IslandAnimationStyle.OrbDrop);
        AnimationStyleSelected?.Invoke();
    }

    private void OnSelectAnimSlideClick(object sender, RoutedEventArgs e)
    {
        _settingsService.Update(s => s.AnimationStyle = IslandAnimationStyle.SmoothSlide);
        AnimationStyleSelected?.Invoke();
    }

    private void OnSelectAnimZoomClick(object sender, RoutedEventArgs e)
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

        var rootVisual = ElementCompositionPreview.GetElementVisual(SettingsRootGrid);
        float w = (float)(SettingsRootGrid.ActualWidth > 1 ? SettingsRootGrid.ActualWidth : 520);
        float h = (float)(SettingsRootGrid.ActualHeight > 1 ? SettingsRootGrid.ActualHeight : 700);
        rootVisual.CenterPoint = new Vector3(w / 2f, h / 2f, 0f);

        rootVisual.StopAnimation("Translation");
        rootVisual.StopAnimation(nameof(Visual.Scale));
        rootVisual.StopAnimation(nameof(Visual.Opacity));

        rootVisual.Properties.InsertVector3("Translation", new Vector3(0f, -18f, 0f));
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
        opacityAnim.Duration = TimeSpan.FromMilliseconds(210);

        rootVisual.StartAnimation("Translation", slideSpring);
        rootVisual.StartAnimation(nameof(Visual.Scale), scaleSpring);
        rootVisual.StartAnimation(nameof(Visual.Opacity), opacityAnim);
    }

    private void OnSelectSettingsTabClick(object sender, RoutedEventArgs e)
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
        if (!animate || prevIndex == index)
        {
            ++_tabAnimSeq;
            for (int i = 0; i < panels.Length; i++)
            {
                var p = panels[i];
                var v = ElementCompositionPreview.GetElementVisual(p);
                v.StopAnimation("Translation");
                v.StopAnimation(nameof(Visual.Opacity));
                v.Properties.InsertVector3("Translation", Vector3.Zero);
                v.Opacity = 1f;
                p.Visibility = i == index ? Visibility.Visible : Visibility.Collapsed;
            }
            return;
        }

        int seq = ++_tabAnimSeq;
        bool forward = index > prevIndex;
        StackPanel outgoing = panels[prevIndex];
        StackPanel incoming = panels[index];

        var outVisual = ElementCompositionPreview.GetElementVisual(outgoing);
        var inVisual = ElementCompositionPreview.GetElementVisual(incoming);

        outVisual.StopAnimation("Translation");
        outVisual.StopAnimation(nameof(Visual.Opacity));
        var easeOut = _compositor.CreateCubicBezierEasingFunction(new Vector2(0.4f, 0f), new Vector2(0.2f, 1f));
        var outSlide = _compositor.CreateVector3KeyFrameAnimation();
        outSlide.InsertKeyFrame(1f, new Vector3(forward ? -24f : 24f, 0f, 0f), easeOut);
        outSlide.Duration = TimeSpan.FromMilliseconds(120);

        var outOpacity = _compositor.CreateScalarKeyFrameAnimation();
        outOpacity.InsertKeyFrame(1f, 0f, easeOut);
        outOpacity.Duration = TimeSpan.FromMilliseconds(110);

        var batch = _compositor.CreateScopedBatch(CompositionBatchTypes.Animation);
        outVisual.StartAnimation("Translation", outSlide);
        outVisual.StartAnimation(nameof(Visual.Opacity), outOpacity);
        batch.End();

        batch.Completed += (_, _) =>
        {
            if (seq == _tabAnimSeq)
            {
                outgoing.Visibility = Visibility.Collapsed;
                outVisual.Properties.InsertVector3("Translation", Vector3.Zero);
                outVisual.Opacity = 1f;
            }
        };

        incoming.Visibility = Visibility.Visible;
        inVisual.StopAnimation("Translation");
        inVisual.StopAnimation(nameof(Visual.Opacity));
        inVisual.Properties.InsertVector3("Translation", new Vector3(forward ? 28f : -28f, 0f, 0f));
        inVisual.Opacity = 0f;

        var inSlideSpring = _compositor.CreateSpringVector3Animation();
        inSlideSpring.FinalValue = Vector3.Zero;
        inSlideSpring.DampingRatio = 0.80f;
        inSlideSpring.Period = TimeSpan.FromMilliseconds(34);

        var inOpacity = _compositor.CreateScalarKeyFrameAnimation();
        inOpacity.InsertKeyFrame(1f, 1f, _compositor.CreateCubicBezierEasingFunction(new Vector2(0.16f, 1f), new Vector2(0.3f, 1f)));
        inOpacity.Duration = TimeSpan.FromMilliseconds(170);

        inVisual.StartAnimation("Translation", inSlideSpring);
        inVisual.StartAnimation(nameof(Visual.Opacity), inOpacity);
    }

    private void OnSelectCtrlIconStyleClick(object sender, RoutedEventArgs e)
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
            AppearanceInteraction?.Invoke();
        }
    }

    private void OnBlurIntensitySliderChanged(object sender, RangeBaseValueChangedEventArgs e)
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

    private void OnOpacitySliderChanged(object sender, RangeBaseValueChangedEventArgs e)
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

    private void OnPillWidthSliderChanged(object sender, RangeBaseValueChangedEventArgs e)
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

    private void OnPillHeightSliderChanged(object sender, RangeBaseValueChangedEventArgs e)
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

    private void OnBorderTransparencySliderChanged(object sender, RangeBaseValueChangedEventArgs e)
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

    private void OnShadowIntensitySliderChanged(object sender, RangeBaseValueChangedEventArgs e)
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

    private void OnHandleWidthSliderChanged(object sender, RangeBaseValueChangedEventArgs e)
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

    private void OnHandleHeightSliderChanged(object sender, RangeBaseValueChangedEventArgs e)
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

    private void OnSelectAlertDurationClick(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { Tag: string raw } && int.TryParse(raw, out int secs))
        {
            _settingsService.Update(s => s.AlertDurationSeconds = secs);
        }
    }

    private void OnSelectStatusAlertDurationClick(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { Tag: string raw } && int.TryParse(raw, out int secs))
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
            StartupWarningPanel.Visibility = hasWarning ? Visibility.Visible : Visibility.Collapsed;
            StartupWarningText.Text = status.WarningMessage ?? string.Empty;
            OpenStartupSettingsButton.Visibility = status.IsBlockedByUser ? Visibility.Visible : Visibility.Collapsed;
        }
        finally
        {
            _isSyncingStartupUi = false;
        }
    }

    private async void OnStartWithWindowsClick(object sender, RoutedEventArgs e)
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

    private void OnOpenStartupSettingsClick(object sender, RoutedEventArgs e)
    {
        _ = StartupService.OpenWindowsStartupSettingsAsync();
    }

    private void OnTestEventClick(object sender, RoutedEventArgs e)
    {
        _systemEventsService.EmitDemoEvent();
    }

    private void OnTestNotificationClick(object sender, RoutedEventArgs e)
    {
        _notificationService.EmitDemoNotification();
    }

    private void OnNotificationPermissionsClick(object sender, RoutedEventArgs e)
    {
        _ = _notificationService.RetryAccessAsync();
    }

    private void OnVoiceRecordingPathLostFocus(object sender, RoutedEventArgs e)
    {
        if (_isSyncingUi || _isClosed)
        {
            return;
        }

        string raw = VoiceRecordingPathBox.Text?.Trim() ?? string.Empty;
        string normalized = string.IsNullOrWhiteSpace(raw) ? string.Empty : raw;
        _settingsService.Update(s => s.VoiceRecordingFolder = normalized);
    }

    private async void OnBrowseVoiceFolderClick(object sender, RoutedEventArgs e)
    {
        try
        {
            var picker = new FolderPicker();
            picker.FileTypeFilter.Add("*");
            InitializeWithWindow.Initialize(picker, WindowNative.GetWindowHandle(this));
            var folder = await picker.PickSingleFolderAsync();
            if (folder is not null && !string.IsNullOrWhiteSpace(folder.Path))
            {
                _settingsService.Update(s => s.VoiceRecordingFolder = folder.Path);
            }
        }
        catch
        {
        }
    }

    private void OnResetVoiceFolderClick(object sender, RoutedEventArgs e)
    {
        _settingsService.Update(s => s.VoiceRecordingFolder = string.Empty);
    }

    private void OnWindowClosed(object sender, WindowEventArgs args)
    {
        _isClosed = true;
        _locationSearchTimer.Stop();
        _locationSearchCts?.Cancel();
        _locationSearchCts?.Dispose();
        _weatherService.WeatherUpdated -= OnWeatherUpdated;
        _settingsService.SettingsChanged -= OnSettingsChanged;
    }
}
