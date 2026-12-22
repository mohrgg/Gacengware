using System.Diagnostics;
using Gacengware.Core;
using Gacengware.Interop;

namespace Gacengware.Modules;

public sealed class NvApiVibrance : IOptimizationModule, IDisposable
{
    private readonly INvApiBackend _backend;
    private readonly Logger _logger;
    private readonly Func<IntPtr, string?> _displayDeviceResolver;
    private readonly bool _ownsBackend;

    public string ModuleId => ModuleIds.Vibrance;
    public string DisplayName => "Digital Vibrance";
    public bool RequiresAdmin => false;
    public bool IsAvailable => _backend.IsAvailable;
    public string StatusMessage => _backend.StatusMessage;

    public NvApiVibrance(
        INvApiBackend backend,
        Logger logger,
        Func<IntPtr, string?>? displayDeviceResolver = null,
        bool ownsBackend = false)
    {
        _backend = backend;
        _logger = logger;
        _displayDeviceResolver = displayDeviceResolver ?? Win32Native.TryGetDisplayDeviceForWindow;
        _ownsBackend = ownsBackend;
    }

    public IReadOnlyList<NvDisplayInfo> GetDisplays() => _backend.EnumerateDisplays();

    public ModuleResult CaptureBaseline(SessionContext context, SessionSnapshot snapshot)
    {
        if (!IsAvailable)
        {
            return ModuleResult.Skip("NVAPI unavailable.");
        }

        IReadOnlyList<NvDisplayInfo> displays = _backend.EnumerateDisplays();
        if (displays.Count == 0)
        {
            return ModuleResult.Skip("No NVIDIA displays detected.");
        }

        // Capture baseline for ALL connected NVIDIA displays so crash recovery stays exact
        // even if a window moves across monitors mid-session.
        foreach (NvDisplayInfo display in displays)
        {
            bool exists = snapshot.VibranceBaselines.Any(b =>
                string.Equals(b.DisplayDevice, display.DisplayDevice, StringComparison.OrdinalIgnoreCase));

            if (!exists)
            {
                snapshot.VibranceBaselines.Add(new VibranceBaselineEntry
                {
                    DisplayDevice = display.DisplayDevice,
                    OriginalRawLevel = display.CurrentRawLevel,
                    DefaultRawLevel = display.DefaultRawLevel,
                    MaxRawLevel = display.MaxRawLevel
                });
            }
        }

        return ModuleResult.Ok($"Captured baseline for {snapshot.VibranceBaselines.Count} display(s).");
    }

    public ModuleResult Apply(SessionContext context, EffectiveProfile profile, SessionSnapshot snapshot)
    {
        if (!IsAvailable)
        {
            return ModuleResult.Skip("NVAPI unavailable.");
        }

        if (!profile.Vibrance.Enabled)
        {
            return ModuleResult.Skip("Vibrance disabled in profile.");
        }

        var sw = Stopwatch.StartNew();
        IReadOnlyList<NvDisplayInfo> displays = _backend.EnumerateDisplays();
        string? activeDevice = context.GameWindowHandle != IntPtr.Zero
            ? _displayDeviceResolver(context.GameWindowHandle)
            : null;

        IReadOnlyList<NvDisplayInfo> targets = SelectTargetDisplays(displays, profile.Vibrance, activeDevice);
        if (targets.Count == 0)
        {
            return ModuleResult.Skip("No matching target monitors found.");
        }

        int successCount = 0;
        var appliedNames = new List<string>();
        foreach (NvDisplayInfo target in targets)
        {
            int rawTarget = PercentToRawLevel(profile.Vibrance.Percent, target.DefaultRawLevel, target.MaxRawLevel);
            if (_backend.TrySetDvcLevel(target.Handle, rawTarget))
            {
                successCount++;
                appliedNames.Add($"{target.DisplayDevice}->{rawTarget}");
            }
        }

        sw.Stop();
        if (successCount > 0 && !snapshot.AppliedModules.Contains(ModuleId, StringComparer.OrdinalIgnoreCase))
        {
            snapshot.AppliedModules.Add(ModuleId);
        }

        string summary = $"Set {profile.Vibrance.Percent}% on [{string.Join(", ", appliedNames)}] in {sw.Elapsed.TotalMilliseconds:F1}ms.";
        return successCount > 0 ? ModuleResult.Ok(summary) : ModuleResult.Fail($"Failed to set vibrance. {summary}");
    }

    public ModuleResult OnFocusChanged(
        SessionContext context,
        bool isInForeground,
        EffectiveProfile profile,
        SessionSnapshot snapshot)
    {
        if (!IsAvailable)
        {
            return ModuleResult.Skip("NVAPI unavailable.");
        }

        if (!isInForeground)
        {
            var sw = Stopwatch.StartNew();
            ModuleResult restoreResult = Restore(snapshot);
            sw.Stop();
            _logger.Info($"Vibrance focus->BG restored in {sw.Elapsed.TotalMilliseconds:F1}ms ({restoreResult.Message}).");
            return restoreResult;
        }

        return Apply(context, profile, snapshot);
    }

