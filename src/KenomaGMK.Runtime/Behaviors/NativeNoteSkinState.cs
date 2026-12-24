using KenomaGMK.Runtime.Definitions;
using KenomaGMK.Runtime.Timeline;

namespace KenomaGMK.Runtime.Behaviors;

/// <summary>从绝对歌曲时间求取原版 obj_note_rendering Step 选用的皮肤，支持倒拖。</summary>
public static class NativeNoteSkinState
{
    // obj_note_rendering.Step_0 owns these swaps. They are not declarations
    // in each object's Create, and must not be written back into the profile.
    private static GimmickSkinRule[] Gameplay(GimmickDefinition definition, string? room)
    {
        if (room == "scene_gameplay_stopmotion" && definition.ExtraMods.Contains("stopmotionnoteskin")
            && !definition.SourceNoOps.ContainsKey("stopmotionnoteskin"))
            return [new() { Skin = "stopmotion", Mod = "stopmotionnoteskin", HideTimingBumpers = true }, new()];
        if (definition.ObjectName is "obj_extendnova_gimmick" or "obj_sekaisen_gimmick")
            return [new() { Skin = "extendnova", Mod = "en_whiteoverlay" }, new()];
        if (definition.ObjectName == "obj_stargazers_gimmick")
            // The original checks >= 76128 ms and resets only at > 96758 ms.
            return [new() { Skin = "stargazers", Start = 76.128, End = 96.758, HideTimingBumpers = false }, new()];
        return [];
    }

    internal static void BindGameplay(GimmickDefinition definition, string? room, bool native = true)
    {
        // A host-provided definition is authoritative, even when its list is empty.
        definition.RuntimeSkinRules = native && definition.SkinRules.Count == 0 ? Gameplay(definition, room) : [];
    }

    internal static IReadOnlyList<GimmickSkinRule> Rules(GimmickDefinition definition)
    {
        if (definition.SkinRules.Count != 0) return definition.SkinRules;
        // Live catalogs can supply a resolved definition directly, without a disk profile.
        return definition.RuntimeSkinRules ??= Gameplay(definition, definition.SourceRoom);
    }

    public static GimmickSkinRule? At(GimmickDefinition? definition, double time, Func<string, double> mod) =>
        Match(definition, time, null, mod);

    /// <summary>直接读取时间轴，避免逐帧捕获委托。</summary>
    public static GimmickSkinRule? At(GimmickDefinition? definition, GimmickTimeline timeline, double time) =>
        Match(definition, time, timeline, null);

    static GimmickSkinRule? Match(GimmickDefinition? definition, double time, GimmickTimeline? timeline, Func<string, double>? mod)
    {
        if (definition == null) return null;
        var rules = Rules(definition);
        for (int i = 0; i < rules.Count; i++)
        {
            var rule = rules[i];
            if ((rule.Mod == null || (timeline != null ? timeline.Get(rule.Mod, time) : mod!(rule.Mod)) >= rule.Threshold)
                && (rule.Start == null || time >= rule.Start) && (rule.End == null || time <= rule.End))
                return rule;
        }
        return null;
    }

    public static string? Name(GimmickDefinition? definition, double time, Func<string, double> mod) =>
        At(definition, time, mod)?.Skin;
}
