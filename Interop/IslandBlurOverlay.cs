using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;

namespace WinIsland.Interop;

/// <summary>
/// A lightweight, non-activating, click-through Avalonia AcrylicBlur backdrop window positioned directly behind
/// MainWindow and shaped via GDI SetWindowRgn strictly to the active island pills/satellites.
/// </summary>
internal sealed class IslandBlurOverlay : IDisposable
{
    private readonly nint _mainHwnd;
    private readonly Window _window;
    private readonly Border _tintLayer;
    private nint _blurHwnd;
    private bool _isVisible;
    private bool _disposed;
    private double _intensityPercent = 50.0;

    public IslandBlurOverlay(nint mainHwnd)
    {
        _mainHwnd = mainHwnd;
        _tintLayer = new Border
        {
            Background = new SolidColorBrush(Color.FromArgb(0x28, 0x09, 0x09, 0x0C))
        };

        _window = new Window
        {
            Title = "WinIslandBlur",
            SystemDecorations = SystemDecorations.None,
            ShowInTaskbar = false,
            Topmost = true,
            CanResize = false,
            ShowActivated = false,
            Width = 1,
            Height = 1,
            Position = new PixelPoint(-32000, -32000),
            Background = Brushes.Transparent,
            TransparencyLevelHint =
            [
                WindowTransparencyLevel.AcrylicBlur,
                WindowTransparencyLevel.Blur,
                WindowTransparencyLevel.Transparent
            ],
            Content = _tintLayer
        };

        _window.Show();
        _blurHwnd = _window.TryGetPlatformHandle()?.Handle ?? 0;
        ConfigureWindow();
        SetBlurIntensity(_intensityPercent);
    }

    private void ConfigureWindow()
    {
        if (_blurHwnd == 0)
        {
            return;
        }

        long style = NativeMethods.GetWindowLongPtr(_blurHwnd, NativeMethods.GWL_STYLE).ToInt64();
        style &= ~(NativeMethods.WS_CAPTION |
                   NativeMethods.WS_THICKFRAME |
                   NativeMethods.WS_BORDER |
                   NativeMethods.WS_DLGFRAME |
                   NativeMethods.WS_SYSMENU |
                   NativeMethods.WS_MINIMIZEBOX |
                   NativeMethods.WS_MAXIMIZEBOX);
        style |= NativeMethods.WS_POPUP;
        NativeMethods.SetWindowLongPtr(_blurHwnd, NativeMethods.GWL_STYLE, new nint(style));

        long exStyle = NativeMethods.GetWindowLongPtr(_blurHwnd, NativeMethods.GWL_EXSTYLE).ToInt64();
        exStyle |= NativeMethods.WS_EX_TOOLWINDOW |
                   NativeMethods.WS_EX_TOPMOST |
                   NativeMethods.WS_EX_NOACTIVATE |
                   NativeMethods.WS_EX_LAYERED |
                   NativeMethods.WS_EX_TRANSPARENT;
        NativeMethods.SetWindowLongPtr(_blurHwnd, NativeMethods.GWL_EXSTYLE, new nint(exStyle));

        int ncPolicy = NativeMethods.DWMNCRP_DISABLED;
        NativeMethods.DwmSetWindowAttribute(_blurHwnd, NativeMethods.DWMWA_NCRENDERING_POLICY, ref ncPolicy, sizeof(int));

        int cornerPref = NativeMethods.DWMWCP_DONOTROUND;
        NativeMethods.DwmSetWindowAttribute(_blurHwnd, NativeMethods.DWMWA_WINDOW_CORNER_PREFERENCE, ref cornerPref, sizeof(int));

        uint noBorder = NativeMethods.DWMWA_COLOR_NONE;
        NativeMethods.DwmSetWindowAttribute(_blurHwnd, NativeMethods.DWMWA_BORDER_COLOR, ref noBorder, sizeof(uint));

        NativeMethods.ShowWindow(_blurHwnd, NativeMethods.SW_HIDE);
        _isVisible = false;
    }

    public void SetBlurIntensity(double intensityPercent)
    {
        if (_disposed)
        {
            return;
        }

        _intensityPercent = Math.Clamp(intensityPercent, 10.0, 100.0);
        double t = (_intensityPercent - 10.0) / 90.0;
        byte alpha = (byte)Math.Clamp(Math.Round(12 + t * 140), 10, 175);
        _tintLayer.Background = new SolidColorBrush(Color.FromArgb(alpha, 0x09, 0x09, 0x0C));
    }

    public void Hide()
    {
        if (_disposed || !_isVisible || _blurHwnd == 0)
        {
            return;
        }

        _isVisible = false;
        NativeMethods.ShowWindow(_blurHwnd, NativeMethods.SW_HIDE);
    }

    public void Update(
        int overlayX,
        int overlayY,
        int overlayWidthPx,
        int overlayHeightPx,
        double dpiScale,
        IReadOnlyList<BlurShapeRect> shapes)
    {
        if (_disposed || _blurHwnd == 0)
        {
            return;
        }

        if (shapes.Count == 0)
        {
            Hide();
            return;
        }

        nint combined = 0;
        foreach (var s in shapes)
        {
            int left = (int)Math.Round(s.X * dpiScale);
            int top = (int)Math.Round(s.Y * dpiScale);
            int right = (int)Math.Round((s.X + s.Width) * dpiScale);
            int bottom = (int)Math.Round((s.Y + s.Height) * dpiScale);
            if (right <= left + 2 || bottom <= top + 2)
            {
                continue;
            }

            int rPx = Math.Max(0, (int)Math.Round(s.BottomRadius * dpiScale));
            nint shapeRgn;
            if (s.IsNotch && rPx > 1)
            {
                nint roundRgn = NativeMethods.CreateRoundRectRgn(left, top - rPx, right, bottom, rPx * 2, rPx * 2);
                nint topClip = NativeMethods.CreateRectRgn(left, Math.Max(0, top), right, bottom);
                shapeRgn = NativeMethods.CreateRectRgn(0, 0, 0, 0);
                NativeMethods.CombineRgn(shapeRgn, roundRgn, topClip, 1 /* RGN_AND */);
                NativeMethods.DeleteObject(roundRgn);
                NativeMethods.DeleteObject(topClip);
            }
            else if (rPx > 1)
            {
                shapeRgn = NativeMethods.CreateRoundRectRgn(left, top, right, bottom, rPx * 2, rPx * 2);
            }
            else
            {
                shapeRgn = NativeMethods.CreateRectRgn(left, top, right, bottom);
            }

            if (combined == 0)
            {
                combined = shapeRgn;
            }
            else
            {
                NativeMethods.CombineRgn(combined, combined, shapeRgn, NativeMethods.RGN_OR);
                NativeMethods.DeleteObject(shapeRgn);
            }
        }

        if (combined == 0)
        {
            Hide();
            return;
        }

        NativeMethods.SetWindowRgn(_blurHwnd, combined, bRedraw: false);

        NativeMethods.SetWindowPos(
            _blurHwnd,
            _mainHwnd,
            overlayX,
            overlayY,
            overlayWidthPx,
            overlayHeightPx,
            NativeMethods.SWP_NOACTIVATE | NativeMethods.SWP_SHOWWINDOW);
        _isVisible = true;
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        try
        {
            _window.Close();
        }
        catch
        {
        }
    }

    internal readonly record struct BlurShapeRect(
        double X,
        double Y,
        double Width,
        double Height,
        double BottomRadius,
        bool IsNotch = false);
}
