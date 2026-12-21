namespace KenomaGMK.Core;

/// <summary>变速段锚点。Time 与调用方采用相同的时间单位，Beat 是拍数，Bpm 是每分钟拍数。</summary>
public interface ITempoSegment
{
    /// <summary>该段起始时刻。</summary>
    double Time { get; }
    /// <summary>该段起始拍。</summary>
    double Beat { get; }
    /// <summary>自该段起生效的 BPM。</summary>
    double Bpm { get; }
}

/// <summary>在调用方持有的变速段上采样，不写入时间轴、不触发回调。首段之前按首段外推。</summary>
public static class SegmentTiming
{
    /// <summary>选择排序段表中最后一个不晚于 time 的分段。要求至少有一个分段。</summary>
    public static T ByTime<T>(IReadOnlyList<T> segments, double time) where T : ITempoSegment =>
        Last(segments, time, static (s, t) => t < s.Time);

    /// <summary>选择排序段表中最后一个不晚于 beat 的分段。要求至少有一个分段。</summary>
    public static T ByBeat<T>(IReadOnlyList<T> segments, double beat) where T : ITempoSegment =>
        Last(segments, beat, static (s, b) => b < s.Beat);

    // 6222 updateMods: compare the actual difference, not (beat + epsilon).
    // At beat 64, (64 + 1e-5) - 64 is just outside the Runner's tolerance.
    static bool FutureModBeat(double anchor, double beat) => anchor - beat > 1e-5;

    internal static T NativeGimmickByBeat<T>(IReadOnlyList<T> segments, double beat) where T : ITempoSegment =>
        Last(segments, beat, static (s, b) => FutureModBeat(s.Beat, b));

    static T Last<T>(IReadOnlyList<T> segments, double value, Func<T, double, bool> future)
    {
        int left = 0, right = segments.Count - 1;
        while (left < right)
        {
            int mid = left + (right - left + 1) / 2;
            if (future(segments[mid], value)) right = mid - 1;
            else left = mid;
        }
        return segments[left];
    }

    /// <summary>在已选分段内将拍换成时刻。每分钟的单位数对秒取 60，对毫秒取 60000；零速段保持 IEEE 除法语义。</summary>
    public static double Time<T>(T segment, double beat, double unitsPerMinute) where T : ITempoSegment =>
        segment.Time + (beat - segment.Beat) * unitsPerMinute / segment.Bpm;

    /// <summary>在已选分段内将时刻换成拍。调用方应先减去时间偏移，零速段的拍数保持不变。</summary>
    public static double Beat<T>(T segment, double time, double unitsPerMinute) where T : ITempoSegment =>
        segment.Beat + (time - segment.Time) * segment.Bpm / unitsPerMinute;

    /// <summary>从源序段表按拍采样毫秒。原版无事件时固定每拍 2000 毫秒且忽略偏移。</summary>
    public static (double Time, double Bpm) SourceTimeMs<T>(IReadOnlyList<T> segments, double beat, double offsetMs)
        where T : ITempoSegment => SourceTimeMs(segments, beat, offsetMs, nativeGimmick: false);

    /// <summary>仅原版演出事件按 Runner 的拍差选择分段；仍按原始拍号计算毫秒。</summary>
    public static (double Time, double Bpm) SourceTimeMs<T>(IReadOnlyList<T> segments, double beat, double offsetMs, bool nativeGimmick)
        where T : ITempoSegment
    {
        if (segments.Count == 0) return (beat * 2000, 30);
        // 已选择首段，即使首拍位于查询之后也继续看到第二段。这保留乱序源数据的处理。
        int index = 0;
        while (index + 1 < segments.Count)
        {
            double anchor = segments[index + 1].Beat;
            if (nativeGimmick ? FutureModBeat(anchor, beat) : anchor > beat) break;
            index++;
        }
        var segment = segments[index];
        return (Time(segment, beat, 60000) + offsetMs, segment.Bpm);
    }

    /// <summary>从源序演出段表按毫秒采样拍数。遇到首个未来段就停止，保留乱序文件的原有选择。</summary>
    public static double SourceBeatMs<T>(IReadOnlyList<T> segments, double ms, double offsetMs) where T : ITempoSegment
    {
        if (segments.Count == 0) return ms / 2000;
        double time = ms - offsetMs;
        int index = 0;
        for (int i = 0; i < segments.Count; i++)
        {
            if (segments[i].Time > time) break;
            index = i;
        }
        return Beat(segments[index], time, 60000);
    }
}
