using System.Runtime.InteropServices.WindowsRuntime;
using Avalonia.Media;
using Windows.Graphics.Imaging;
using Windows.Storage.Streams;

namespace WinIsland.Helpers;

internal readonly record struct MediaAdaptivePalette(
    Color TintColor,
    Color SecondaryTintColor,
    Color AccentColor);

/// <summary>
/// Extracts a balanced dark-tint + bright-accent palette from album artwork bytes
/// using WinRT BitmapDecoder (100% Native AOT-safe, zero GDI+ dependency).
/// </summary>
internal static class MediaColorExtractor
{
    public static async Task<MediaAdaptivePalette?> ExtractPaletteAsync(byte[] imageBytes)
    {
        if (imageBytes is not { Length: > 0 })
        {
            return null;
        }

        try
        {
            using var stream = new InMemoryRandomAccessStream();
            await stream.WriteAsync(imageBytes.AsBuffer());
            stream.Seek(0);

            var decoder = await BitmapDecoder.CreateAsync(stream);
            var transform = new BitmapTransform
            {
                ScaledWidth = 32,
                ScaledHeight = 32,
                InterpolationMode = BitmapInterpolationMode.Linear
            };

            var pixelProvider = await decoder.GetPixelDataAsync(
                BitmapPixelFormat.Bgra8,
                BitmapAlphaMode.Premultiplied,
                transform,
                ExifOrientationMode.IgnoreExifOrientation,
                ColorManagementMode.DoNotColorManage);

            byte[] pixels = pixelProvider.DetachPixelData();
            return ComputePaletteFromBgra32(pixels);
        }
        catch
        {
            return null;
        }
    }

    private static MediaAdaptivePalette? ComputePaletteFromBgra32(byte[] pixels)
    {
        const int hueBuckets = 18; // 20 degrees per hue bucket
        Span<double> bucketScore = stackalloc double[hueBuckets];
        Span<double> bucketR = stackalloc double[hueBuckets];
        Span<double> bucketG = stackalloc double[hueBuckets];
        Span<double> bucketB = stackalloc double[hueBuckets];

        double sumR = 0, sumG = 0, sumB = 0, totalWeight = 0;

        for (int i = 0; i + 3 < pixels.Length; i += 4)
        {
            byte b = pixels[i];
            byte g = pixels[i + 1];
            byte r = pixels[i + 2];
            byte a = pixels[i + 3];
            if (a < 128)
            {
                continue;
            }

            RgbToHsv(r, g, b, out double hue, out double sat, out double val);
            double weight = 0.25 + sat * 1.4;
            sumR += r * weight;
            sumG += g * weight;
            sumB += b * weight;
            totalWeight += weight;

            // Favor vivid, non-crushed, non-washed pixels for hue buckets
            if (sat >= 0.16 && val >= 0.14 && val <= 0.96)
            {
                int bucket = Math.Clamp((int)(hue / 20.0), 0, hueBuckets - 1);
                double score = (0.35 + sat * 2.2) * (0.4 + Math.Sin(val * Math.PI));
                bucketScore[bucket] += score;
                bucketR[bucket] += r * score;
                bucketG[bucket] += g * score;
                bucketB[bucket] += b * score;
            }
        }

        if (totalWeight <= 0)
        {
            return null;
        }

        int bestIdx = -1;
        double bestVal = 0;
        int secondIdx = -1;
        double secondVal = 0;

        for (int i = 0; i < hueBuckets; i++)
        {
            double sc = bucketScore[i];
            if (sc > bestVal)
            {
                secondVal = bestVal;
                secondIdx = bestIdx;
                bestVal = sc;
                bestIdx = i;
            }
            else if (sc > secondVal && Math.Abs(i - bestIdx) >= 2)
            {
                secondVal = sc;
                secondIdx = i;
            }
        }

        Color primary = bestIdx >= 0 && bestVal > 0
            ? Color.FromArgb(
                0xFF,
                (byte)Math.Clamp(bucketR[bestIdx] / bestVal, 0, 255),
                (byte)Math.Clamp(bucketG[bestIdx] / bestVal, 0, 255),
                (byte)Math.Clamp(bucketB[bestIdx] / bestVal, 0, 255))
            : Color.FromArgb(
                0xFF,
                (byte)Math.Clamp(sumR / totalWeight, 0, 255),
                (byte)Math.Clamp(sumG / totalWeight, 0, 255),
                (byte)Math.Clamp(sumB / totalWeight, 0, 255));

        Color secondary = secondIdx >= 0 && secondVal > bestVal * 0.25
            ? Color.FromArgb(
                0xFF,
                (byte)Math.Clamp(bucketR[secondIdx] / secondVal, 0, 255),
                (byte)Math.Clamp(bucketG[secondIdx] / secondVal, 0, 255),
                (byte)Math.Clamp(bucketB[secondIdx] / secondVal, 0, 255))
            : primary;

        Color accent = EnsureVibrantLightAccent(primary);
        return new MediaAdaptivePalette(primary, secondary, accent);
    }

    private static Color EnsureVibrantLightAccent(Color c)
    {
        RgbToHsv(c.R, c.G, c.B, out double h, out double s, out double v);
        double targetV = Math.Max(v, 0.86);
        double targetS = s < 0.12 ? s : Math.Clamp(s * 1.12, 0.42, 0.92);
        return HsvToRgb(h, targetS, targetV);
    }

    private static void RgbToHsv(byte rByte, byte gByte, byte bByte, out double h, out double s, out double v)
    {
        double r = rByte / 255.0;
        double g = gByte / 255.0;
        double b = bByte / 255.0;

        double max = Math.Max(r, Math.Max(g, b));
        double min = Math.Min(r, Math.Min(g, b));
        double delta = max - min;

        v = max;
        s = max <= 0 ? 0 : delta / max;

        if (delta <= 1e-6)
        {
            h = 0;
            return;
        }

        if (max == r)
        {
            h = 60.0 * (((g - b) / delta) % 6.0);
        }
        else if (max == g)
        {
            h = 60.0 * (((b - r) / delta) + 2.0);
        }
        else
        {
            h = 60.0 * (((r - g) / delta) + 4.0);
        }

        if (h < 0)
        {
            h += 360.0;
        }
    }

    private static Color HsvToRgb(double h, double s, double v)
    {
        double c = v * s;
        double x = c * (1.0 - Math.Abs(((h / 60.0) % 2.0) - 1.0));
        double m = v - c;

        (double r1, double g1, double b1) = h switch
        {
            < 60 => (c, x, 0.0),
            < 120 => (x, c, 0.0),
            < 180 => (0.0, c, x),
            < 240 => (0.0, x, c),
            < 300 => (x, 0.0, c),
            _ => (c, 0.0, x)
        };

        return Color.FromArgb(
            0xFF,
            (byte)Math.Clamp((r1 + m) * 255.0, 0, 255),
            (byte)Math.Clamp((g1 + m) * 255.0, 0, 255),
            (byte)Math.Clamp((b1 + m) * 255.0, 0, 255));
    }
}