    public ModuleResult Restore(SessionSnapshot snapshot)
    {
        if (!IsAvailable)
        {
            return snapshot.VibranceBaselines.Count == 0
                ? ModuleResult.Skip("NVAPI unavailable; no vibrance baseline to restore.")
                : ModuleResult.Fail("NVAPI unavailable; cannot restore saved vibrance baseline.");
        }

        if (snapshot.VibranceBaselines.Count == 0)
        {
            return ModuleResult.Skip("No vibrance baseline recorded.");
        }

        IReadOnlyList<NvDisplayInfo> displays = _backend.EnumerateDisplays();
        var failed = new List<string>();
        int restored = 0;

        foreach (VibranceBaselineEntry baseline in snapshot.VibranceBaselines)
        {
            NvDisplayInfo? display = displays.FirstOrDefault(d =>
                string.Equals(d.DisplayDevice, baseline.DisplayDevice, StringComparison.OrdinalIgnoreCase));

            if (display is null)
            {
                // Monitor may have been unplugged; skip cleanly so rollback isn't blocked forever.
                _logger.Warn($"Display '{baseline.DisplayDevice}' no longer connected during vibrance restore; skipping.");
                continue;
            }

            if (_backend.TrySetDvcLevel(display.Handle, baseline.OriginalRawLevel))
            {
                restored++;
            }
            else
            {
                failed.Add(baseline.DisplayDevice);
            }
        }

        if (failed.Count > 0)
        {
            return ModuleResult.Fail($"Failed to restore: {string.Join(", ", failed)}");
        }

        return ModuleResult.Ok($"Restored {restored} display(s) to baseline.");
    }

    public async Task<string> TestVibranceAsync(
        int percent,
        VibranceTargetMode mode,
        IReadOnlyList<string> specificDevices,
        TimeSpan duration,
        IntPtr referenceWindow = default)
    {
        if (!IsAvailable)
        {
            return "NVIDIA NVAPI is not available.";
        }

        IReadOnlyList<NvDisplayInfo> displays = _backend.EnumerateDisplays();
        string? activeDevice = referenceWindow != IntPtr.Zero ? _displayDeviceResolver(referenceWindow) : null;

        var tempSettings = new VibranceSettings
        {
            Enabled = true,
            Percent = Math.Clamp(percent, 50, 100),
            TargetMode = mode,
            TargetDisplayDevices = [.. specificDevices]
        };

        IReadOnlyList<NvDisplayInfo> targets = SelectTargetDisplays(displays, tempSettings, activeDevice);
        if (targets.Count == 0)
        {
            return "No target monitor selected or connected.";
        }

        var originals = targets.Select(t => (t.Handle, t.DisplayDevice, t.CurrentRawLevel)).ToList();
        try
        {
            foreach (NvDisplayInfo target in targets)
            {
                int raw = PercentToRawLevel(tempSettings.Percent, target.DefaultRawLevel, target.MaxRawLevel);
                _backend.TrySetDvcLevel(target.Handle, raw);
            }

            await Task.Delay(duration);
            return $"Tested {tempSettings.Percent}% on {string.Join(", ", targets.Select(t => t.FriendlyName))} and restored.";
        }
        finally
        {
            foreach ((IntPtr handle, string device, int originalRaw) in originals)
            {
                if (!_backend.TrySetDvcLevel(handle, originalRaw))
                {
                    _logger.Error($"TestVibranceAsync failed to restore '{device}' to raw level {originalRaw}.");
                }
            }
        }
    }

    public static int PercentToRawLevel(int percent, int defaultLevel, int maxLevel)
    {
        int clamped = Math.Clamp(percent, 50, 100);
        if (maxLevel <= defaultLevel)
        {
            return defaultLevel;
        }

        double ratio = (clamped - 50) / 50.0;
        return defaultLevel + (int)Math.Round(ratio * (maxLevel - defaultLevel));
    }

    public static int RawLevelToPercent(int rawLevel, int defaultLevel, int maxLevel)
    {
        if (maxLevel <= defaultLevel)
        {
            return 50;
        }

        double ratio = (rawLevel - defaultLevel) / (double)(maxLevel - defaultLevel);
        int pct = 50 + (int)Math.Round(ratio * 50.0);
        return Math.Clamp(pct, 50, 100);
    }

    public static IReadOnlyList<NvDisplayInfo> SelectTargetDisplays(
        IReadOnlyList<NvDisplayInfo> displays,
        VibranceSettings settings,
        string? activeGameDisplayDevice)
    {
        if (displays.Count == 0)
        {
            return [];
        }

        switch (settings.TargetMode)
        {
            case VibranceTargetMode.AllMonitors:
                return displays;

            case VibranceTargetMode.PrimaryMonitor:
                NvDisplayInfo primary = displays.FirstOrDefault(d => d.IsPrimary) ?? displays[0];
                return [primary];

            case VibranceTargetMode.SpecificMonitors:
                if (settings.TargetDisplayDevices.Count == 0)
                {
                    return [];
                }

                var set = new HashSet<string>(settings.TargetDisplayDevices, StringComparer.OrdinalIgnoreCase);
                return displays.Where(d => set.Contains(d.DisplayDevice)).ToList();

            case VibranceTargetMode.ActiveGameMonitor:
            default:
                if (!string.IsNullOrWhiteSpace(activeGameDisplayDevice))
                {
                    NvDisplayInfo? matched = displays.FirstOrDefault(d =>
                        string.Equals(d.DisplayDevice, activeGameDisplayDevice, StringComparison.OrdinalIgnoreCase));
                    if (matched is not null)
                    {
                        return [matched];
                    }
                }

                return [displays.FirstOrDefault(d => d.IsPrimary) ?? displays[0]];
        }
    }

    public void Dispose()
    {
        if (_ownsBackend)
        {
            _backend.Dispose();
        }
    }
}
