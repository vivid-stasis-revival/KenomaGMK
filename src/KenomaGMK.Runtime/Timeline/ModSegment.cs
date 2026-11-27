using KenomaGMK.Core;

namespace KenomaGMK.Runtime.Timeline;

/// <summary>已换算到歌曲秒数、解析完哨兵端点的一段轨道。区间前后按缓动端点夹取。</summary>
public readonly record struct ModSegment(double Time, double Duration, double From, double To, string Ease)
{
    /// <summary>原版文本轨道用 573613 表示继承当前值。激活标志和皮肤选择在起点立即写入终值。</summary>
    public static ModSegment Resolve(string name, double time, double duration, double from, double to, string ease, double current)
    {
        double start = from == 573613 ? current : from;
        double end = to == 573613 ? current : to;
        bool instant = name is "active_startrans" or "active_starchgcol" or "changeskin";
        return new(time, instant ? 0 : duration, instant ? end : start, end, Easings.Normalize(ease));
    }

    /// <summary>在歌曲秒数处读取片段值，持续时间非正时返回 To。</summary>
    public double At(double seconds) => Duration <= 0 ? To : From + (To - From) * Easings.Eval(Ease, (seconds - Time) / Duration);

    /// <summary>从按开始秒数、声明顺序排列的轨道读取值。不持有输入，不分配新片段列表。</summary>
    public static double Sample<T>(IReadOnlyList<T> track, double time, double initial, Func<T, double> start, Func<T, ModSegment> segment)
    {
        int i = SortedSearch.UpperBound(track, time, start) - 1;
        return i < 0 ? initial : segment(track[i]).At(time);
    }

    /// <summary>二进制实时调度器已在首次激活时捕获 From，此处只按原始 easing ID 和经过时间求值。
    /// 调用者负责提供同单位的三个时间量，已到终点直接取 To。</summary>
    public static double SampleBinary(double time, double start, double duration, double from, double to, int ease) =>
        time >= start + duration ? to : from + (to - from) * Easings.EvalBinary(ease, (time - start) / duration);

    /// <summary>原版 freeze 始终锁存事件起始的歌曲毫秒，两个端点的数值只决定是否清除。</summary>
    public static double FreezeValue(double startMs, double endpoint) => endpoint == 0 ? 0 : startMs;
}
