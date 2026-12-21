using KenomaGMK.Core;
using KenomaGMK.Runtime.Definitions;

namespace KenomaGMK.Runtime.Profiles;

/// <summary>6222 的选曲与剧情入口。选谱发生在解码前，房间和回调策略在解析对象名后决定。</summary>
public static class NativePlayMode
{
    public const string Rhythm = "rhythm";
    public const string Story = "story";

    public static string Normalize(string mode) => mode.Trim().ToLowerInvariant() switch
    {
        Rhythm => Rhythm,
        Story => Story,
        _ => throw new ArgumentException("PlayMode must be rhythm or story.", nameof(mode))
    };

    public static bool IsStoryChart(string? path) =>
        path?.EndsWith("_STORY.vsb", StringComparison.OrdinalIgnoreCase) == true;

    /// <summary>只在同目录、同难度的原版 VSB 对之间切换。没有对应文件时保留原谱。</summary>
    public static string ResolveChart(string path, string mode) => ResolveChart(path, mode, out _);

    /// <summary>在加载阶段检查另一个版本，避免 UI 每帧枚举曲目目录。</summary>
    public static string ResolveChart(string path, string mode, out bool hasPair)
    {
        hasPair = false;
        bool story = Normalize(mode) == Story;
        if (!path.EndsWith(".vsb", StringComparison.OrdinalIgnoreCase)) return path;
        bool sourceIsStory = IsStoryChart(path);
        string stem = Path.GetFileNameWithoutExtension(path);
        if (sourceIsStory) stem = stem[..^"_STORY".Length];
        if (stem.ToUpperInvariant() is not ("OPENING" or "MIDDLE" or "FINALE" or "ENCORE")) return path;
        string? sibling = SongResources.Existing(Path.GetDirectoryName(Path.GetFullPath(path))!,
            stem + (sourceIsStory ? ".vsb" : "_STORY.vsb"));
        hasPair = sibling != null;
        return sourceIsStory != story && sibling != null ? sibling : path;
    }

    // cc.Create skips loadMods for ASTELLION and SUPERNOVA in free play.
    // Unraveling uses the same chart and room; the two-mode preview selects
    // its loadMods branch directly, without a separate decrypt setting.
    internal static bool StoryOnly(string name) => name is "obj_astellion_gimmick" or "obj_supernova_gimmick"
        or "obj_firstbreath_gimmick" or "obj_libertia_gimmick" or "obj_convergence_gimmick"
        or "obj_unraveling_gimmick";

    // MEMORIES always runs setup_co. o_textbox.Draw_64 switches speaker
    // rendering at story_progress 27, independently of the chart events.
    internal static bool HasSaveDialogue(GimmickDefinition definition) =>
        definition is { ObjectName: "obj_memories_gimmick", Sequence.StoryWindows.Count: > 0 }
        && definition.Sequence.Story.Any(cue => cue.Speaker == "DO_ST");

    /// <summary>同一谱面只在两种入口确实有不同的对象、房间或上下文规则时才需要切换。</summary>
    internal static bool HasObjectVariant(GimmickDefinition definition, NativeSongContext context)
    {
        string name = definition.ObjectName;
        if (StoryOnly(name)) return true;
        var rhythm = Route(context, name, Rhythm);
        var story = Route(context, name, Story);
        if (rhythm.Room != story.Room) return true;
        if (rhythm.ObscureInfo != story.ObscureInfo && !definition.Defaults.ContainsKey("uialpha")) return true;
        return definition.ContextRules.Any(rule => rule.All.Any(condition => condition.Key switch
        {
            "trueEnding" => rhythm.PlauditeTrueEnding != story.PlauditeTrueEnding,
            "disablePause" => rhythm.DisablePause != story.DisablePause,
            "inBetweenspace" => rhythm.InBetweenspace != story.InBetweenspace,
            "obscureInfo" => rhythm.ObscureInfo != story.ObscureInfo,
            _ => false
        }));
    }

    internal static NativeSongContext Route(NativeSongContext context, string name, string mode)
    {
        bool story = mode == Story;
        string? storyRoom = name switch
        {
            "obj_self_gimmick" => "scene_gameplay_self",
            "obj_stopmotion_gimmick" => "scene_gameplay_stopmotion",
            "obj_astellion_gimmick" => "scene_gameplay_fl_astellion",
            "obj_supernova_gimmick" => "scene_gameplay_supernova",
            "obj_convergence_gimmick" => "scene_gameplay_convergence",
            "obj_libertia_gimmick" => "scene_gameplay_libertia",
            "obj_firstbreath_gimmick" => "scene_gameplay_firstbreath",
            _ => null
        };
        if (storyRoom != null) return context with { Room = story ? storyRoom : "scene_gameplay" };
        // start_song also selects special rooms during ordinary play. Do not override
        // those rooms or turn off all effects when selecting rhythm.
        return name switch
        {
            "obj_plaudite_gimmick" => context with { PlauditeTrueEnding = story, KnownPlauditeTrueEnding = story },
            "obj_angelstar_gimmick" or "obj_scarletdeath_gimmick" =>
                context with { DisablePause = story, KnownDisablePause = story },
            "obj_stargazers_gimmick" => context with { InBetweenspace = story, KnownInBetweenspace = story },
            // o_transition_diamond and ss_postsekaisen enter the same rooms as
            // regular selection, but start with song information hidden.
            "obj_distortedfate_gimmick" when context.SongId == 192 ||
                context is { SongId: null, SongName: "Renatus" } =>
                context with { ObscureInfo = story, KnownObscureInfo = story },
            "obj_sekaisen_gimmick" => context with { ObscureInfo = story, KnownObscureInfo = story },
            "obj_extendnova_gimmick" => context with
            {
                ObscureInfo = story, KnownObscureInfo = story,
                DisablePause = story, KnownDisablePause = story
            },
            _ => context
        };
    }
}
