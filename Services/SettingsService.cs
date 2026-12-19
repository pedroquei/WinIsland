using System.Text.Json;
using Windows.Storage;
using WinIsland.Models;

namespace WinIsland.Services;

/// <summary>
/// Persists IslandSettings per Windows user in system AppData (MSIX LocalState when packaged,
/// or %LocalAppData%\WinIsland when unpackaged) using source-generated System.Text.Json (Native AOT-safe).
/// </summary>
internal sealed class SettingsService
{
    private const string SettingsFileName = "settings.json";
    private readonly string _settingsPath;

    public string SettingsFilePath => _settingsPath;
    public IslandSettings Current { get; private set; } = new();
    public event Action<IslandSettings>? SettingsChanged;

    public SettingsService()
    {
        _settingsPath = ResolveSystemSettingsPath();
        Load();
    }

    private static string ResolveSystemSettingsPath()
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
        return Path.Combine(folder, SettingsFileName);
    }

    public void Load()
    {
        try
        {
            if (File.Exists(_settingsPath))
            {
                string json = File.ReadAllText(_settingsPath);
                var loaded = JsonSerializer.Deserialize(json, IslandSettingsJsonContext.Default.IslandSettings);
                if (loaded is not null)
                {
                    Sanitize(loaded);
                    Current = loaded;
                    return;
                }
            }
        }
        catch
        {
        }

        Current = new IslandSettings();
    }

    public void Update(Action<IslandSettings> mutator)
    {
        mutator(Current);
        Sanitize(Current);
        Save();
        SettingsChanged?.Invoke(Current);
    }

    public void Save()
    {
        try
        {
            string json = JsonSerializer.Serialize(Current, IslandSettingsJsonContext.Default.IslandSettings);
            File.WriteAllText(_settingsPath, json);
        }
        catch
        {
        }
    }

    private static void Sanitize(IslandSettings s)
    {
        s.BlurIntensityPercent = Math.Clamp(s.BlurIntensityPercent, 10.0, 100.0);
        s.OpacityPercent = Math.Clamp(s.OpacityPercent, 20.0, 100.0);
        s.PillWidthPx = Math.Clamp(s.PillWidthPx, 220.0, 380.0);
        s.PillHeightPx = Math.Clamp(s.PillHeightPx, 44.0, 76.0);
        s.BorderOpacityPercent = Math.Clamp(s.BorderOpacityPercent, 5.0, 100.0);
        s.ShadowOpacityPercent = Math.Clamp(s.ShadowOpacityPercent, 10.0, 100.0);
        s.TriggerHandleWidthPx = Math.Clamp(s.TriggerHandleWidthPx, 100.0, 440.0);
        s.TriggerHandleHeightPx = Math.Clamp(s.TriggerHandleHeightPx, 6.0, 36.0);
        if (s.AlertDurationSeconds is not (3 or 5 or 8))
        {
            s.AlertDurationSeconds = Math.Clamp(s.AlertDurationSeconds, 3, 10);
        }
        if (s.StatusAlertDurationSeconds is not (3 or 5 or 8))
        {
            s.StatusAlertDurationSeconds = Math.Clamp(s.StatusAlertDurationSeconds, 3, 10);
        }
        if (!Enum.IsDefined(s.AppearanceStyle))
        {
            s.AppearanceStyle = IslandAppearanceStyle.Pill;
        }
        if (!Enum.IsDefined(s.AnimationStyle))
        {
            s.AnimationStyle = IslandAnimationStyle.OrbDrop;
        }
        if (!Enum.IsDefined(s.ControlIconColorStyle))
        {
            s.ControlIconColorStyle = ControlIconColorStyle.Multicolor;
        }
        if (s.ApplyAccentToControlIcons)
        {
            s.ControlIconColorStyle = ControlIconColorStyle.Accent;
        }
        else if (s.ControlIconColorStyle == ControlIconColorStyle.Accent)
        {
            s.ApplyAccentToControlIcons = true;
        }
        if (string.IsNullOrWhiteSpace(s.AccentColorHex))
        {
            s.AccentColorHex = "#38BDF8";
        }
        s.VoiceRecordingFolder ??= string.Empty;
    }
}
