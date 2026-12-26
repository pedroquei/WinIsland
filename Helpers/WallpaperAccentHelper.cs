using Avalonia.Media;
using Microsoft.Win32;

namespace WinIsland.Helpers;

/// <summary>
/// Extracts a vibrant accent color from the current Windows desktop wallpaper
/// (with DWM accent fallback) using MediaColorExtractor.
/// </summary>
internal static class WallpaperAccentHelper
{
    private static string? _cachedPath;
    private static DateTime _cachedWriteUtc;
    private static Color? _cachedColor;

    public static async Task<Color?> GetWallpaperAccentColorAsync(bool forceRefresh = false)
    {
        try
        {
            string? wallpaperPath = ResolveWallpaperPath();
            if (!string.IsNullOrWhiteSpace(wallpaperPath) && File.Exists(wallpaperPath))
            {
                DateTime writeUtc = File.GetLastWriteTimeUtc(wallpaperPath);
                if (!forceRefresh &&
                    _cachedColor is { } cached &&
                    string.Equals(_cachedPath, wallpaperPath, StringComparison.OrdinalIgnoreCase) &&
                    _cachedWriteUtc == writeUtc)
                {
                    return cached;
                }

                byte[] bytes = await File.ReadAllBytesAsync(wallpaperPath);
                var palette = await MediaColorExtractor.ExtractPaletteAsync(bytes);
                if (palette is { } pal)
                {
                    _cachedPath = wallpaperPath;
                    _cachedWriteUtc = writeUtc;
                    _cachedColor = pal.AccentColor;
                    return pal.AccentColor;
                }
            }
        }
        catch
        {
        }

        return TryGetWindowsDwmAccentColor();
    }

    private static string? ResolveWallpaperPath()
    {
        try
        {
            if (Registry.GetValue(@"HKEY_CURRENT_USER\Control Panel\Desktop", "WallPaper", null) is string regPath &&
                !string.IsNullOrWhiteSpace(regPath) &&
                File.Exists(regPath))
            {
                return regPath;
            }
        }
        catch
        {
        }

        string transcoded = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            "Microsoft",
            "Windows",
            "Themes",
            "TranscodedWallpaper");

        return File.Exists(transcoded) ? transcoded : null;
    }

    private static Color? TryGetWindowsDwmAccentColor()
    {
        try
        {
            if (Registry.GetValue(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\DWM", "AccentColor", null) is int abgr)
            {
                byte r = (byte)(abgr & 0xFF);
                byte g = (byte)((abgr >> 8) & 0xFF);
                byte b = (byte)((abgr >> 16) & 0xFF);
                return Color.FromArgb(0xFF, r, g, b);
            }

            if (Registry.GetValue(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\DWM", "ColorizationColor", null) is int argb)
            {
                byte r = (byte)((argb >> 16) & 0xFF);
                byte g = (byte)((argb >> 8) & 0xFF);
                byte b = (byte)(argb & 0xFF);
                return Color.FromArgb(0xFF, r, g, b);
            }
        }
        catch
        {
        }

        return null;
    }
}
