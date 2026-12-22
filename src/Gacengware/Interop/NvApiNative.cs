using System.Runtime.InteropServices;
using System.Text;
using Gacengware.Core;
using WinForms = System.Windows.Forms;

namespace Gacengware.Interop;

public interface INvApiBackend : IDisposable
{
    bool IsAvailable { get; }
    string StatusMessage { get; }
    IReadOnlyList<NvDisplayInfo> EnumerateDisplays();
    bool TryGetDvcInfo(IntPtr displayHandle, out NvDvcInfo info);
    bool TrySetDvcLevel(IntPtr displayHandle, int rawLevel);
}

[StructLayout(LayoutKind.Sequential)]
internal struct NvDisplayDvcInfo
{
    public uint Version;
    public int CurrentLevel;
    public int MinLevel;
    public int MaxLevel;

    public static NvDisplayDvcInfo Create() =>
        new() { Version = (uint)Marshal.SizeOf<NvDisplayDvcInfo>() | (1u << 16) };
}

[StructLayout(LayoutKind.Sequential)]
internal struct NvDisplayDvcInfoEx
{
    public uint Version;
    public int CurrentLevel;
    public int MinLevel;
    public int MaxLevel;
    public int DefaultLevel;

    public static NvDisplayDvcInfoEx Create() =>
        new() { Version = (uint)Marshal.SizeOf<NvDisplayDvcInfoEx>() | (1u << 16) };
}

public sealed unsafe class LiveNvApiBackend : INvApiBackend
{
    private const uint IdInitialize = 0x0150E828;
    private const uint IdUnload = 0xD22BDD7E;
    private const uint IdEnumNvidiaDisplayHandle = 0x9ABDD40D;
    private const uint IdGetAssociatedNvidiaDisplayName = 0x22A78B05;
    private const uint IdGetDvcInfo = 0x4085DE45;
    private const uint IdSetDvcLevel = 0x172409B4;
    private const uint IdGetDvcInfoEx = 0x0E45002D;
    private const uint IdSetDvcLevelEx = 0x4A82C2B1;

    private const int NvApiOk = 0;
    private const int NvApiEndEnumeration = -7;

    private readonly Logger _logger;
    private IntPtr _libraryHandle;
    private bool _initialized;
    private bool _useExApi;
    private bool _disposed;

    private delegate* unmanaged[Cdecl]<int> _nvInitialize;
    private delegate* unmanaged[Cdecl]<int> _nvUnload;
    private delegate* unmanaged[Cdecl]<int, IntPtr*, int> _nvEnumNvidiaDisplayHandle;
    private delegate* unmanaged[Cdecl]<IntPtr, byte*, int> _nvGetAssociatedDisplayName;
    private delegate* unmanaged[Cdecl]<IntPtr, uint, NvDisplayDvcInfo*, int> _nvGetDvcInfo;
    private delegate* unmanaged[Cdecl]<IntPtr, uint, int, int> _nvSetDvcLevel;
    private delegate* unmanaged[Cdecl]<IntPtr, uint, NvDisplayDvcInfoEx*, int> _nvGetDvcInfoEx;
    private delegate* unmanaged[Cdecl]<IntPtr, uint, NvDisplayDvcInfoEx*, int> _nvSetDvcLevelEx;

    public bool IsAvailable => _initialized;
    public string StatusMessage { get; private set; } = "NVAPI not initialized.";

    public LiveNvApiBackend(Logger logger)
    {
        _logger = logger;
        Initialize();
    }

