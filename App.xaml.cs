using Microsoft.UI.Xaml;
using Microsoft.Windows.AppLifecycle;

namespace WinIsland;

public partial class App : Application
{
    private const string SingleInstanceKey = "WinIsland_MainInstance";
    private MainWindow? _window;

    public App()
    {
        UnhandledException += OnAppUnhandledException;
        AppDomain.CurrentDomain.UnhandledException += OnDomainUnhandledException;
        InitializeComponent();
    }

    private static void OnAppUnhandledException(object sender, Microsoft.UI.Xaml.UnhandledExceptionEventArgs e)
    {
        LogFatal("WinUI.UnhandledException", e.Exception, e.Message);
    }

    private static void OnDomainUnhandledException(object sender, System.UnhandledExceptionEventArgs e)
    {
        LogFatal("AppDomain.UnhandledException", e.ExceptionObject as Exception, e.ExceptionObject?.ToString());
    }

    internal static void LogFatal(string source, Exception? ex, string? fallbackMessage)
    {
        try
        {
            string logDir = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "WinIsland");
            Directory.CreateDirectory(logDir);
            string logPath = Path.Combine(logDir, "winisland_crash.log");
            File.AppendAllText(
                logPath,
                $"[{DateTimeOffset.Now:O}] {source}: {ex?.ToString() ?? fallbackMessage ?? "unknown"}{Environment.NewLine}");
        }
        catch
        {
        }
    }

    protected override async void OnLaunched(LaunchActivatedEventArgs args)
    {
        try
        {
            var mainInstance = AppInstance.FindOrRegisterForKey(SingleInstanceKey);
            if (!mainInstance.IsCurrent)
            {
                var activationArgs = AppInstance.GetCurrent().GetActivatedEventArgs();
                await mainInstance.RedirectActivationToAsync(activationArgs);
                Exit();
                return;
            }

            mainInstance.Activated += OnSecondaryActivation;
        }
        catch
        {
        }

        _window = new MainWindow();
        _window.Activate();
    }

    private void OnSecondaryActivation(object? sender, AppActivationArguments e)
    {
        _window?.DispatcherQueue.TryEnqueue(() => _window?.OpenSettingsWindow());
    }
}
