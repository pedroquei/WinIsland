using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Windowing;
using WinIsland.Interop;
using Windows.Graphics;

namespace WinIsland.Services;

/// <summary>
/// Tracks cursor proximity to the top-center webcam region and computes hit-testing
/// against all visible island elements (main pill + side circular satellites) so the overlay
/// stays click-through elsewhere.
/// </summary>
internal sealed unsafe class WebcamTriggerService : IDisposable
{
    private static WebcamTriggerService? _activeHookTarget;

    private readonly DispatcherQueue _dispatcherQueue;
    private readonly DispatcherQueueTimer _pollTimer;
    private readonly Func<IReadOnlyList<RectInt32>> _getVisibleHitBounds;
    private readonly Func<bool> _isIslandVisible;
    private readonly Func<double> _getDpiScale;

    private double _triggerWidthDip = 280;
    private double _triggerHeightDip = 16;

    private bool _isCursorEngaged;
    private bool _isPointerOverInteractiveArea;
    private nint _mouseHook;
    private DateTime _lastEngagedUtc;
    private bool _disposed;

    private const double HoverPaddingDip = 18;
    private static readonly TimeSpan HideDelay = TimeSpan.FromMilliseconds(420);

    public event Action<bool>? EngagementChanged;
    public event Action<bool>? PointerOverPillChanged;
    public event Action? ClickedOutsideInteractiveArea;
    public event Action? EnsureTopMostTick;

    public WebcamTriggerService(
        DispatcherQueue dispatcherQueue,
        Func<IReadOnlyList<RectInt32>> getVisibleHitBounds,
        Func<bool> isIslandVisible,
        Func<double> getDpiScale)
    {
        _dispatcherQueue = dispatcherQueue;
        _getVisibleHitBounds = getVisibleHitBounds;
        _isIslandVisible = isIslandVisible;
        _getDpiScale = getDpiScale;

        _pollTimer = dispatcherQueue.CreateTimer();
        _pollTimer.Interval = TimeSpan.FromMilliseconds(30);
        _pollTimer.IsRepeating = true;
        _pollTimer.Tick += OnPollTick;
    }

    public void Start() => _pollTimer.Start();

    public void Stop()
    {
        _pollTimer.Stop();
        SetOutsideClickWatchEnabled(false);
    }

    public void SetOutsideClickWatchEnabled(bool enabled)
    {
        if (_disposed)
        {
            return;
        }

        if (enabled)
        {
            if (_mouseHook == 0)
            {
                _activeHookTarget = this;
                _mouseHook = NativeMethods.SetWindowsHookExW(NativeMethods.WH_MOUSE_LL, &LowLevelMouseProc, 0, 0);
            }
        }
        else if (_mouseHook != 0)
        {
            NativeMethods.UnhookWindowsHookEx(_mouseHook);
            _mouseHook = 0;
            if (ReferenceEquals(_activeHookTarget, this))
            {
                _activeHookTarget = null;
            }
        }
    }

    public void SetHandleSize(double widthDip, double heightDip)
    {
        _triggerWidthDip = Math.Clamp(widthDip, 100.0, 440.0);
        _triggerHeightDip = Math.Clamp(heightDip, 6.0, 36.0);
    }

    public void SetSensitivity(WinIsland.Models.WebcamTriggerSensitivity sensitivity)
    {
        (_triggerWidthDip, _triggerHeightDip) = sensitivity switch
        {
            WinIsland.Models.WebcamTriggerSensitivity.Compact => (200.0, 10.0),
            WinIsland.Models.WebcamTriggerSensitivity.Wide => (380.0, 24.0),
            _ => (280.0, 16.0)
        };
    }

