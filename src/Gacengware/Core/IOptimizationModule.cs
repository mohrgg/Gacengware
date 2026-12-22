namespace Gacengware.Core;

public interface IOptimizationModule
{
    string ModuleId { get; }
    string DisplayName { get; }
    bool RequiresAdmin { get; }
    bool IsAvailable { get; }

    ModuleResult CaptureBaseline(SessionContext context, SessionSnapshot snapshot);
    ModuleResult Apply(SessionContext context, EffectiveProfile profile, SessionSnapshot snapshot);
    ModuleResult OnFocusChanged(SessionContext context, bool isInForeground, EffectiveProfile profile, SessionSnapshot snapshot);
    ModuleResult Restore(SessionSnapshot snapshot);
}
