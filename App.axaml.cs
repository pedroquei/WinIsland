using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using Avalonia.Threading;

namespace WinIsland;

public partial class App : Application
{
    private MainWindow? _mainWindow;
    private EventWaitHandle? _openSettingsEvent;
    private Thread? _activationListenerThread;
    private volatile bool _isShuttingDown;

    public override void Initialize()
    {
        AvaloniaXamlLoader.Load(this);
    }

    public override void OnFrameworkInitializationCompleted()
    {
        AppDomain.CurrentDomain.UnhandledException += OnDomainUnhandledException;
        TaskScheduler.UnobservedTaskException += OnUnobservedTaskException;

        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            desktop.ShutdownMode = ShutdownMode.OnMainWindowClose;
            _mainWindow = new MainWindow();
            desktop.MainWindow = _mainWindow;
            desktop.ShutdownRequested += (_, _) => StopActivationListener();
            desktop.Exit += (_, _) => StopActivationListener();
            StartActivationListener();
        }

        base.OnFrameworkInitializationCompleted();
    }

    private void StartActivationListener()
    {
        try
        {
            _openSettingsEvent = new EventWaitHandle(false, EventResetMode.AutoReset, Program.OpenSettingsEventName);
            _activationListenerThread = new Thread(() =>
            {
                while (!_isShuttingDown && _openSettingsEvent is { } ev)
                {
                    try
                    {
                        ev.WaitOne();
                        if (_isShuttingDown)
                        {
                            break;
                        }

                        Dispatcher.UIThread.Post(() => _mainWindow?.OpenSettingsWindow());
                    }
                    catch
                    {
                        break;
                    }
                }
            })
            {
                IsBackground = true,
                Name = "WinIslandActivationListener"
            };
            _activationListenerThread.Start();
        }
        catch
        {
        }
    }

    private void StopActivationListener()
    {
        _isShuttingDown = true;
        try
        {
            _openSettingsEvent?.Set();
            _openSettingsEvent?.Dispose();
            _openSettingsEvent = null;
        }
        catch
        {
        }
    }

    private static void OnDomainUnhandledException(object sender, UnhandledExceptionEventArgs e)
    {
        LogFatal("AppDomain.UnhandledException", e.ExceptionObject as Exception, e.ExceptionObject?.ToString());
    }

    private static void OnUnobservedTaskException(object? sender, UnobservedTaskExceptionEventArgs e)
    {
        LogFatal("TaskScheduler.UnobservedTaskException", e.Exception, e.Exception.Message);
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
}
