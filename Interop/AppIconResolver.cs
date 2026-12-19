using System.Collections.Concurrent;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.WindowsRuntime;
using Microsoft.Win32;
using Windows.Graphics.Imaging;
using Windows.Storage.Streams;

namespace WinIsland.Interop;

/// <summary>
/// Extracts crisp PNG app icons from Windows Shell (shell:AppsFolder\{AUMID} or exe paths)
/// for desktop/Win32 apps whose Toast AppInfo.DisplayInfo.GetLogo returns null.
/// </summary>
internal static partial class AppIconResolver
{
    private static readonly Guid IidIShellItemImageFactory = new("BCC18B79-BA16-442F-80C4-8A59C30C463B");
    private static readonly ConcurrentDictionary<string, byte[]?> Cache = new(StringComparer.OrdinalIgnoreCase);

    private const uint CoinitApartmentThreaded = 0x2;
    private const uint SiigbfResizeToFit = 0x00;
    private const uint SiigbfBiggerSizeOk = 0x01;
    private const uint SiigbfIconOnly = 0x04;
    private const uint DibRgbColors = 0;
    private const uint BiRgb = 0;

    [StructLayout(LayoutKind.Sequential)]
    private struct SizePx
    {
        public int cx;
        public int cy;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct BITMAP
    {
        public int bmType;
        public int bmWidth;
        public int bmHeight;
        public int bmWidthBytes;
        public ushort bmPlanes;
        public ushort bmBitsPixel;
        public nint bmBits;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct BITMAPINFOHEADER
    {
        public uint biSize;
        public int biWidth;
        public int biHeight;
        public ushort biPlanes;
        public ushort biBitCount;
        public uint biCompression;
        public uint biSizeImage;
        public int biXPelsPerMeter;
        public int biYPelsPerMeter;
        public uint biClrUsed;
        public uint biClrImportant;
    }

    [LibraryImport("shell32.dll", StringMarshalling = StringMarshalling.Utf16)]
    private static partial int SHCreateItemFromParsingName(
        string pszPath,
        nint pbc,
        in Guid riid,
        out nint ppv);

    [LibraryImport("ole32.dll")]
    private static partial int CoInitializeEx(nint pvReserved, uint dwCoInit);

    [LibraryImport("ole32.dll")]
    private static partial void CoUninitialize();

    [LibraryImport("gdi32.dll")]
    private static partial int GetObjectW(nint h, int c, out BITMAP pv);

    [LibraryImport("gdi32.dll")]
    private static partial nint CreateCompatibleDC(nint hdc);

    [LibraryImport("gdi32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool DeleteDC(nint hdc);

    [LibraryImport("gdi32.dll")]
    private static partial int GetDIBits(
        nint hdc,
        nint hbm,
        uint start,
        uint cLines,
        byte[] lpvBits,
        ref BITMAPINFOHEADER lpbmi,
        uint usage);

    [LibraryImport("gdi32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool DeleteObject(nint ho);

    public static async Task<byte[]?> ResolveFromAumidAsync(string? aumid, int sizePx = 64)
    {
        if (string.IsNullOrWhiteSpace(aumid))
        {
            return null;
        }

        if (Cache.TryGetValue(aumid, out byte[]? cached))
        {
            return cached;
        }

        byte[]? bytes = await Task.Run(async () =>
        {
            byte[]? rawPixels = null;
            int w = 0;
            int h = 0;

            int coInitHr = CoInitializeEx(0, CoinitApartmentThreaded);
            bool shouldUninit = coInitHr >= 0;
            try
            {
                List<string> candidates =
                [
                    $"shell:AppsFolder\\{aumid}",
                    aumid
                ];

                if (TryResolveExePath(aumid, out string exePath))
                {
                    candidates.Add(exePath);
                }

                foreach (string parsingName in candidates)
                {
                    if (TryExtractBitmapPixels(parsingName, sizePx, out rawPixels, out w, out h))
                    {
                        break;
                    }
                }
            }
            finally
            {
                if (shouldUninit)
                {
                    CoUninitialize();
                }
            }

            if (rawPixels is null || w <= 0 || h <= 0)
            {
                return null;
            }

            return await EncodePngAsync(rawPixels, (uint)w, (uint)h);
        });

        if (bytes is not null)
        {
            Cache[aumid] = bytes;
        }
        return bytes;
    }

    internal static bool TryResolveExePath(string aumid, out string exePath)
    {
        exePath = string.Empty;
        string trimmed = aumid.Trim();
        if (trimmed.Length == 0 || trimmed.Contains('!') || trimmed.Contains('\\') || trimmed.Contains('/'))
        {
            return false;
        }

        string exeName = trimmed.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)
            ? trimmed
            : $"{trimmed}.exe";
        string procName = Path.GetFileNameWithoutExtension(exeName);

        try
        {
            foreach (var proc in Process.GetProcessesByName(procName))
            {
                try
                {
                    string? path = proc.MainModule?.FileName;
                    if (!string.IsNullOrWhiteSpace(path) && File.Exists(path))
                    {
                        exePath = path;
                        return true;
                    }
                }
                catch
                {
                }
                finally
                {
                    proc.Dispose();
                }
            }
        }
        catch
        {
        }

        try
        {
            string regKeyPath = $@"SOFTWARE\Microsoft\Windows\CurrentVersion\App Paths\{exeName}";
            using var hklm = Registry.LocalMachine.OpenSubKey(regKeyPath);
            if (hklm?.GetValue(null) is string machinePath && File.Exists(machinePath))
            {
                exePath = machinePath;
                return true;
            }

            using var hkcu = Registry.CurrentUser.OpenSubKey(regKeyPath);
            if (hkcu?.GetValue(null) is string userPath && File.Exists(userPath))
            {
                exePath = userPath;
                return true;
            }
        }
        catch
        {
        }

        return false;
    }

    private static unsafe bool TryExtractBitmapPixels(
        string parsingName,
        int sizePx,
        out byte[]? pixels,
        out int width,
        out int height)
    {
        pixels = null;
        width = 0;
        height = 0;

        nint factory = 0;
        nint hBitmap = 0;
        nint hdc = 0;

        try
        {
            int hr = SHCreateItemFromParsingName(parsingName, 0, IidIShellItemImageFactory, out factory);
            if (hr < 0 || factory == 0)
            {
                return false;
            }

            void** vtbl = *(void***)factory;
            var getImage = (delegate* unmanaged[Stdcall]<nint, SizePx, uint, nint*, int>)vtbl[3];
            hr = getImage(factory, new SizePx { cx = sizePx, cy = sizePx }, SiigbfIconOnly | SiigbfBiggerSizeOk | SiigbfResizeToFit, &hBitmap);
            if (hr < 0 || hBitmap == 0)
            {
                return false;
            }

            if (GetObjectW(hBitmap, sizeof(BITMAP), out var bmp) == 0 || bmp.bmWidth <= 0 || bmp.bmHeight <= 0)
            {
                return false;
            }

            width = bmp.bmWidth;
            height = bmp.bmHeight;
            pixels = new byte[width * height * 4];

            var bmi = new BITMAPINFOHEADER
            {
                biSize = (uint)sizeof(BITMAPINFOHEADER),
                biWidth = width,
                biHeight = -height, // top-down
                biPlanes = 1,
                biBitCount = 32,
                biCompression = BiRgb
            };

            hdc = CreateCompatibleDC(0);
            if (hdc == 0)
            {
                return false;
            }

            int lines = GetDIBits(hdc, hBitmap, 0, (uint)height, pixels, ref bmi, DibRgbColors);
            if (lines == 0)
            {
                pixels = null;
                return false;
            }

            bool hasAlpha = false;
            for (int i = 3; i < pixels.Length; i += 4)
            {
                if (pixels[i] != 0)
                {
                    hasAlpha = true;
                    break;
                }
            }

            if (!hasAlpha)
            {
                for (int i = 3; i < pixels.Length; i += 4)
                {
                    pixels[i] = 255;
                }
            }

            return true;
        }
        catch
        {
            pixels = null;
            return false;
        }
        finally
        {
            if (hdc != 0)
            {
                DeleteDC(hdc);
            }
            if (hBitmap != 0)
            {
                DeleteObject(hBitmap);
            }
            if (factory != 0)
            {
                void** vtbl = *(void***)factory;
                ((delegate* unmanaged[Stdcall]<nint, uint>)vtbl[2])(factory);
            }
        }
    }

    private static async Task<byte[]?> EncodePngAsync(byte[] bgraPixels, uint width, uint height)
    {
        try
        {
            using var stream = new InMemoryRandomAccessStream();
            var encoder = await BitmapEncoder.CreateAsync(BitmapEncoder.PngEncoderId, stream);
            encoder.SetPixelData(
                BitmapPixelFormat.Bgra8,
                BitmapAlphaMode.Premultiplied,
                width,
                height,
                96,
                96,
                bgraPixels);
            await encoder.FlushAsync();

            if (stream.Size == 0 || stream.Size > 2 * 1024 * 1024)
            {
                return null;
            }

            var output = new byte[stream.Size];
            stream.Seek(0);
            await stream.ReadAsync(output.AsBuffer(), (uint)output.Length, InputStreamOptions.None);
            return output;
        }
        catch
        {
            return null;
        }
    }
}
