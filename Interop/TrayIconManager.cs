using System.Runtime.InteropServices;

namespace WinIsland.Interop;

/// <summary>
/// Native Win32 system tray icon + context menu manager (zero external dependencies, Native AOT-safe).
/// </summary>
internal sealed unsafe class TrayIconManager : IDisposable
{
    private const uint TrayIconId = 1;

    private const uint CmdToggleVisibility = 1001;
    private const uint CmdTogglePin = 1002;
    private const uint CmdOpenSettings = 1003;
    private const uint CmdTestNotification = 1004;
    private const uint CmdTestSystemEvent = 1005;
    private const uint CmdNotificationSettings = 1006;
    private const uint CmdExit = 1007;

    private readonly nint _hwnd;
    private nint _hIcon;
    private bool _added;
    private bool _disposed;

    public Func<bool>? IsPinnedProvider { get; set; }
    public event Action? ToggleVisibilityRequested;
    public event Action? TogglePinRequested;
    public event Action? OpenSettingsRequested;
    public event Action? TestNotificationRequested;
    public event Action? TestSystemEventRequested;
    public event Action? NotificationSettingsRequested;
    public event Action? ExitRequested;

    public TrayIconManager(nint hwnd, string iconPath, string tooltip)
    {
        _hwnd = hwnd;

        if (File.Exists(iconPath))
        {
            int cx = Math.Max(16, NativeMethods.GetSystemMetrics(NativeMethods.SM_CXSMICON));
            int cy = Math.Max(16, NativeMethods.GetSystemMetrics(NativeMethods.SM_CYSMICON));
            _hIcon = NativeMethods.LoadImageW(
                0,
                iconPath,
                NativeMethods.IMAGE_ICON,
                cx,
                cy,
                NativeMethods.LR_LOADFROMFILE);
        }

        var data = new NativeMethods.NOTIFYICONDATAW
        {
            cbSize = (uint)sizeof(NativeMethods.NOTIFYICONDATAW),
            hWnd = _hwnd,
            uID = TrayIconId,
            uFlags = NativeMethods.NIF_MESSAGE | NativeMethods.NIF_TIP | (_hIcon != 0 ? NativeMethods.NIF_ICON : 0),
            uCallbackMessage = NativeMethods.WM_TRAYICON,
            hIcon = _hIcon
        };

        CopyTooltip(tooltip, data.szTip, 128);
        _added = NativeMethods.Shell_NotifyIconW(NativeMethods.NIM_ADD, ref data);
    }

    public void HandleTrayMessage(nint lParam)
    {
        uint msg = (uint)(lParam.ToInt64() & 0xFFFF);
        if (msg == NativeMethods.WM_LBUTTONUP)
        {
            OpenSettingsRequested?.Invoke();
        }
        else if (msg == NativeMethods.WM_RBUTTONUP || msg == NativeMethods.WM_CONTEXTMENU)
        {
            ShowContextMenu();
        }
    }

    private void ShowContextMenu()
    {
        nint menu = NativeMethods.CreatePopupMenu();
        if (menu == 0)
        {
            return;
        }

        try
        {
            bool isPinned = IsPinnedProvider?.Invoke() ?? false;

            NativeMethods.AppendMenuW(menu, NativeMethods.MF_STRING, CmdOpenSettings, "Configurações do WinIsland");
            NativeMethods.AppendMenuW(menu, NativeMethods.MF_SEPARATOR, 0, null);
            NativeMethods.AppendMenuW(menu, NativeMethods.MF_STRING, CmdToggleVisibility, "Mostrar / Ocultar Ilha");
            NativeMethods.AppendMenuW(
                menu,
                NativeMethods.MF_STRING | (isPinned ? NativeMethods.MF_CHECKED : 0),
                CmdTogglePin,
                "Manter sempre visível");
            NativeMethods.AppendMenuW(menu, NativeMethods.MF_SEPARATOR, 0, null);
            NativeMethods.AppendMenuW(menu, NativeMethods.MF_STRING, CmdTestNotification, "Testar notificação na ilha");
            NativeMethods.AppendMenuW(menu, NativeMethods.MF_STRING, CmdTestSystemEvent, "Testar evento do sistema");
            NativeMethods.AppendMenuW(menu, NativeMethods.MF_STRING, CmdNotificationSettings, "Permissão de notificações do Windows");
            NativeMethods.AppendMenuW(menu, NativeMethods.MF_SEPARATOR, 0, null);
            NativeMethods.AppendMenuW(menu, NativeMethods.MF_STRING, CmdExit, "Sair do WinIsland");

            NativeMethods.GetCursorPos(out var pt);
            NativeMethods.SetForegroundWindow(_hwnd);

            uint cmd = NativeMethods.TrackPopupMenuEx(
                menu,
                NativeMethods.TPM_RETURNCMD | NativeMethods.TPM_RIGHTBUTTON | NativeMethods.TPM_BOTTOMALIGN,
                pt.X,
                pt.Y,
                _hwnd,
                0);

            NativeMethods.PostMessageW(_hwnd, NativeMethods.WM_NULL, 0, 0);

            switch (cmd)
            {
                case CmdToggleVisibility:
                    ToggleVisibilityRequested?.Invoke();
                    break;
                case CmdTogglePin:
                    TogglePinRequested?.Invoke();
                    break;
                case CmdOpenSettings:
                    OpenSettingsRequested?.Invoke();
                    break;
                case CmdTestNotification:
                    TestNotificationRequested?.Invoke();
                    break;
                case CmdTestSystemEvent:
                    TestSystemEventRequested?.Invoke();
                    break;
                case CmdNotificationSettings:
                    NotificationSettingsRequested?.Invoke();
                    break;
                case CmdExit:
                    ExitRequested?.Invoke();
                    break;
            }
        }
        finally
        {
            NativeMethods.DestroyMenu(menu);
        }
    }

    private static void CopyTooltip(string text, char* buffer, int maxLength)
    {
        int len = Math.Min(text.Length, maxLength - 1);
        for (int i = 0; i < len; i++)
        {
            buffer[i] = text[i];
        }
        buffer[len] = '\0';
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }
        _disposed = true;

        if (_added)
        {
            var data = new NativeMethods.NOTIFYICONDATAW
            {
                cbSize = (uint)sizeof(NativeMethods.NOTIFYICONDATAW),
                hWnd = _hwnd,
                uID = TrayIconId
            };
            NativeMethods.Shell_NotifyIconW(NativeMethods.NIM_DELETE, ref data);
            _added = false;
        }

        if (_hIcon != 0)
        {
            NativeMethods.DestroyIcon(_hIcon);
            _hIcon = 0;
        }
    }
}
