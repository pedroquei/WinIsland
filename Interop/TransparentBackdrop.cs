using System.Runtime.InteropServices;
using Microsoft.UI.Composition;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media;

namespace WinIsland.Interop;

/// <summary>
/// A lightweight, Native AOT-safe SystemBackdrop that renders a fully transparent composition brush
/// behind the WinUI 3 visual tree so only the floating island pill is visible.
/// </summary>
internal sealed partial class TransparentBackdrop : SystemBackdrop
{
    private nint _dispatcherQueueController;
    private Windows.UI.Composition.Compositor? _compositor;
    private Windows.UI.Composition.CompositionColorBrush? _brush;

    protected override void OnTargetConnected(ICompositionSupportsSystemBackdrop connectedTarget, XamlRoot xamlRoot)
    {
        base.OnTargetConnected(connectedTarget, xamlRoot);

        EnsureWindowsDispatcherQueue();

        _compositor ??= new Windows.UI.Composition.Compositor();
        _brush ??= _compositor.CreateColorBrush(Windows.UI.Color.FromArgb(0, 0, 0, 0));

        connectedTarget.SystemBackdrop = _brush;
    }

    protected override void OnTargetDisconnected(ICompositionSupportsSystemBackdrop disconnectedTarget)
    {
        disconnectedTarget.SystemBackdrop = null;
        base.OnTargetDisconnected(disconnectedTarget);
    }

    private void EnsureWindowsDispatcherQueue()
    {
        if (Windows.System.DispatcherQueue.GetForCurrentThread() is not null)
        {
            return;
        }

        if (_dispatcherQueueController != 0)
        {
            return;
        }

        var options = new NativeMethods.DispatcherQueueOptions
        {
            dwSize = Marshal.SizeOf<NativeMethods.DispatcherQueueOptions>(),
            threadType = 2,    // DQTYPE_THREAD_CURRENT
            apartmentType = 2  // DQTAT_COM_STA
        };

        _ = NativeMethods.CreateDispatcherQueueController(options, out _dispatcherQueueController);
    }
}
