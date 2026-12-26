using System.Diagnostics;
using Avalonia;
using Avalonia.Animation;
using Avalonia.Animation.Easings;
using Avalonia.Media;
using Avalonia.Threading;

namespace WinIsland.Helpers;

internal static class AnimHelper
{
    public static readonly Easing EaseOutExpo = new SplineEasing(0.16, 1.0, 0.3, 1.0);
    public static readonly Easing EaseOutCubic = new CubicEaseOut();
    public static readonly Easing EaseInOutCubic = new CubicEaseInOut();
    public static readonly Easing EaseOutQuad = new QuadraticEaseOut();
    public static readonly Easing EaseInOutQuad = new QuadraticEaseInOut();
    public static readonly Easing WaveEase = new SplineEasing(0.45, 0.05, 0.55, 0.95);
    public static readonly Easing Linear = new LinearEasing();

    private sealed class ActiveAnimation
    {
        public required Animatable Target { get; init; }
        public required AvaloniaProperty Property { get; init; }
        public required double From { get; init; }
        public required double To { get; init; }
        public required long StartTicks { get; init; }
        public required double DurationSeconds { get; init; }
        public required Easing Easing { get; init; }
        public required CancellationToken Ct { get; init; }
        public required CancellationTokenRegistration Registration { get; init; }
        public required TaskCompletionSource Tcs { get; init; }
    }

    private static readonly List<ActiveAnimation> ActiveAnimations = new();
    private static DispatcherTimer? _timer;

    public static SpringEasing CreateSpring(double stiffness = 240, double damping = 22) =>
        new()
        {
            Mass = 1.0,
            Stiffness = stiffness,
            Damping = damping,
            InitialVelocity = 0.0
        };

    public static async Task RunPropertyAsync<T>(
        Animatable target,
        AvaloniaProperty property,
        T from,
        T to,
        int durationMs,
        Easing easing,
        CancellationToken ct,
        int delayMs = 0)
    {
        if (ct.IsCancellationRequested)
        {
            return;
        }

        if (delayMs > 0)
        {
            try
            {
                await Task.Delay(delayMs, ct);
            }
            catch (OperationCanceledException)
            {
                return;
            }
        }

        if (ct.IsCancellationRequested)
        {
            return;
        }

        if (from is not double fromDouble || to is not double toDouble)
        {
            target.SetValue(property, to);
            return;
        }

        if (durationMs <= 1 || Math.Abs(toDouble - fromDouble) < 1e-6)
        {
            target.SetValue(property, toDouble);
            return;
        }

        var tcs = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        void EnqueueOnUiThread()
        {
            if (ct.IsCancellationRequested)
            {
                tcs.TrySetResult();
                return;
            }

            // Cancel any in-flight animation targeting the exact same (target, property)
            for (int i = ActiveAnimations.Count - 1; i >= 0; i--)
            {
                var existing = ActiveAnimations[i];
                if (ReferenceEquals(existing.Target, target) && ReferenceEquals(existing.Property, property))
                {
                    ActiveAnimations.RemoveAt(i);
                    existing.Registration.Dispose();
                    existing.Tcs.TrySetResult();
                }
            }

            target.SetValue(property, fromDouble);

            ActiveAnimation? item = null;
            var reg = ct.Register(() =>
            {
                Dispatcher.UIThread.Post(() =>
                {
                    if (item is not null && ActiveAnimations.Remove(item))
                    {
                        item.Registration.Dispose();
                        item.Tcs.TrySetResult();
                    }
                });
            });

            item = new ActiveAnimation
            {
                Target = target,
                Property = property,
                From = fromDouble,
                To = toDouble,
                StartTicks = Stopwatch.GetTimestamp(),
                DurationSeconds = Math.Max(0.001, durationMs / 1000.0),
                Easing = easing,
                Ct = ct,
                Registration = reg,
                Tcs = tcs
            };

            ActiveAnimations.Add(item);
            EnsureTimerRunning();
        }

        if (Dispatcher.UIThread.CheckAccess())
        {
            EnqueueOnUiThread();
        }
        else
        {
            Dispatcher.UIThread.Post(EnqueueOnUiThread);
        }

        await tcs.Task;
    }

    private static void EnsureTimerRunning()
    {
        if (_timer is null)
        {
            _timer = new DispatcherTimer(DispatcherPriority.Render)
            {
                Interval = TimeSpan.FromMilliseconds(8)
            };
            _timer.Tick += OnAnimationTick;
        }

        if (!_timer.IsEnabled)
        {
            _timer.Start();
        }
    }

    private static void OnAnimationTick(object? sender, EventArgs e)
    {
        if (ActiveAnimations.Count == 0)
        {
            _timer?.Stop();
            return;
        }

        long nowTicks = Stopwatch.GetTimestamp();
        double invFreq = 1.0 / Stopwatch.Frequency;

        for (int i = ActiveAnimations.Count - 1; i >= 0; i--)
        {
            var anim = ActiveAnimations[i];
            if (anim.Ct.IsCancellationRequested)
            {
                ActiveAnimations.RemoveAt(i);
                anim.Registration.Dispose();
                anim.Tcs.TrySetResult();
                continue;
            }

            double elapsedSeconds = (nowTicks - anim.StartTicks) * invFreq;
            double t = Math.Clamp(elapsedSeconds / anim.DurationSeconds, 0.0, 1.0);

            if (t >= 1.0)
            {
                anim.Target.SetValue(anim.Property, anim.To);
                ActiveAnimations.RemoveAt(i);
                anim.Registration.Dispose();
                anim.Tcs.TrySetResult();
            }
            else
            {
                double eased = anim.Easing.Ease(t);
                double value = anim.From + (anim.To - anim.From) * eased;
                anim.Target.SetValue(anim.Property, value);
            }
        }

        if (ActiveAnimations.Count == 0)
        {
            _timer?.Stop();
        }
    }

    public static void EnsureTransforms(
        Visual element,
        out TranslateTransform translate,
        out ScaleTransform scale,
        out RotateTransform rotate)
    {
        if (element.RenderTransform is TransformGroup tg &&
            tg.Children.Count == 3 &&
            tg.Children[0] is TranslateTransform tt &&
            tg.Children[1] is ScaleTransform st &&
            tg.Children[2] is RotateTransform rt)
        {
            translate = tt;
            scale = st;
            rotate = rt;
            return;
        }

        translate = new TranslateTransform();
        scale = new ScaleTransform(1, 1);
        rotate = new RotateTransform(0);
        element.RenderTransform = new TransformGroup
        {
            Children = { translate, scale, rotate }
        };
    }

    public static void CancelAndReset(ref CancellationTokenSource? cts)
    {
        if (cts is not null)
        {
            try
            {
                cts.Cancel();
            }
            catch
            {
            }
            cts.Dispose();
            cts = null;
        }
    }
}
