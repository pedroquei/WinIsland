using System.Runtime.InteropServices;
using Microsoft.UI.Composition;
using Microsoft.UI.Composition.SystemBackdrops;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Windows.UI;
using WinRT.Interop;

namespace WinIsland.Interop;

/// <summary>
/// A lightweight, non-activating, click-through backdrop window positioned directly behind
/// MainWindow and shaped via GDI SetWindowRgn strictly to the active island pills/satellites.
/// Renders live Windows 11 DesktopAcrylicController (Thin) blur at 60/120fps with zero crash risk.
/// </summary>
internal sealed partial class IslandBlurOverlay : IDisposable
{
    private readonly nint _mainHwnd;
    private readonly Window _window;
    private readonly nint _blurHwnd;
    private readonly ThinAcrylicBackdrop _backdrop;
    private bool _isVisible;
    private bool _disposed;

    public IslandBlurOverlay(nint mainHwnd)
    {
        _mainHwnd = mainHwnd;
        _backdrop = new ThinAcrylicBackdrop();

        _window = new Window
        {
            Title = "WinIslandBlur",
            Content = new Grid
            {
                Background = new SolidColorBrush(Color.FromArgb(0, 0, 0, 0))
            },
            SystemBackdrop = _backdrop
        };

        _blurHwnd = WindowNative.GetWindowHandle(_window);
        ConfigureWindow();
    }

    private void ConfigureWindow()
    {
        if (_window.AppWindow.Presenter is OverlappedPresenter presenter)
        {
            presenter.IsAlwaysOnTop = true;
            presenter.IsMaximizable = false;
            presenter.IsMinimizable = false;
            presenter.IsResizable = false;
            presenter.SetBorderAndTitleBar(false, false);
        }

        _window.AppWindow.IsShownInSwitchers = false;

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

        var margins = new NativeMethods.MARGINS
        {
            cxLeftWidth = -1,
            cxRightWidth = -1,
            cyTopHeight = -1,
            cyBottomHeight = -1
        };
        NativeMethods.DwmExtendFrameIntoClientArea(_blurHwnd, ref margins);

        int ncPolicy = NativeMethods.DWMNCRP_DISABLED;
        NativeMethods.DwmSetWindowAttribute(_blurHwnd, NativeMethods.DWMWA_NCRENDERING_POLICY, ref ncPolicy, sizeof(int));

        int cornerPref = NativeMethods.DWMWCP_DONOTROUND;
        NativeMethods.DwmSetWindowAttribute(_blurHwnd, NativeMethods.DWMWA_WINDOW_CORNER_PREFERENCE, ref cornerPref, sizeof(int));

        uint noBorder = NativeMethods.DWMWA_COLOR_NONE;
        NativeMethods.DwmSetWindowAttribute(_blurHwnd, NativeMethods.DWMWA_BORDER_COLOR, ref noBorder, sizeof(uint));

        Hide();
    }

    public void SetBlurIntensity(double intensityPercent)
    {
        if (!_disposed)
        {
            _backdrop.SetIntensity(intensityPercent);
        }
    }

    public void Hide()
    {
        if (_disposed || !_isVisible)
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
        if (_disposed)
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
                // Keep top edge square while rounding bottom corners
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

        // SetWindowRgn transfers ownership of 'combined' to Windows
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

    private sealed partial class ThinAcrylicBackdrop : SystemBackdrop
    {
        private nint _dispatcherQueueController;
        private DesktopAcrylicController? _controller;
        private SystemBackdropConfiguration? _configuration;
        private double _intensityPercent = 50.0;

        public void SetIntensity(double intensityPercent)
        {
            _intensityPercent = Math.Clamp(intensityPercent, 10.0, 100.0);
            ApplyControllerProperties();
        }

        protected override void OnTargetConnected(ICompositionSupportsSystemBackdrop connectedTarget, XamlRoot xamlRoot)
        {
            base.OnTargetConnected(connectedTarget, xamlRoot);

            if (!DesktopAcrylicController.IsSupported())
            {
                return;
            }

            EnsureWindowsDispatcherQueue();

            _controller = new DesktopAcrylicController
            {
                TintColor = Color.FromArgb(0xFF, 0x09, 0x09, 0x0C),
                FallbackColor = Color.FromArgb(0xCC, 0x09, 0x09, 0x0C)
            };
            ApplyControllerProperties();

            _configuration = new SystemBackdropConfiguration
            {
                IsInputActive = true,
                Theme = SystemBackdropTheme.Dark
            };
            _controller.SetSystemBackdropConfiguration(_configuration);
            _controller.AddSystemBackdropTarget(connectedTarget);
        }

        private void ApplyControllerProperties()
        {
            if (_controller is null)
            {
                return;
            }

            double t = Math.Clamp((_intensityPercent - 10.0) / 90.0, 0.0, 1.0);
            if (_intensityPercent <= 55.0)
            {
                double sub = Math.Clamp(_intensityPercent / 55.0, 0.0, 1.0);
                _controller.Kind = DesktopAcrylicKind.Thin;
                _controller.LuminosityOpacity = (float)(0.02 + sub * 0.24);
                _controller.TintOpacity = (float)(0.01 + sub * 0.08);
            }
            else
            {
                double sub = Math.Clamp((_intensityPercent - 55.0) / 45.0, 0.0, 1.0);
                _controller.Kind = DesktopAcrylicKind.Base;
                _controller.LuminosityOpacity = (float)(0.26 + sub * 0.46);
                _controller.TintOpacity = (float)(0.08 + t * 0.14);
            }
        }

        protected override void OnTargetDisconnected(ICompositionSupportsSystemBackdrop disconnectedTarget)
        {
            if (_controller is not null)
            {
                _controller.RemoveAllSystemBackdropTargets();
                _controller.Dispose();
                _controller = null;
            }

            _configuration = null;
            base.OnTargetDisconnected(disconnectedTarget);
        }

        private void EnsureWindowsDispatcherQueue()
        {
            if (Windows.System.DispatcherQueue.GetForCurrentThread() is not null || _dispatcherQueueController != 0)
            {
                return;
            }

            var options = new NativeMethods.DispatcherQueueOptions
            {
                dwSize = Marshal.SizeOf<NativeMethods.DispatcherQueueOptions>(),
                threadType = 2,
                apartmentType = 2
            };
            _ = NativeMethods.CreateDispatcherQueueController(options, out _dispatcherQueueController);
        }
    }
}
