using KenomaGMK.Runtime.Sequence;

namespace KenomaGMK.Runtime.Definitions;

/// <summary>按来源索引访问的对话条目。</summary>
public sealed record NativeDialogueLine(string Sender, string Text);

/// <summary>模拟桌面与窗口合成所需的背景、边框及可选滤镜。</summary>
public sealed class NativeDesktopDefinition
{
    public string[] WindowTitles { get; set; } = [];
    public string Desktop { get; set; } = "";
    public string WindowFrame { get; set; } = "";
    public string? Cameo { get; set; }
    public string? Static { get; set; }
    public GimmickShaderMode? WindowShader { get; set; }
}

/// <summary>memory-merge / 控制台演出数据表。</summary>
public sealed class OperationConsoleDefinition
{
    public string[] AreaBackgrounds { get; set; } = [];
    public int[] AreaFrames { get; set; } = [];
    public string[] Commands { get; set; } = [];
    public string[] BarTexts { get; set; } = [];
    public uint[] BarColors { get; set; } = [];
}

/// <summary>将需确认推进的剧情按自动阅读时序重放的插段配置。</summary>
public sealed class NativeInterludeDefinition
{
    public string Trigger { get; set; } = "";
    public double? StartSongTime { get; set; }
    public string? BackgroundSprite { get; set; }
    public double CharactersPerSecond { get; set; } = 24;
    public double MinimumCueSeconds { get; set; } = 2;
    public double PaddingSeconds { get; set; } = 1;
    public List<NativeInterludeStep> Steps { get; set; } = [];
}

/// <summary>插段中的台词、动作及可选持续时间。</summary>
public sealed class NativeInterludeStep
{
    public string Speaker { get; set; } = "";
    public string? Text { get; set; }
    public double? Duration { get; set; }
    public List<NativeInterludeAction> Actions { get; set; } = [];
}

/// <summary>插段或场景序列触发的立绘、背景、音频或控制命令。</summary>
public sealed class NativeInterludeAction : IPortraitAction
{
    public string Kind { get; set; } = "";
    public string? Id { get; set; }
    public string? Sprite { get; set; }
    public string? Path { get; set; }
    public int Frame { get; set; }
    public double? X { get; set; }
    public double? Y { get; set; }
    public double Scale { get; set; } = 1;
    public bool Mirror { get; set; }
    public double? From { get; set; }
    public double To { get; set; } = 1;
    public double Duration { get; set; }
    public uint ColorBgr { get; set; } = 0xffffff;
    public double Gain { get; set; } = 1;
    public bool Loop { get; set; }
    public bool Bounce { get; set; } = true;
}

/// <summary>原生分层演出的资源、剧情、音频、淡入淡出和跳转序列。</summary>
public sealed class NativeSequenceDefinition : IStorySequence
{
    IReadOnlyList<StoryCue> IStorySequence.Story => Story;
    IReadOnlyList<StoryWindow> IStorySequence.StoryWindows => StoryWindows;

    public Dictionary<string, string> Sprites { get; set; } = [];
    public Dictionary<string, string> Mods { get; set; } = [];
    public Dictionary<string, string> BackgroundLayers { get; set; } = [];
    public Dictionary<string, double> AutomaticTriggers { get; set; } = [];
    public GimmickShaderMode? CgEffect { get; set; }
    public bool SlashesBeforeJacket { get; set; }
    public double? JacketEndTime { get; set; }

    public sealed record SceneAction(double Time, string Trigger, NativeInterludeAction Action);
    public List<SceneAction> SceneActions { get; set; } = [];

    public sealed record ModWrite(double Time, string Trigger, string Mod, double Value, string? Condition = null);
    public List<ModWrite> ModWrites { get; set; } = [];

    public sealed record SequenceStoryCue(double Time, string Trigger, string Speaker, string Text, double Speed = 1,
        bool FormatPlayerName = false, bool Clear = false) : StoryCue(Time, Trigger, Speaker, Text, Speed, FormatPlayerName, Clear);
    public List<SequenceStoryCue> Story { get; set; } = [];

    public sealed record AudioCue(string Path, double Time, string Trigger, double Gain = 1);
    public List<AudioCue> AudioCues { get; set; } = [];

    public sealed record MusicFade(double Time, double Duration, double From, double To, string Trigger);
    public List<MusicFade> MusicFades { get; set; } = [];

    public sealed record SongSeek(string Trigger, double Time, double FadeInSeconds = 0);
    public List<SongSeek> SongSeeks { get; set; } = [];

    public sealed record SequenceStoryWindow(string Trigger, double Start, double? Clear = null, double? Destroy = null,
        double ExitFrom = 122, double ExitSeconds = 1) : StoryWindow(Trigger, Start, Clear, Destroy, ExitFrom, ExitSeconds);
    public List<SequenceStoryWindow> StoryWindows { get; set; } = [];

    public double? EndFadeTime { get; set; }
    public double EndFadeDuration { get; set; } = 8;
    public string? EndFadeTrigger { get; set; }

    public string? Mod(string role) => Mods.GetValueOrDefault(role);
}
