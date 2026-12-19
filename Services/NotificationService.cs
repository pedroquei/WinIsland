using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.WindowsRuntime;
using Windows.Foundation;
using Windows.Storage.Streams;
using Windows.System;
using Windows.UI.Notifications;
using Windows.UI.Notifications.Management;
using WinIsland.Interop;
using WinIsland.Models;

namespace WinIsland.Services;

/// <summary>
/// Event-driven Windows Notification Listener (requires MSIX package identity + userNotificationListener capability).
/// Degrades cleanly when running as an unpackaged portable executable.
/// </summary>
internal sealed partial class NotificationService : IDisposable
{
    private const int AppModelErrorNoPackage = 15700;

    [LibraryImport("kernel32.dll")]
    private static partial int GetCurrentPackageFullName(ref uint packageFullNameLength, IntPtr packageFullName);

    private UserNotificationListener? _listener;
    private readonly HashSet<uint> _seenIds = [];
    private readonly object _sync = new();
    private uint _demoCounter = 900_000;
    private bool _disposed;

    public bool IsUnpackagedMode { get; private set; }
    public UserNotificationListenerAccessStatus AccessStatus { get; private set; } =
        UserNotificationListenerAccessStatus.Unspecified;

    public event Action<IslandNotification>? NotificationReceived;
    public event Action<UserNotificationListenerAccessStatus>? AccessStatusChanged;

    private static bool HasPackageIdentity()
    {
        uint length = 0;
        int result = GetCurrentPackageFullName(ref length, IntPtr.Zero);
        return result != AppModelErrorNoPackage;
    }

    /// <summary>
    /// Must be called on the UI thread because RequestAccessAsync shows the Windows consent prompt.
    /// </summary>
    public async Task InitializeAsync()
    {
        if (!HasPackageIdentity())
        {
            IsUnpackagedMode = true;
            AccessStatus = UserNotificationListenerAccessStatus.Denied;
            AccessStatusChanged?.Invoke(AccessStatus);
            return;
        }

        try
        {
            _listener = UserNotificationListener.Current;
            AccessStatus = await _listener.RequestAccessAsync();
            AccessStatusChanged?.Invoke(AccessStatus);

            if (AccessStatus == UserNotificationListenerAccessStatus.Allowed)
            {
                await SeedExistingNotificationsAsync();
                _listener.NotificationChanged += OnNotificationChanged;
            }
        }
        catch
        {
            AccessStatus = UserNotificationListenerAccessStatus.Denied;
            AccessStatusChanged?.Invoke(AccessStatus);
        }
    }

    public async Task RetryAccessAsync()
    {
        if (IsUnpackagedMode || !HasPackageIdentity())
        {
            IsUnpackagedMode = true;
            EmitInfoNotification(
                "Modo executável portátil",
                "O leitor de notificações nativo do Windows exige identidade MSIX. Mídia, clima, timer e eventos do sistema funcionam normalmente.");
            return;
        }

        if (_listener is null)
        {
            await InitializeAsync();
            return;
        }

        try
        {
            var status = _listener.GetAccessStatus();
            if (status == UserNotificationListenerAccessStatus.Unspecified)
            {
                status = await _listener.RequestAccessAsync();
            }

            AccessStatus = status;
            AccessStatusChanged?.Invoke(AccessStatus);

            if (status == UserNotificationListenerAccessStatus.Allowed)
            {
                _listener.NotificationChanged -= OnNotificationChanged;
                await SeedExistingNotificationsAsync();
                _listener.NotificationChanged += OnNotificationChanged;
            }
            else if (status == UserNotificationListenerAccessStatus.Denied)
            {
                await OpenNotificationSettingsAsync();
            }
        }
        catch
        {
            await OpenNotificationSettingsAsync();
        }
    }

    public static async Task OpenNotificationSettingsAsync()
    {
        try
        {
            await Launcher.LaunchUriAsync(new Uri("ms-settings:privacy-notifications"));
        }
        catch
        {
        }
    }

