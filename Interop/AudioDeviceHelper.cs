using System.Runtime.InteropServices;

namespace WinIsland.Interop;

/// <summary>
/// Reads the default Windows audio render endpoint ID directly via MMDevice COM vtables,
/// avoiding WinRT Windows.Media.Devices calls that fail-fast in unpackaged WinUI 3 apps.
/// </summary>
internal static unsafe partial class AudioDeviceHelper
{
    private static readonly Guid ClsidMMDeviceEnumerator = new("BCDE0395-E52F-467C-8E3D-C4579291692E");
    private static readonly Guid IidIMMDeviceEnumerator = new("A95664D2-9614-4F35-A746-DE8DB63617E6");
    private const uint ClsctxAll = 23; // INPROC_SERVER | INPROC_HANDLER | LOCAL_SERVER
    private const uint ERender = 0;
    private const uint EConsole = 0;

    [LibraryImport("ole32.dll")]
    private static partial int CoCreateInstance(
        in Guid rclsid,
        nint pUnkOuter,
        uint dwClsContext,
        in Guid riid,
        out nint ppv);

    public static string GetDefaultRenderDeviceId()
    {
        nint enumerator = 0;
        nint device = 0;
        nint idPtr = 0;

        try
        {
            int hr = CoCreateInstance(ClsidMMDeviceEnumerator, 0, ClsctxAll, IidIMMDeviceEnumerator, out enumerator);
            if (hr < 0 || enumerator == 0)
            {
                return string.Empty;
            }

            void** enumVtbl = *(void***)enumerator;
            var getDefault = (delegate* unmanaged[Stdcall]<nint, uint, uint, nint*, int>)enumVtbl[4];
            hr = getDefault(enumerator, ERender, EConsole, &device);
            if (hr < 0 || device == 0)
            {
                return string.Empty;
            }

            void** devVtbl = *(void***)device;
            var getId = (delegate* unmanaged[Stdcall]<nint, nint*, int>)devVtbl[5];
            hr = getId(device, &idPtr);
            if (hr < 0 || idPtr == 0)
            {
                return string.Empty;
            }

            return Marshal.PtrToStringUni(idPtr) ?? string.Empty;
        }
        catch
        {
            return string.Empty;
        }
        finally
        {
            if (idPtr != 0)
            {
                Marshal.FreeCoTaskMem(idPtr);
            }
            if (device != 0)
            {
                void** devVtbl = *(void***)device;
                ((delegate* unmanaged[Stdcall]<nint, uint>)devVtbl[2])(device);
            }
            if (enumerator != 0)
            {
                void** enumVtbl = *(void***)enumerator;
                ((delegate* unmanaged[Stdcall]<nint, uint>)enumVtbl[2])(enumerator);
            }
        }
    }
}
