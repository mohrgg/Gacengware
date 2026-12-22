using System.Runtime.InteropServices;
using Gacengware.Core;

namespace Gacengware.Interop;

public sealed record AudioDeviceInfo(string Id, string FriendlyName, bool IsDefault);

public interface IAudioBackend
{
    bool IsAvailable { get; }
    IReadOnlyList<AudioDeviceInfo> EnumeratePlaybackDevices();
    string? GetDefaultPlaybackDeviceId();
    bool TrySetDefaultPlaybackDevice(string deviceId);
}

public sealed class LiveAudioBackend : IAudioBackend
{
    private const int StgmRead = 0;
    private const uint DeviceStateActive = 0x00000001;

    private static readonly PropertyKey PkeyDeviceFriendlyName = new(
        new Guid("a45c254e-df1c-4efd-8020-67d146a850e0"),
        14);

    private readonly Logger _logger;
    public bool IsAvailable { get; }

    public LiveAudioBackend(Logger logger)
    {
        _logger = logger;
        try
        {
            IReadOnlyList<AudioDeviceInfo> devices = EnumeratePlaybackDevices();
            IsAvailable = true;
            _logger.Info($"Core Audio ready ({devices.Count} playback device{(devices.Count == 1 ? "" : "s")} detected).");
            foreach (AudioDeviceInfo d in devices)
            {
                _logger.Info($"Audio Device: {d.FriendlyName} Default={d.IsDefault}");
            }
        }
        catch (Exception ex)
        {
            IsAvailable = false;
            _logger.Warn($"Core Audio unavailable: {ex.Message}");
        }
    }