    public void EmitDemoNotification()
    {
        EmitInfoNotification(
            "Notificações ativas na ilha",
            "Quando chegarem alertas do Windows, eles vão deslizar suavemente do topo da tela.");
    }

    private void EmitInfoNotification(string title, string body)
    {
        uint id = ++_demoCounter;
        byte[]? logoBytes = null;
        string logoPath = Path.Combine(AppContext.BaseDirectory, "Assets", "WinIslandLogo.png");
        if (File.Exists(logoPath))
        {
            try
            {
                logoBytes = File.ReadAllBytes(logoPath);
            }
            catch
            {
            }
        }

        var demo = new IslandNotification(
            Id: id,
            AppName: "WinIsland",
            Title: title,
            Body: body,
            CreatedAt: DateTimeOffset.Now,
            AppLogoBytes: logoBytes);

        NotificationReceived?.Invoke(demo);
    }

    private async Task SeedExistingNotificationsAsync()
    {
        if (_listener is null)
        {
            return;
        }

        try
        {
            var existing = await _listener.GetNotificationsAsync(NotificationKinds.Toast);
            lock (_sync)
            {
                foreach (var n in existing)
                {
                    _seenIds.Add(n.Id);
                }
            }
        }
        catch
        {
        }
    }

    private void OnNotificationChanged(UserNotificationListener sender, UserNotificationChangedEventArgs args)
    {
        if (_disposed)
        {
            return;
        }

        if (args.ChangeKind == UserNotificationChangedKind.Added)
        {
            _ = ProcessNotificationAsync(args.UserNotificationId);
        }
        else if (args.ChangeKind == UserNotificationChangedKind.Removed)
        {
            lock (_sync)
            {
                _seenIds.Remove(args.UserNotificationId);
            }
        }
    }

    private async Task ProcessNotificationAsync(uint notificationId)
    {
        if (_disposed || _listener is null)
        {
            return;
        }

        if (_listener.GetAccessStatus() != UserNotificationListenerAccessStatus.Allowed)
        {
            return;
        }

        lock (_sync)
        {
            if (!_seenIds.Add(notificationId))
            {
                return;
            }
        }

        try
        {
            UserNotification? notif = _listener.GetNotification(notificationId);
            if (notif is null)
            {
                return;
            }

            string appName = notif.AppInfo?.DisplayInfo?.DisplayName?.Trim() ?? "Windows";
            string? aumid = notif.AppInfo?.AppUserModelId;
            string title = string.Empty;
            string body = string.Empty;

            var binding = notif.Notification?.Visual?.GetBinding(KnownNotificationBindings.ToastGeneric);
            if (binding is not null)
            {
                var texts = binding.GetTextElements();
                if (texts.Count > 0)
                {
                    title = texts[0].Text?.Trim() ?? string.Empty;
                }
                if (texts.Count > 1)
                {
                    var bodyParts = new List<string>(texts.Count - 1);
                    for (int i = 1; i < texts.Count; i++)
                    {
                        string part = texts[i].Text?.Trim() ?? string.Empty;
                        if (!string.IsNullOrEmpty(part))
                        {
                            bodyParts.Add(part);
                        }
                    }
                    body = string.Join(" · ", bodyParts);
                }
            }

            if (string.IsNullOrEmpty(title) && string.IsNullOrEmpty(body))
            {
                return;
            }

            if (string.IsNullOrEmpty(title))
            {
                title = appName;
            }

            byte[]? logoBytes = null;
            bool isAntigravityToast = IsAntigravityNotification(aumid, appName, title, body);
            if (isAntigravityToast)
            {
                if (string.IsNullOrWhiteSpace(appName) ||
                    appName.Contains("Visual Studio Code", StringComparison.OrdinalIgnoreCase))
                {
                    appName = "Antigravity";
                }

                logoBytes = await ResolveAntigravityLogoAsync();
            }

            if (logoBytes is null or { Length: 0 })
            {
                try
                {
                    var logoRef = notif.AppInfo?.DisplayInfo?.GetLogo(new Size(64, 64));
                    if (logoRef is not null)
                    {
                        logoBytes = await ReadStreamBytesAsync(logoRef);
                    }
                }
                catch
                {
                }
            }

            if (logoBytes is null or { Length: 0 })
            {
                logoBytes = await AppIconResolver.ResolveFromAumidAsync(aumid, sizePx: 64);
            }

            var model = new IslandNotification(
                Id: notif.Id,
                AppName: appName,
                Title: title,
                Body: body,
                CreatedAt: notif.CreationTime,
                AppLogoBytes: logoBytes);

            NotificationReceived?.Invoke(model);
        }
        catch
        {
        }
    }

