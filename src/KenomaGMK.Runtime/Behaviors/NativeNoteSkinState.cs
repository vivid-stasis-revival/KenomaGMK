using KenomaGMK.Runtime.Definitions;

namespace KenomaGMK.Runtime.Behaviors;

/// <summary>从绝对歌曲时间求取原版 obj_note_rendering Step 选用的皮肤，支持倒拖。</summary>
public static class NativeNoteSkinState
{
    public static GimmickSkinRule? At(GimmickDefinition? definition, double time, Func<string, double> mod) =>
        definition?.SkinRules.FirstOrDefault(rule => (rule.Mod == null || mod(rule.Mod) >= rule.Threshold)
            && (rule.Start == null || time >= rule.Start) && (rule.End == null || time <= rule.End));

    public static string? Name(GimmickDefinition? definition, double time, Func<string, double> mod) =>
        At(definition, time, mod)?.Skin;
}