    public IReadOnlyList<AudioDeviceInfo> EnumeratePlaybackDevices()
    {
        var result = new List<AudioDeviceInfo>();
        IMMDeviceEnumerator? enumerator = null;
        IMMDeviceCollection? collection = null;
        string? defaultId = null;

        try
        {
            enumerator = (IMMDeviceEnumerator)new MMDeviceEnumeratorComObject();

            if (enumerator.GetDefaultAudioEndpoint(EDataFlow.Render, ERole.Console, out IMMDevice? defaultDevice) == 0
                && defaultDevice is not null)
            {
                try
                {
                    if (defaultDevice.GetId(out string id) == 0)
                    {
                        defaultId = id;
                    }
                }
                finally
                {
                    Marshal.ReleaseComObject(defaultDevice);
                }
            }

            if (enumerator.EnumAudioEndpoints(EDataFlow.Render, DeviceStateActive, out collection) != 0
                || collection is null)
            {
                return result;
            }

            if (collection.GetCount(out uint count) != 0)
            {
                return result;
            }

            for (uint i = 0; i < count; i++)
            {
                if (collection.Item(i, out IMMDevice? device) != 0 || device is null)
                {
                    continue;
                }

                try
                {
                    if (device.GetId(out string id) != 0 || string.IsNullOrWhiteSpace(id))
                    {
                        continue;
                    }

                    string name = ReadFriendlyName(device) ?? id;
                    bool isDefault = string.Equals(id, defaultId, StringComparison.OrdinalIgnoreCase);
                    result.Add(new AudioDeviceInfo(id, name, isDefault));
                }
                finally
                {
                    Marshal.ReleaseComObject(device);
                }
            }
        }
        catch (Exception ex)
        {
            _logger.Error("Failed to enumerate Core Audio playback devices.", ex);
        }
        finally
        {
            if (collection is not null)
            {
                Marshal.ReleaseComObject(collection);
            }
            if (enumerator is not null)
            {
                Marshal.ReleaseComObject(enumerator);
            }
        }

        return result
            .OrderByDescending(d => d.IsDefault)
            .ThenBy(d => d.FriendlyName, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    public string? GetDefaultPlaybackDeviceId()
    {
        IMMDeviceEnumerator? enumerator = null;
        IMMDevice? defaultDevice = null;

        try
        {
            enumerator = (IMMDeviceEnumerator)new MMDeviceEnumeratorComObject();
            if (enumerator.GetDefaultAudioEndpoint(EDataFlow.Render, ERole.Console, out defaultDevice) == 0
                && defaultDevice is not null
                && defaultDevice.GetId(out string id) == 0)
            {
                return id;
            }
            return null;
        }
        catch (Exception ex)
        {
            _logger.Error("Failed to get default playback audio device.", ex);
            return null;
        }
        finally
        {
            if (defaultDevice is not null)
            {
                Marshal.ReleaseComObject(defaultDevice);
            }
            if (enumerator is not null)
            {
                Marshal.ReleaseComObject(enumerator);
            }
        }
    }

    public bool TrySetDefaultPlaybackDevice(string deviceId)
    {
        if (string.IsNullOrWhiteSpace(deviceId))
        {
            return false;
        }

        IPolicyConfig? policyConfig = null;
        try
        {
            policyConfig = (IPolicyConfig)new PolicyConfigClientComObject();
            int hr1 = policyConfig.SetDefaultEndpoint(deviceId, ERole.Console);
            int hr2 = policyConfig.SetDefaultEndpoint(deviceId, ERole.Multimedia);
            int hr3 = policyConfig.SetDefaultEndpoint(deviceId, ERole.Communications);

            bool ok = hr1 == 0 && hr2 == 0 && hr3 == 0;
            if (!ok)
            {
                _logger.Warn($"IPolicyConfig.SetDefaultEndpoint returned ({hr1}, {hr2}, {hr3}) for '{deviceId}'.");
            }
            return ok;
        }
        catch (Exception ex)
        {
            _logger.Error($"Failed to set default playback audio device '{deviceId}'.", ex);
            return false;
        }
        finally
        {
            if (policyConfig is not null)
            {
                Marshal.ReleaseComObject(policyConfig);
            }
        }
    }

    private static string? ReadFriendlyName(IMMDevice device)
    {
        IPropertyStore? store = null;
        try
        {
            if (device.OpenPropertyStore(StgmRead, out store) != 0 || store is null)
            {
                return null;
            }

            PropertyKey key = PkeyDeviceFriendlyName;
            if (store.GetValue(ref key, out PropVariant value) != 0)
            {
                return null;
            }

            try
            {
                const ushort vtLpWStr = 31;
                if (value.Vt == vtLpWStr && value.PointerValue != IntPtr.Zero)
                {
                    return Marshal.PtrToStringUni(value.PointerValue);
                }
                return null;
            }
            finally
            {
                _ = PropVariantClear(ref value);
            }
        }
        finally
        {
            if (store is not null)
            {
                Marshal.ReleaseComObject(store);
            }
        }
    }

    [DllImport("ole32.dll")]
    private static extern int PropVariantClear(ref PropVariant pvar);

    private enum EDataFlow
    {
        Render = 0,
        Capture = 1,
        All = 2
    }

    private enum ERole
    {
        Console = 0,
        Multimedia = 1,
        Communications = 2
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct PropertyKey(Guid fmtid, uint pid)
    {
        public Guid Fmtid = fmtid;
        public uint Pid = pid;
    }

    [StructLayout(LayoutKind.Explicit, Size = 24)]
    private struct PropVariant
    {
        [FieldOffset(0)]
        public ushort Vt;

        [FieldOffset(8)]
        public IntPtr PointerValue;
    }

    [ComImport]
    [Guid("BCDE0395-E52F-467C-8E3D-C4579291692E")]
    private class MMDeviceEnumeratorComObject
    {
    }

    [ComImport]
    [Guid("A95664D2-9614-4F35-A746-DE8DB63617E6")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IMMDeviceEnumerator
    {
        [PreserveSig]
        int EnumAudioEndpoints(EDataFlow dataFlow, uint dwStateMask, out IMMDeviceCollection? ppDevices);

        [PreserveSig]
        int GetDefaultAudioEndpoint(EDataFlow dataFlow, ERole role, out IMMDevice? ppEndpoint);
    }

    [ComImport]
    [Guid("0BD7A1BE-7A1A-44DB-8397-CC5392387B5E")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IMMDeviceCollection
    {
        [PreserveSig]
        int GetCount(out uint pcDevices);

        [PreserveSig]
        int Item(uint nDevice, out IMMDevice? ppDevice);
    }

    [ComImport]
    [Guid("D666063F-1587-4E43-81F1-B948E807363F")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IMMDevice
    {
        [PreserveSig]
        int Activate(ref Guid iid, int dwClsCtx, IntPtr pActivationParams, [MarshalAs(UnmanagedType.IUnknown)] out object ppInterface);

        [PreserveSig]
        int OpenPropertyStore(int stgmAccess, out IPropertyStore? ppProperties);

        [PreserveSig]
        int GetId([MarshalAs(UnmanagedType.LPWStr)] out string ppstrId);
    }

    [ComImport]
    [Guid("886d8eeb-8cf2-4446-8d02-cdba1dbdcf99")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IPropertyStore
    {
        [PreserveSig]
        int GetCount(out uint cProps);

        [PreserveSig]
        int GetAt(uint iProp, out PropertyKey pkey);

        [PreserveSig]
        int GetValue(ref PropertyKey key, out PropVariant pv);
    }

    [ComImport]
    [Guid("870af99c-171d-4f9e-af0d-e63df40c2bc9")]
    private class PolicyConfigClientComObject
    {
    }

    [ComImport]
    [Guid("f8679f50-850a-41cf-9c72-430f290290c8")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IPolicyConfig
    {
        [PreserveSig] int GetMixFormat(string pszDeviceName, IntPtr ppFormat);
        [PreserveSig] int GetDeviceFormat(string pszDeviceName, int bDefault, IntPtr ppFormat);
        [PreserveSig] int ResetDeviceFormat(string pszDeviceName);
        [PreserveSig] int SetDeviceFormat(string pszDeviceName, IntPtr pEndpointFormat, IntPtr mixFormat);
        [PreserveSig] int GetProcessingPeriod(string pszDeviceName, int bDefault, IntPtr pmftDefaultPeriod, IntPtr pmftMinimumPeriod);
        [PreserveSig] int SetProcessingPeriod(string pszDeviceName, IntPtr pmftPeriod);
        [PreserveSig] int GetShareMode(string pszDeviceName, IntPtr pMode);
        [PreserveSig] int SetShareMode(string pszDeviceName, IntPtr mode);
        [PreserveSig] int GetPropertyValue(string pszDeviceName, int bFxStore, IntPtr key, IntPtr pv);
        [PreserveSig] int SetPropertyValue(string pszDeviceName, int bFxStore, IntPtr key, IntPtr pv);

        [PreserveSig]
        int SetDefaultEndpoint([MarshalAs(UnmanagedType.LPWStr)] string wszDeviceId, ERole role);
    }
}