    private static async Task<byte[]?> ReadStreamBytesAsync(IRandomAccessStreamReference streamRef)
    {
        try
        {
            using var stream = await streamRef.OpenReadAsync();
            if (stream.Size == 0 || stream.Size > 4 * 1024 * 1024)
            {
                return null;
            }

            var buffer = new byte[stream.Size];
            await stream.ReadAsync(buffer.AsBuffer(), (uint)buffer.Length, InputStreamOptions.None);
            return buffer;
        }
        catch
        {
            return null;
        }
    }

    private static bool IsAntigravityNotification(string? aumid, string appName, string title, string body)
    {
        if (!string.IsNullOrWhiteSpace(aumid) &&
            aumid.Contains("Antigravity", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        if (title.Contains("Antigravity", StringComparison.OrdinalIgnoreCase) ||
            body.Contains("Antigravity", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        bool isVsCodeSender =
            (!string.IsNullOrWhiteSpace(aumid) && aumid.Contains("VisualStudioCode", StringComparison.OrdinalIgnoreCase)) ||
            appName.Contains("Visual Studio Code", StringComparison.OrdinalIgnoreCase);

        if (!isVsCodeSender)
        {
            return false;
        }

        try
        {
            bool vsCodeRunning = Process.GetProcessesByName("Code").Length > 0;
            bool antigravityRunning =
                Process.GetProcessesByName("Antigravity IDE").Length > 0 ||
                Process.GetProcessesByName("Antigravity").Length > 0;
            return !vsCodeRunning && antigravityRunning;
        }
        catch
        {
            return false;
        }
    }

    private static async Task<byte[]?> ResolveAntigravityLogoAsync()
    {
        var candidates = new List<string>();

        foreach (string procName in new[] { "Antigravity IDE", "Antigravity" })
        {
            try
            {
                foreach (var proc in Process.GetProcessesByName(procName))
                {
                    try
                    {
                        string? dir = Path.GetDirectoryName(proc.MainModule?.FileName);
                        if (!string.IsNullOrWhiteSpace(dir))
                        {
                            candidates.Add(Path.Combine(dir, "resources", "app", "extensions", "agy", "img", "logo.png"));
                            candidates.Add(Path.Combine(dir, "resources", "app", "resources", "win32", "code_70x70.png"));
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
        }

        string localPrograms = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "Programs");
        candidates.Add(Path.Combine(localPrograms, "Antigravity IDE", "resources", "app", "extensions", "agy", "img", "logo.png"));
        candidates.Add(Path.Combine(localPrograms, "Antigravity", "resources", "app", "extensions", "agy", "img", "logo.png"));
        candidates.Add(Path.Combine(localPrograms, "Antigravity IDE", "resources", "app", "resources", "win32", "code_70x70.png"));

        foreach (string path in candidates)
        {
            if (File.Exists(path))
            {
                try
                {
                    byte[] fileBytes = File.ReadAllBytes(path);
                    if (fileBytes.Length > 0)
                    {
                        return fileBytes;
                    }
                }
                catch
                {
                }
            }
        }

        return await AppIconResolver.ResolveFromAumidAsync("Google.AntigravityIDE", sizePx: 64)
            ?? await AppIconResolver.ResolveFromAumidAsync("Google.Antigravity", sizePx: 64);
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }
        _disposed = true;

        if (_listener is not null)
        {
            _listener.NotificationChanged -= OnNotificationChanged;
            _listener = null;
        }
    }
}