    private void Initialize()
    {
        try
        {
            if (!NativeLibrary.TryLoad("nvapi64.dll", out _libraryHandle))
            {
                StatusMessage = "nvapi64.dll not found (non-NVIDIA GPU or driver missing).";
                _logger.Warn(StatusMessage);
                return;
            }

            if (!NativeLibrary.TryGetExport(_libraryHandle, "nvapi_QueryInterface", out IntPtr queryPtr))
            {
                StatusMessage = "nvapi_QueryInterface export missing in nvapi64.dll.";
                _logger.Warn(StatusMessage);
                CleanupLibrary();
                return;
            }

            var queryInterface = (delegate* unmanaged[Cdecl]<uint, IntPtr>)queryPtr;

            _nvInitialize = (delegate* unmanaged[Cdecl]<int>)queryInterface(IdInitialize);
            _nvUnload = (delegate* unmanaged[Cdecl]<int>)queryInterface(IdUnload);
            _nvEnumNvidiaDisplayHandle = (delegate* unmanaged[Cdecl]<int, IntPtr*, int>)queryInterface(IdEnumNvidiaDisplayHandle);
            _nvGetAssociatedDisplayName = (delegate* unmanaged[Cdecl]<IntPtr, byte*, int>)queryInterface(IdGetAssociatedNvidiaDisplayName);
            _nvGetDvcInfo = (delegate* unmanaged[Cdecl]<IntPtr, uint, NvDisplayDvcInfo*, int>)queryInterface(IdGetDvcInfo);
            _nvSetDvcLevel = (delegate* unmanaged[Cdecl]<IntPtr, uint, int, int>)queryInterface(IdSetDvcLevel);
            _nvGetDvcInfoEx = (delegate* unmanaged[Cdecl]<IntPtr, uint, NvDisplayDvcInfoEx*, int>)queryInterface(IdGetDvcInfoEx);
            _nvSetDvcLevelEx = (delegate* unmanaged[Cdecl]<IntPtr, uint, NvDisplayDvcInfoEx*, int>)queryInterface(IdSetDvcLevelEx);

            bool hasExPair = _nvGetDvcInfoEx is not null && _nvSetDvcLevelEx is not null;
            bool hasLegacyPair = _nvGetDvcInfo is not null && _nvSetDvcLevel is not null;

            if (_nvInitialize is null ||
                _nvEnumNvidiaDisplayHandle is null ||
                _nvGetAssociatedDisplayName is null ||
                (!hasExPair && !hasLegacyPair))
            {
                StatusMessage = "One or more required NVAPI functions could not be resolved.";
                _logger.Warn(StatusMessage);
                CleanupLibrary();
                return;
            }

            _useExApi = hasExPair;

            int initStatus = _nvInitialize();
            if (initStatus != NvApiOk)
            {
                StatusMessage = $"NvAPI_Initialize failed with status {initStatus}.";
                _logger.Warn(StatusMessage);
                CleanupLibrary();
                return;
            }

            _initialized = true;
            IReadOnlyList<NvDisplayInfo> displays = EnumerateDisplays();
            string apiMode = _useExApi ? "DVCEx (0-100)" : "DVCLegacy (0-63)";
            StatusMessage = $"NVIDIA NVAPI ready ({displays.Count} display{(displays.Count == 1 ? "" : "s")} detected).";
            _logger.Info($"{StatusMessage} Mode={apiMode}");
            foreach (NvDisplayInfo d in displays)
            {
                _logger.Info(
                    $"NVAPI Display: {d.FriendlyName} ({d.DisplayDevice}) {d.Width}x{d.Height} " +
                    $"Primary={d.IsPrimary} DVC={d.CurrentRawLevel} (min={d.MinRawLevel}, def={d.DefaultRawLevel}, max={d.MaxRawLevel})");
            }
        }
        catch (Exception ex)
        {
            StatusMessage = $"NVAPI init exception: {ex.Message}";
            _logger.Error("LiveNvApiBackend initialization failed.", ex);
            CleanupLibrary();
        }
    }

    public IReadOnlyList<NvDisplayInfo> EnumerateDisplays()
    {
        if (!_initialized)
        {
            return [];
        }

        WinForms.Screen[] screens = WinForms.Screen.AllScreens;
        var rawList = new List<(IntPtr Handle, string Device, int Width, int Height, bool IsPrimary, NvDvcInfo Dvc)>();
        byte* nameBuf = stackalloc byte[64];

        for (int index = 0; index < 16; index++)
        {
            IntPtr displayHandle = IntPtr.Zero;
            int status = _nvEnumNvidiaDisplayHandle(index, &displayHandle);
            if (status == NvApiEndEnumeration)
            {
                break;
            }

            if (status != NvApiOk || displayHandle == IntPtr.Zero)
            {
                _logger.Warn($"NvAPI_EnumNvidiaDisplayHandle({index}) returned status {status}.");
                break;
            }

            int nameStatus = _nvGetAssociatedDisplayName(displayHandle, nameBuf);
            string deviceName = nameStatus == NvApiOk
                ? ReadAnsiShortString(nameBuf, 64)
                : $"NVAPI_{index}";

            if (!TryGetDvcInfo(displayHandle, out NvDvcInfo dvcInfo))
            {
                _logger.Warn($"Skipping NVAPI display '{deviceName}' because DVC info could not be read.");
                continue;
            }

            WinForms.Screen? matched = screens.FirstOrDefault(s =>
                string.Equals(s.DeviceName, deviceName, StringComparison.OrdinalIgnoreCase));

            int width = matched?.Bounds.Width ?? 0;
            int height = matched?.Bounds.Height ?? 0;
            bool isPrimary = matched?.Primary ?? false;

            rawList.Add((displayHandle, deviceName, width, height, isPrimary, dvcInfo));
        }

        return rawList
            .OrderByDescending(x => x.IsPrimary)
            .ThenBy(x => x.Device, StringComparer.OrdinalIgnoreCase)
            .Select((item, idx) => new NvDisplayInfo(
                item.Handle,
                item.Device,
                $"Monitor {idx + 1}",
                item.Width,
                item.Height,
                item.IsPrimary,
                item.Dvc.CurrentLevel,
                item.Dvc.MinLevel,
                item.Dvc.MaxLevel,
                item.Dvc.DefaultLevel))
            .ToList();
    }

