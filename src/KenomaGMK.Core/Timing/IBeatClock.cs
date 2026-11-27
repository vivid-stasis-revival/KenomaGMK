namespace KenomaGMK.Core;

/// <summary>在歌曲秒数和拍数之间转换，封装谱面 BPM 分段与起始偏移。</summary>
public interface IBeatClock
{
    /// <summary>读取指定歌曲秒数的拍号。</summary>
    double Beat(double time);
    /// <summary>将拍号换算为歌曲秒数。</summary>
    double Time(double beat);
    /// <summary>读取该拍所在分段的每分钟拍数。</summary>
    double BpmAtBeat(double beat);
}
