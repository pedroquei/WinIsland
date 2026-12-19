using System.Diagnostics;
using System.Runtime.InteropServices;
using WinIsland.Interop;

namespace WinIsland.Services;

/// <summary>
/// Native Windows audio endpoint volume (Core Audio COM) and screen brightness controller.
/// 100% Native AOT-safe (uses direct COM vtables + dxva2.dll + WMI fallback).
/// </summary>
internal sealed class ControlCenterService
{
    private static readonly Guid ClsidMmDeviceEnumerator = new("BCDE0395-E52F-467C-8E3D-C4579291692E");
    private static readonly Guid IidImmDeviceEnumerator = new("A95664D2-9614-4F35-A746-DE8DB63617E6");
    private static readonly Guid IidIAudioEndpointVolume = new("5CDF2C82-841E-4546-9722-0CF74078229A");

    private const uint ClsctxAll = 0x17;
    private const int ERender = 0;
    private const int EMultimedia = 1;

    private CancellationTokenSource? _brightnessApplyCts;
    private bool? _supportsDdcBrightness;

    public unsafe bool TryGetVolume(out int percent, out bool isMuted)
    {
        percent = 50;
        isMuted = false;

        int coInit = NativeMethods.CoInitializeEx(0, 0x2);
        bool uninit = coInit >= 0;
        nint enumerator = 0;
        nint device = 0;
        nint epVol = 0;

        try
        {
            if (!TryGetAudioEndpointVolume(out enumerator, out device, out epVol))
            {
                return false;
            }

            void** vtbl = *(void***)epVol;
            float scalar = 0f;
            int hrLevel = ((delegate* unmanaged[Stdcall]<nint, float*, int>)vtbl[9])(epVol, &scalar); // GetMasterVolumeLevelScalar
            int mutedInt = 0;
            int hrMute = ((delegate* unmanaged[Stdcall]<nint, int*, int>)vtbl[15])(epVol, &mutedInt); // GetMute

            if (hrLevel >= 0)
            {
                percent = Math.Clamp((int)Math.Round(scalar * 100.0f), 0, 100);
            }
            if (hrMute >= 0)
            {
                isMuted = mutedInt != 0;
            }
            return hrLevel >= 0;
        }
        catch
        {
            return false;
        }
        finally
        {
            ReleaseCom(epVol);
            ReleaseCom(device);
            ReleaseCom(enumerator);
            if (uninit)
            {
                NativeMethods.CoUninitialize();
            }
        }
    }

    public unsafe bool TrySetVolume(int percent, bool? setMuted = null)
    {
        float scalar = Math.Clamp(percent, 0, 100) / 100.0f;

        int coInit = NativeMethods.CoInitializeEx(0, 0x2);
        bool uninit = coInit >= 0;
        nint enumerator = 0;
        nint device = 0;
        nint epVol = 0;

        try
        {
            if (!TryGetAudioEndpointVolume(out enumerator, out device, out epVol))
            {
                return false;
            }

            void** vtbl = *(void***)epVol;
            Guid ctx = Guid.Empty;
            int hr = ((delegate* unmanaged[Stdcall]<nint, float, Guid*, int>)vtbl[7])(epVol, scalar, &ctx); // SetMasterVolumeLevelScalar

            if (setMuted is bool muteVal)
            {
                ((delegate* unmanaged[Stdcall]<nint, int, Guid*, int>)vtbl[14])(epVol, muteVal ? 1 : 0, &ctx); // SetMute
            }

            return hr >= 0;
        }
        catch
        {
            return false;
        }
        finally
        {
            ReleaseCom(epVol);
            ReleaseCom(device);
            ReleaseCom(enumerator);
            if (uninit)
            {
                NativeMethods.CoUninitialize();
            }
        }
    }

    public bool TryToggleMute(out bool isMuted)
    {
        isMuted = false;
        if (!TryGetVolume(out int pct, out bool currentMute))
        {
            return false;
        }

        isMuted = !currentMute;
        return TrySetVolume(pct, setMuted: isMuted);
    }

