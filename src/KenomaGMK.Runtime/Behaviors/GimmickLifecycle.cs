using KenomaGMK.Runtime.Definitions;
using KenomaGMK.Runtime.Timeline;

namespace KenomaGMK.Runtime.Behaviors;

/// <summary>根据创建和销毁回调求值原版绘制生命周期。</summary>
public static class GimmickLifecycle
{
    public static bool At(GimmickLifecycleDefinition? definition, IEnumerable<CustomTimeline.Callback> events, double time)
    {
        if (definition == null) return true;
        bool alive = definition.Initial;
        foreach (var e in events)
        {
            if (e.Time > time) break;
            if (definition.Create.Contains(e.Name, StringComparer.Ordinal)) alive = true;
            if (definition.Destroy.Contains(e.Name, StringComparer.Ordinal)) alive = false;
        }
        return alive;
    }
}