    private void OnPollTick(DispatcherQueueTimer sender, object args)
    {
        if (!NativeMethods.GetCursorPos(out var cursor))
        {
            return;
        }

        var primary = DisplayArea.Primary;
        if (primary is null)
        {
            return;
        }

        var bounds = primary.OuterBounds;
        double scale = Math.Max(1.0, _getDpiScale());

        int triggerHalfW = (int)Math.Round((_triggerWidthDip * scale) / 2.0);
        int triggerH = Math.Max(6, (int)Math.Round(_triggerHeightDip * scale));
        int centerX = bounds.X + (bounds.Width / 2);

        bool inWebcamHotzone =
            cursor.X >= centerX - triggerHalfW &&
            cursor.X <= centerX + triggerHalfW &&
            cursor.Y >= bounds.Y &&
            cursor.Y <= bounds.Y + triggerH;

        bool overAnyStrict = false;
        bool overAnyWithMargin = false;

        if (_isIslandVisible())
        {
            EnsureTopMostTick?.Invoke();

            var hitRects = _getVisibleHitBounds();
            if (hitRects.Count > 0)
            {
                int margin = (int)Math.Round(HoverPaddingDip * scale);

                foreach (var rect in hitRects)
                {
                    if (rect.Width <= 0 || rect.Height <= 0)
                    {
                        continue;
                    }

                    if (cursor.X >= rect.X &&
                        cursor.X <= rect.X + rect.Width &&
                        cursor.Y >= rect.Y &&
                        cursor.Y <= rect.Y + rect.Height)
                    {
                        overAnyStrict = true;
                    }

                    if (cursor.X >= rect.X - margin &&
                        cursor.X <= rect.X + rect.Width + margin &&
                        cursor.Y >= bounds.Y &&
                        cursor.Y <= rect.Y + rect.Height + margin)
                    {
                        overAnyWithMargin = true;
                    }
                }
            }
        }

        if (overAnyStrict != _isPointerOverInteractiveArea)
        {
            _isPointerOverInteractiveArea = overAnyStrict;
            PointerOverPillChanged?.Invoke(_isPointerOverInteractiveArea);
        }

        bool engagedNow = inWebcamHotzone || overAnyWithMargin;
        if (engagedNow)
        {
            _lastEngagedUtc = DateTime.UtcNow;
            if (!_isCursorEngaged)
            {
                _isCursorEngaged = true;
                EngagementChanged?.Invoke(true);
            }
        }
        else if (_isCursorEngaged && (DateTime.UtcNow - _lastEngagedUtc) >= HideDelay)
        {
            _isCursorEngaged = false;
            EngagementChanged?.Invoke(false);
        }
    }

    private void HandleHookClickAt(int screenX, int screenY)
    {
        if (_disposed || !_isIslandVisible())
        {
            return;
        }

        var hitRects = _getVisibleHitBounds();
        foreach (var rect in hitRects)
        {
            if (rect.Width > 0 && rect.Height > 0 &&
                screenX >= rect.X && screenX <= rect.X + rect.Width &&
                screenY >= rect.Y && screenY <= rect.Y + rect.Height)
            {
                return;
            }
        }

        ClickedOutsideInteractiveArea?.Invoke();
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static nint LowLevelMouseProc(int nCode, nuint wParam, nint lParam)
    {
        if (nCode >= 0 &&
            (wParam == NativeMethods.WM_LBUTTONDOWN || wParam == NativeMethods.WM_RBUTTONDOWN) &&
            lParam != 0)
        {
            var target = _activeHookTarget;
            if (target is not null && !target._disposed)
            {
                var info = (NativeMethods.MSLLHOOKSTRUCT*)lParam;
                int x = info->pt.X;
                int y = info->pt.Y;
                target._dispatcherQueue.TryEnqueue(() => target.HandleHookClickAt(x, y));
            }
        }

        return NativeMethods.CallNextHookEx(0, nCode, wParam, lParam);
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }
        _disposed = true;
        SetOutsideClickWatchEnabled(false);
        _pollTimer.Stop();
        _pollTimer.Tick -= OnPollTick;
    }
}