    public async Task<(bool Supported, int Percent)> GetBrightnessAsync(nint windowHwnd)
    {
        if (TryGetDdcBrightness(windowHwnd, out int ddcPct))
        {
            _supportsDdcBrightness = true;
            return (true, ddcPct);
        }

        int? wmiPct = await TryGetWmiBrightnessAsync();
        if (wmiPct is int pct)
        {
            _supportsDdcBrightness = false;
            return (true, pct);
        }

        return (false, 75);
    }

    public void SetBrightnessDebounced(nint windowHwnd, int percent)
    {
        int clamped = Math.Clamp(percent, 0, 100);
        if (_supportsDdcBrightness == true && TrySetDdcBrightness(windowHwnd, clamped))
        {
            return;
        }

        _brightnessApplyCts?.Cancel();
        _brightnessApplyCts?.Dispose();
        var cts = new CancellationTokenSource();
        _brightnessApplyCts = cts;

        _ = Task.Run(async () =>
        {
            try
            {
                await Task.Delay(55, cts.Token);
                if (cts.Token.IsCancellationRequested)
                {
                    return;
                }

                if (_supportsDdcBrightness != false && TrySetDdcBrightness(windowHwnd, clamped))
                {
                    _supportsDdcBrightness = true;
                    return;
                }

                _supportsDdcBrightness ??= false;
                await TrySetWmiBrightnessAsync(clamped);
            }
            catch
            {
            }
        }, cts.Token);
    }

    public static void TriggerClipboardHistory()
    {
        try
        {
            NativeMethods.keybd_event(NativeMethods.VK_LWIN, 0, 0, 0);
            NativeMethods.keybd_event(NativeMethods.VK_V, 0, 0, 0);
            NativeMethods.keybd_event(NativeMethods.VK_V, 0, NativeMethods.KEYEVENTF_KEYUP, 0);
            NativeMethods.keybd_event(NativeMethods.VK_LWIN, 0, NativeMethods.KEYEVENTF_KEYUP, 0);
        }
        catch
        {
        }
    }

    public static void LockScreen()
    {
        try
        {
            NativeMethods.LockWorkStation();
        }
        catch
        {
        }
    }

    private static unsafe bool TryGetAudioEndpointVolume(out nint enumerator, out nint device, out nint epVol)
    {
        enumerator = 0;
        device = 0;
        epVol = 0;

        Guid clsid = ClsidMmDeviceEnumerator;
        Guid iidEnum = IidImmDeviceEnumerator;
        int hr = NativeMethods.CoCreateInstance(ref clsid, 0, ClsctxAll, ref iidEnum, out enumerator);
        if (hr < 0 || enumerator == 0)
        {
            return false;
        }

        void** enumVtbl = *(void***)enumerator;
        // IMMDeviceEnumerator::GetDefaultAudioEndpoint = slot 4
        nint dev = 0;
        hr = ((delegate* unmanaged[Stdcall]<nint, int, int, nint*, int>)enumVtbl[4])(enumerator, ERender, EMultimedia, &dev);
        device = dev;
        if (hr < 0 || device == 0)
        {
            return false;
        }

        void** devVtbl = *(void***)device;
        Guid iidVol = IidIAudioEndpointVolume;
        nint vol = 0;
        // IMMDevice::Activate = slot 3
        hr = ((delegate* unmanaged[Stdcall]<nint, Guid*, uint, nint, nint*, int>)devVtbl[3])(device, &iidVol, ClsctxAll, 0, &vol);
        epVol = vol;
        return hr >= 0 && epVol != 0;
    }

    private static unsafe void ReleaseCom(nint ptr)
    {
        if (ptr != 0)
        {
            void** vtbl = *(void***)ptr;
            ((delegate* unmanaged[Stdcall]<nint, uint>)vtbl[2])(ptr);
        }
    }

