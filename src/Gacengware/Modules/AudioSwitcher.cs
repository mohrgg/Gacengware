using Gacengware.Core;
using Gacengware.Interop;

namespace Gacengware.Modules;

public sealed class AudioSwitcher : IOptimizationModule
{
    private readonly IAudioBackend _backend;
    private readonly Logger _logger;

    public string ModuleId => ModuleIds.Audio;
    public string DisplayName => "Audio Switcher";
    public bool RequiresAdmin => false;
    public bool IsAvailable => _backend.IsAvailable;

    public AudioSwitcher(IAudioBackend backend, Logger logger)
    {
        _backend = backend;
        _logger = logger;
    }

    public IReadOnlyList<AudioDeviceInfo> GetPlaybackDevices() => _backend.EnumeratePlaybackDevices();

    public ModuleResult CaptureBaseline(SessionContext context, SessionSnapshot snapshot)
    {
        if (!IsAvailable)
        {
            return ModuleResult.Skip("Core Audio unavailable.");
        }

        string? defaultId = _backend.GetDefaultPlaybackDeviceId();
        if (!string.IsNullOrWhiteSpace(defaultId))
        {
            snapshot.OriginalAudioDeviceId = defaultId;
            return ModuleResult.Ok($"Captured default audio device.");
        }

        return ModuleResult.Skip("No default playback device found.");
    }

    public ModuleResult Apply(SessionContext context, EffectiveProfile profile, SessionSnapshot snapshot)
    {
        if (!IsAvailable)
        {
            return ModuleResult.Skip("Core Audio unavailable.");
        }

        if (!profile.Audio.Enabled || string.IsNullOrWhiteSpace(profile.Audio.TargetDeviceId))
        {
            return ModuleResult.Skip("Audio target device not configured.");
        }

        IReadOnlyList<AudioDeviceInfo> devices = _backend.EnumeratePlaybackDevices();
        AudioDeviceInfo? target = devices.FirstOrDefault(d =>
            string.Equals(d.Id, profile.Audio.TargetDeviceId, StringComparison.OrdinalIgnoreCase));

        if (target is null)
        {
            _logger.Warn($"Target audio device '{profile.Audio.TargetDeviceName ?? profile.Audio.TargetDeviceId}' not connected; skipping.");
            return ModuleResult.Skip("Target audio device disconnected.");
        }

        if (_backend.TrySetDefaultPlaybackDevice(target.Id))
        {
            if (!snapshot.AppliedModules.Contains(ModuleId, StringComparer.OrdinalIgnoreCase))
            {
                snapshot.AppliedModules.Add(ModuleId);
            }
            return ModuleResult.Ok($"Switched audio to '{target.FriendlyName}'.");
        }

        return ModuleResult.Fail($"Failed to switch audio to '{target.FriendlyName}'.");
    }

    public ModuleResult OnFocusChanged(
        SessionContext context,
        bool isInForeground,
        EffectiveProfile profile,
        SessionSnapshot snapshot) =>
        ModuleResult.Skip("Audio endpoint persists across Alt+Tab.");

    public ModuleResult Restore(SessionSnapshot snapshot)
    {
        if (!IsAvailable)
        {
            return ModuleResult.Skip("Core Audio unavailable.");
        }

        if (string.IsNullOrWhiteSpace(snapshot.OriginalAudioDeviceId))
        {
            return ModuleResult.Skip("No audio baseline recorded.");
        }

        IReadOnlyList<AudioDeviceInfo> devices = _backend.EnumeratePlaybackDevices();
        AudioDeviceInfo? original = devices.FirstOrDefault(d =>
            string.Equals(d.Id, snapshot.OriginalAudioDeviceId, StringComparison.OrdinalIgnoreCase));

        if (original is null)
        {
            _logger.Warn("Original audio device is no longer connected during restore; skipping.");
            return ModuleResult.Skip("Original audio device disconnected.");
        }

        if (_backend.TrySetDefaultPlaybackDevice(original.Id))
        {
            return ModuleResult.Ok($"Restored audio to '{original.FriendlyName}'.");
        }

        return ModuleResult.Fail($"Failed to restore audio to '{original.FriendlyName}'.");
    }
}