    public bool TryGetDvcInfo(IntPtr displayHandle, out NvDvcInfo info)
    {
        info = _useExApi ? new NvDvcInfo(50, 0, 100, 50) : new NvDvcInfo(0, 0, 63, 0);
        if (!_initialized || displayHandle == IntPtr.Zero)
        {
            return false;
        }

        if (_useExApi)
        {
            NvDisplayDvcInfoEx nativeEx = NvDisplayDvcInfoEx.Create();
            int statusEx = _nvGetDvcInfoEx(displayHandle, 0, &nativeEx);
            if (statusEx != NvApiOk)
            {
                _logger.Warn($"NvAPI_GetDVCInfoEx failed with status {statusEx}.");
                return false;
            }

            info = new NvDvcInfo(nativeEx.CurrentLevel, nativeEx.MinLevel, nativeEx.MaxLevel, nativeEx.DefaultLevel);
            return true;
        }

        NvDisplayDvcInfo native = NvDisplayDvcInfo.Create();
        int status = _nvGetDvcInfo(displayHandle, 0, &native);
        if (status != NvApiOk)
        {
            _logger.Warn($"NvAPI_GetDVCInfo failed with status {status}.");
            return false;
        }

        info = new NvDvcInfo(native.CurrentLevel, native.MinLevel, native.MaxLevel, native.MinLevel);
        return true;
    }

    public bool TrySetDvcLevel(IntPtr displayHandle, int rawLevel)
    {
        if (!_initialized || displayHandle == IntPtr.Zero)
        {
            return false;
        }

        if (_useExApi)
        {
            NvDisplayDvcInfoEx nativeEx = NvDisplayDvcInfoEx.Create();
            int readStatus = _nvGetDvcInfoEx(displayHandle, 0, &nativeEx);
            if (readStatus != NvApiOk)
            {
                nativeEx = NvDisplayDvcInfoEx.Create();
                nativeEx.MinLevel = 0;
                nativeEx.MaxLevel = 100;
                nativeEx.DefaultLevel = 50;
            }

            nativeEx.CurrentLevel = Math.Clamp(rawLevel, nativeEx.MinLevel, nativeEx.MaxLevel);
            int statusEx = _nvSetDvcLevelEx(displayHandle, 0, &nativeEx);
            if (statusEx != NvApiOk)
            {
                _logger.Warn($"NvAPI_SetDVCLevelEx({nativeEx.CurrentLevel}) failed with status {statusEx}.");
                return false;
            }

            return true;
        }

        int min = 0;
        int max = 63;
        if (TryGetDvcInfo(displayHandle, out NvDvcInfo legacyInfo))
        {
            min = legacyInfo.MinLevel;
            max = legacyInfo.MaxLevel;
        }

        int clamped = Math.Clamp(rawLevel, min, max);
        int status = _nvSetDvcLevel(displayHandle, 0, clamped);
        if (status != NvApiOk)
        {
            _logger.Warn($"NvAPI_SetDVCLevel({clamped}) failed with status {status}.");
            return false;
        }

        return true;
    }

    private static string ReadAnsiShortString(byte* buffer, int maxLen)
    {
        int len = 0;
        while (len < maxLen && buffer[len] != 0)
        {
            len++;
        }

        return Encoding.ASCII.GetString(buffer, len).Trim();
    }

    private void CleanupLibrary()
    {
        if (_libraryHandle != IntPtr.Zero)
        {
            NativeLibrary.Free(_libraryHandle);
            _libraryHandle = IntPtr.Zero;
        }
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        if (_initialized && _nvUnload is not null)
        {
            try
            {
                _ = _nvUnload();
            }
            catch
            {
                // Ignore unload exceptions during shutdown.
            }
        }

        _initialized = false;
        CleanupLibrary();
    }
}