    private static bool TryGetDdcBrightness(nint hwnd, out int percent)
    {
        percent = 75;
        try
        {
            nint hMonitor = NativeMethods.MonitorFromWindow(hwnd, NativeMethods.MONITOR_DEFAULTTOPRIMARY);
            if (hMonitor == 0 ||
                !NativeMethods.GetNumberOfPhysicalMonitorsFromHMONITOR(hMonitor, out uint count) ||
                count == 0)
            {
                return false;
            }

            var monitors = new NativeMethods.PHYSICAL_MONITOR[count];
            if (!NativeMethods.GetPhysicalMonitorsFromHMONITOR(hMonitor, count, monitors))
            {
                return false;
            }

            try
            {
                if (NativeMethods.GetMonitorBrightness(monitors[0].hPhysicalMonitor, out uint min, out uint cur, out uint max) &&
                    max > min)
                {
                    percent = Math.Clamp((int)Math.Round(((cur - min) * 100.0) / (max - min)), 0, 100);
                    return true;
                }
            }
            finally
            {
                NativeMethods.DestroyPhysicalMonitors(count, monitors);
            }
        }
        catch
        {
        }

        return false;
    }

    private static bool TrySetDdcBrightness(nint hwnd, int percent)
    {
        try
        {
            nint hMonitor = NativeMethods.MonitorFromWindow(hwnd, NativeMethods.MONITOR_DEFAULTTOPRIMARY);
            if (hMonitor == 0 ||
                !NativeMethods.GetNumberOfPhysicalMonitorsFromHMONITOR(hMonitor, out uint count) ||
                count == 0)
            {
                return false;
            }

            var monitors = new NativeMethods.PHYSICAL_MONITOR[count];
            if (!NativeMethods.GetPhysicalMonitorsFromHMONITOR(hMonitor, count, monitors))
            {
                return false;
            }

            try
            {
                if (NativeMethods.GetMonitorBrightness(monitors[0].hPhysicalMonitor, out uint min, out _, out uint max) &&
                    max > min)
                {
                    uint target = (uint)Math.Round(min + ((max - min) * (percent / 100.0)));
                    return NativeMethods.SetMonitorBrightness(monitors[0].hPhysicalMonitor, target);
                }
            }
            finally
            {
                NativeMethods.DestroyPhysicalMonitors(count, monitors);
            }
        }
        catch
        {
        }

        return false;
    }

    private static async Task<int?> TryGetWmiBrightnessAsync()
    {
        try
        {
            var psi = new ProcessStartInfo("powershell.exe",
                "-NoProfile -NonInteractive -WindowStyle Hidden -Command \"(Get-CimInstance -Namespace root/WMI -ClassName WmiMonitorBrightness | Select-Object -First 1 -ExpandProperty CurrentBrightness)\"")
            {
                CreateNoWindow = true,
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true
            };

            using var proc = Process.Start(psi);
            if (proc is null)
            {
                return null;
            }

            string output = (await proc.StandardOutput.ReadToEndAsync()).Trim();
            await proc.WaitForExitAsync();
            if (proc.ExitCode == 0 && int.TryParse(output, out int val))
            {
                return Math.Clamp(val, 0, 100);
            }
        }
        catch
        {
        }

        return null;
    }

    private static async Task TrySetWmiBrightnessAsync(int percent)
    {
        try
        {
            var psi = new ProcessStartInfo("powershell.exe",
                $"-NoProfile -NonInteractive -WindowStyle Hidden -Command \"Get-CimInstance -Namespace root/WMI -ClassName WmiMonitorBrightnessMethods | Invoke-CimMethod -MethodName WmiSetBrightness -Arguments @{{Timeout=1;Brightness={percent}}} | Out-Null\"")
            {
                CreateNoWindow = true,
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true
            };

            using var proc = Process.Start(psi);
            if (proc is not null)
            {
                await proc.WaitForExitAsync();
            }
        }
        catch
        {
        }
    }
}
