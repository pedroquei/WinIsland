using System.Text.Json.Serialization;

namespace WinIsland.Models;

internal enum IslandAppearanceStyle
{
    Pill = 0,
    Notch = 1
}

internal enum IslandAnimationStyle
{
    OrbDrop = 0,
    SmoothSlide = 1,
    ElasticZoom = 2
}

internal enum WebcamTriggerSensitivity
{
    Compact = 0,
    Normal = 1,
    Wide = 2
}

internal enum ControlIconColorStyle
{
    Multicolor = 0,
    Monochrome = 1,
    Accent = 2
}

internal sealed class IslandSettings
{
    // Conteúdo da Ilha
    public bool ShowMedia { get; set; } = true;
    public bool ShowNotifications { get; set; } = true;
    public bool ShowClockSeconds { get; set; } = true;

    // Eventos do Sistema
    public bool EventPowerCharger { get; set; } = true;
    public bool EventEnergySaver { get; set; } = true;
    public bool EventInternetStatus { get; set; } = true;
    public bool EventLowBattery { get; set; } = true;
    public bool EventAudioDevice { get; set; } = true;
    public bool EventBluetooth { get; set; } = true;

    // Aparência
    public IslandAppearanceStyle AppearanceStyle { get; set; } = IslandAppearanceStyle.Pill;
    public IslandAnimationStyle AnimationStyle { get; set; } = IslandAnimationStyle.OrbDrop;
    public bool EnableBlur { get; set; } = true;
    public double BlurIntensityPercent { get; set; } = 50;
    public double OpacityPercent { get; set; } = 72;
    public double PillWidthPx { get; set; } = 264;
    public double PillHeightPx { get; set; } = 56;
    public bool ShowBorder { get; set; } = false;
    public double BorderOpacityPercent { get; set; } = 22;
    public bool ShowShadow { get; set; } = true;
    public double ShadowOpacityPercent { get; set; } = 75;
    public string AccentColorHex { get; set; } = "#38BDF8";
    public ControlIconColorStyle ControlIconColorStyle { get; set; } = ControlIconColorStyle.Multicolor;
    public bool ApplyAccentToControlIcons { get; set; } = false;
    public bool UseWallpaperAccentColor { get; set; } = false;
    public bool UseMediaThemeForAccent { get; set; } = false;
    public bool HideControlShortcutLabels { get; set; } = false;

    // Clima & Gravações
    public string WeatherLocation { get; set; } = string.Empty;
    public string WeatherResolvedName { get; set; } = string.Empty;
    public string VoiceRecordingFolder { get; set; } = string.Empty;

    // Comportamento & Alça
    public bool AlwaysVisible { get; set; } = false;
    public WebcamTriggerSensitivity WebcamSensitivity { get; set; } = WebcamTriggerSensitivity.Normal;
    public bool ShowTriggerHandle { get; set; } = false;
    public double TriggerHandleWidthPx { get; set; } = 280;
    public double TriggerHandleHeightPx { get; set; } = 14;
    public int AlertDurationSeconds { get; set; } = 5;
    public int StatusAlertDurationSeconds { get; set; } = 5;
    public bool HideIslandDuringStatusAlert { get; set; } = false;
    public bool HasCompletedOnboarding { get; set; } = false;
}

[JsonSourceGenerationOptions(WriteIndented = true)]
[JsonSerializable(typeof(IslandSettings))]
internal sealed partial class IslandSettingsJsonContext : JsonSerializerContext
{
}
