namespace KenomaGMK.Runtime.Sequence;

/// <summary>已解析的剧情提示，Time 为歌曲秒数。</summary>
public record StoryCue(double Time, string Trigger, string Speaker, string Text, double Speed = 1,
    bool FormatPlayerName = false, bool Clear = false);

/// <summary>由触发键控制的剧情窗口，所有时刻与持续时间均为秒。</summary>
public record StoryWindow(string Trigger, double Start, double? Clear = null, double? Destroy = null,
    double ExitFrom = 122, double ExitSeconds = 1);

/// <summary>剧情文本显示所需的只读宿主上下文。</summary>
public record NativeStoryContext(string PlayerName, int StoryProgress = 0, string SelectedTitle = "");

/// <summary>借用已有声明列表，采样期间不得修改。</summary>
public interface IStorySequence
{
    /// <summary>文本提示的声明顺序。</summary>
    IReadOnlyList<StoryCue> Story { get; }
    /// <summary>窗口的声明顺序，重叠时取最后一个匹配项。</summary>
    IReadOnlyList<StoryWindow> StoryWindows { get; }
}
