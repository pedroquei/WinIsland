using System.Runtime.InteropServices;
using Microsoft.Win32;
using Windows.ApplicationModel;
using Windows.System;

namespace WinIsland.Services;

internal readonly record struct StartupStatusInfo(
    bool IsEnabled,
    bool IsBlockedByUser,
    bool IsBlockedByPolicy,
    string? WarningMessage);

/// <summary>
/// Manages launch-at-login via MSIX Windows.ApplicationModel.StartupTask when packaged,
/// with an HKCU Run registry fallback when running unpackaged.
/// </summary>
internal static partial class StartupService
{
    private const string StartupTaskId = "WinIslandStartupTask";
    private const string RegistryRunKeyPath = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string RegistryValueName = "WinIsland";
    private const int AppModelErrorNoPackage = 15700;

    [LibraryImport("kernel32.dll")]
    private static partial int GetCurrentPackageFullName(ref uint packageFullNameLength, IntPtr packageFullName);

    private static bool HasPackageIdentity()
    {
        uint length = 0;
        return GetCurrentPackageFullName(ref length, IntPtr.Zero) != AppModelErrorNoPackage;
    }

    public static async Task<StartupStatusInfo> GetStatusAsync()
    {
        if (!HasPackageIdentity())
        {
            return GetRegistryStatus();
        }

        try
        {
            var task = await StartupTask.GetAsync(StartupTaskId);
            return MapState(task.State);
        }
        catch
        {
            return new StartupStatusInfo(false, false, false, "Não foi possível consultar a inicialização do Windows.");
        }
    }

    public static async Task<StartupStatusInfo> SetEnabledAsync(bool enable)
    {
        if (!HasPackageIdentity())
        {
            return SetRegistryEnabled(enable);
        }

        try
        {
            var task = await StartupTask.GetAsync(StartupTaskId);
            if (enable)
            {
                var nextState = task.State == StartupTaskState.Enabled
                    ? StartupTaskState.Enabled
                    : await task.RequestEnableAsync();
                return MapState(nextState);
            }

            if (task.State == StartupTaskState.Enabled || task.State == StartupTaskState.EnabledByPolicy)
            {
                task.Disable();
            }

            return MapState(task.State);
        }
        catch
        {
            return new StartupStatusInfo(false, false, false, "Não foi possível alterar a inicialização automática.");
        }
    }

    public static async Task OpenWindowsStartupSettingsAsync()
    {
        try
        {
            await Launcher.LaunchUriAsync(new Uri("ms-settings:startupapps"));
        }
        catch
        {
        }
    }

    private static StartupStatusInfo MapState(StartupTaskState state) => state switch
    {
        StartupTaskState.Enabled => new StartupStatusInfo(true, false, false, null),
        StartupTaskState.EnabledByPolicy => new StartupStatusInfo(true, false, true, "Ativado por política do administrador."),
        StartupTaskState.Disabled => new StartupStatusInfo(false, false, false, null),
        StartupTaskState.DisabledByUser => new StartupStatusInfo(
            false,
            true,
            false,
            "Desativado nas Configurações do Windows (Aplicativos > Inicialização)."),
        StartupTaskState.DisabledByPolicy => new StartupStatusInfo(
            false,
            false,
            true,
            "Bloqueado por política do administrador."),
        _ => new StartupStatusInfo(false, false, false, null)
    };

    private static StartupStatusInfo GetRegistryStatus()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(RegistryRunKeyPath, writable: false);
            string? val = key?.GetValue(RegistryValueName) as string;
            return new StartupStatusInfo(!string.IsNullOrWhiteSpace(val), false, false, null);
        }
        catch
        {
            return new StartupStatusInfo(false, false, false, null);
        }
    }

    private static StartupStatusInfo SetRegistryEnabled(bool enable)
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(RegistryRunKeyPath, writable: true)
                ?? Registry.CurrentUser.CreateSubKey(RegistryRunKeyPath, writable: true);

            if (enable)
            {
                string? exePath = Environment.ProcessPath;
                if (string.IsNullOrWhiteSpace(exePath))
                {
                    return new StartupStatusInfo(false, false, false, "Caminho do executável indisponível.");
                }

                key?.SetValue(RegistryValueName, $"\"{exePath}\"");
                return new StartupStatusInfo(true, false, false, null);
            }

            key?.DeleteValue(RegistryValueName, throwOnMissingValue: false);
            return new StartupStatusInfo(false, false, false, null);
        }
        catch
        {
            return new StartupStatusInfo(false, false, false, "Sem permissão para gravar na inicialização do registro.");
        }
    }
}
