using Avalonia;

namespace WinIsland;

internal static class Program
{
    internal const string SingleInstanceMutexName = @"Local\WinIsland_SingleInstance_Mutex";
    internal const string OpenSettingsEventName = @"Local\WinIsland_OpenSettings_Event";

    private static Mutex? _instanceMutex;

    [STAThread]
    public static void Main(string[] args)
    {
        _instanceMutex = new Mutex(initiallyOwned: true, SingleInstanceMutexName, out bool createdNew);
        if (!createdNew)
        {
            try
            {
                using var openEvent = EventWaitHandle.OpenExisting(OpenSettingsEventName);
                openEvent.Set();
            }
            catch
            {
            }

            _instanceMutex.Dispose();
            return;
        }

        try
        {
            BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);
        }
        finally
        {
            try
            {
                _instanceMutex.ReleaseMutex();
            }
            catch
            {
            }
            _instanceMutex.Dispose();
        }
    }

    public static AppBuilder BuildAvaloniaApp() =>
        AppBuilder.Configure<App>()
            .UsePlatformDetect()
            .With(new Win32PlatformOptions
            {
                RenderingMode =
                [
                    Win32RenderingMode.AngleEgl,
                    Win32RenderingMode.Software
                ],
                CompositionMode =
                [
                    Win32CompositionMode.WinUIComposition,
                    Win32CompositionMode.DirectComposition,
                    Win32CompositionMode.RedirectionSurface
                ],
                DpiAwareness = Win32DpiAwareness.PerMonitorDpiAware
            })
            .LogToTrace();
}
