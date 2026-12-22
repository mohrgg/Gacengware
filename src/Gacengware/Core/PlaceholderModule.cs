namespace Gacengware.Core;

/// <summary>
/// Milestone 1 placeholder module that validates lifecycle orchestration and snapshot
/// rollback until real Win32/COM/NVAPI implementations are wired in Milestones 2 and 3.
/// </summary>
public sealed class PlaceholderModule(
    string moduleId,
    string displayName,
    bool requiresAdmin = false) : IOptimizationModule
{
    public string ModuleId { get; } = moduleId;
    public string DisplayName { get; } = displayName;
    public bool RequiresAdmin { get; } = requiresAdmin;
    public bool IsAvailable => true;

    public ModuleResult CaptureBaseline(SessionContext context, SessionSnapshot snapshot) =>
        ModuleResult.Ok($"{DisplayName}: baseline captured (placeholder)");

    public ModuleResult Apply(SessionContext context, EffectiveProfile profile, SessionSnapshot snapshot)
    {
        if (!snapshot.AppliedModules.Contains(ModuleId, StringComparer.OrdinalIgnoreCase))
        {
            snapshot.AppliedModules.Add(ModuleId);
        }
        return ModuleResult.Ok($"{DisplayName}: applied (placeholder)");
    }

    public ModuleResult OnFocusChanged(
        SessionContext context,
        bool isInForeground,
        EffectiveProfile profile,
        SessionSnapshot snapshot) =>
        ModuleResult.Ok($"{DisplayName}: focus={(isInForeground ? "fg" : "bg")} (placeholder)");

    public ModuleResult Restore(SessionSnapshot snapshot) =>
        ModuleResult.Ok($"{DisplayName}: restored (placeholder)");

    public static IReadOnlyList<IOptimizationModule> CreateDefaultSet() =>
    [
        new PlaceholderModule(ModuleIds.Vibrance, "Digital Vibrance"),
        new PlaceholderModule(ModuleIds.EcoQos, "EcoQoS Throttler"),
        new PlaceholderModule(ModuleIds.PowerTimer, "Power & Timer"),
        new PlaceholderModule(ModuleIds.Audio, "Audio Switcher"),
        new PlaceholderModule(ModuleIds.SystemServices, "DND & Services", requiresAdmin: true)
    ];
}
