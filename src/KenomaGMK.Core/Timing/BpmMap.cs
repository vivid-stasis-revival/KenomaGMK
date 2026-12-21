// 从谱面或对象配置构建速度分段，统一拍数、秒数与工程偏移的换算。

namespace KenomaGMK.Core;

/// <summary>
/// 拍数与秒之间的分段线性映射。OffsetMs 只在时间域应用一次；FixedBpm 显式忽略谱内变速，否则保留原始变速点。
/// </summary>
public sealed class BpmMap : IBeatClock
{
    /// <summary>分段起点：Time 秒、Beat 拍、Bpm 为该段之后生效的速度；构建时按 Time 与 Beat 同时升序。</summary>
    /// <param name="Time">分段起始秒数。</param>
    /// <param name="Beat">对应的起始拍。</param>
    /// <param name="Bpm">本段每分钟拍数。</param>
    public record Segment(double Time, double Beat, double Bpm) : ITempoSegment;
    /// <summary>按时间和拍数排列的变速锚点。</summary>
    public List<Segment> Segments { get; } = [];
    readonly double offset;
    /// <summary>是否指定固定 BPM 并忽略谱面内的变速事件。</summary>
    public bool IsFixed { get; }
    // 原生包读取器已校验结构并移交段表所有权；查询仍使用同一个托管实现。
    internal BpmMap(List<Segment> segments, double offsetMs, bool isFixed)
    {
        Segments = segments;
        offset = offsetMs / 1000;
        IsFixed = isFixed;
    }

    /// <summary>原生加速库注册的变速表快速构造器；仅在未使用对象级 nativePoints 时调用。</summary>
    public static Func<Chart, double, double, double?, List<Segment>?>? NativeSegmentBuilder { get; set; }

    /// <summary>依据固定速度、对象覆盖或谱内变速构建拍秒映射。</summary>
    /// <param name="chart">提供音符、演出事件及诊断的谱面。</param>
    /// <param name="bpm">初始每分钟拍数。</param>
    /// <param name="offsetMs">工程偏移，单位为毫秒。</param>
    /// <param name="fixedBpm">可选的固定 BPM。</param>
    /// <param name="nativePoints">可选的原版变速点列表。</param>
    /// <exception cref="InvalidDataException">BPM 或偏移量超限，或变速点的顺序、起点或数值无效。</exception>
    public BpmMap(Chart chart, double bpm, double offsetMs, double? fixedBpm = null,
        IReadOnlyList<GimmickBpmPoint>? nativePoints = null)
    {
        ValidateArguments(bpm, offsetMs, fixedBpm);
        IsFixed = fixedBpm.HasValue;
        offset = offsetMs / 1000;
        if ((IsFixed || nativePoints is not { Count: > 0 })
            && NativeSegmentBuilder?.Invoke(chart, bpm, offsetMs, fixedBpm) is { } native)
        {
            Segments.AddRange(native);
            return;
        }
        BuildManaged(Changes(chart), bpm, fixedBpm, nativePoints);
    }

    static IEnumerable<(double Time, object Value)> Changes(Chart chart)
    {
        foreach (var note in chart.Notes)
            if (note.Type == 3 && note.Extra.TryGetValue(1, out var value))
                yield return (note.Time, value);
    }

    /// <summary>以宿主提供的变速记录构建拍秒映射。Time 为秒，Value 为 extra 槽位中的 BPM 原值。</summary>
    public static BpmMap FromChanges(IEnumerable<(double Time, object Value)> changes, double bpm, double offsetMs,
        double? fixedBpm = null, IReadOnlyList<GimmickBpmPoint>? nativePoints = null) =>
        new(changes, bpm, offsetMs, fixedBpm, nativePoints);

    private BpmMap(IEnumerable<(double Time, object Value)> changes, double bpm, double offsetMs,
        double? fixedBpm, IReadOnlyList<GimmickBpmPoint>? nativePoints)
    {
        ValidateArguments(bpm, offsetMs, fixedBpm);
        IsFixed = fixedBpm.HasValue;
        // offset 只在这里从毫秒转成秒并保存一次，Time/Beat 各自加减一次，别处不得重复应用。
        offset = offsetMs / 1000;
        BuildManaged(changes, bpm, fixedBpm, nativePoints);
    }

    void BuildManaged(IEnumerable<(double Time, object Value)> changes, double bpm, double? fixedBpm,
        IReadOnlyList<GimmickBpmPoint>? nativePoints)
    {
        // 2. 未锁定 BPM 时优先展开来源对象的变速表。
        if (!fixedBpm.HasValue && nativePoints is { Count: > 0 })
        {
            double previousBeat = 0, previousBpm = 60, time = 0;
            foreach (var point in nativePoints)
            {
                if (point == null || !double.IsFinite(point.Beat) || point.Beat < previousBeat
                    || !double.IsFinite(point.Bpm) || point.Bpm <= 0 || point.Bpm > 10000)
                    throw new InvalidDataException("Invalid native BPM override.");
                time += (point.Beat - previousBeat) * 60 / previousBpm;
                if (Segments.Count > 0 && point.Beat == Segments[^1].Beat)
                    Segments[^1] = new(time, point.Beat, point.Bpm);
                else Segments.Add(new(time, point.Beat, point.Bpm));
                previousBeat = point.Beat;
                previousBpm = point.Bpm;
            }
            if (nativePoints[0].Beat != 0) throw new InvalidDataException("Native BPM override must start at beat zero.");
            return;
        }
        Segments.Add(new(0, 0, fixedBpm ?? bpm));
        if (IsFixed)
        {
            return;
        }
        // 只有非固定速度到达此处：按时间合并谱内变速点。
        foreach (var n in changes.OrderBy(n => n.Time))
        {
            double next = Convert.ToDouble(n.Value);
            if (!double.IsFinite(next) || next <= 0 || next > 10000)
            {
                throw new InvalidDataException("Invalid BPM change.");
            }
            var previous = Segments[^1];
            // 负时间的变速点改写第 0 段而不新增分段：它描述的是曲子开始前就已生效的速度。
            if (n.Time < 0)
            {
                Segments[0] = new(0, 0, next);
                continue;
            }
            // 用上一段的速度把时间差折算成拍：60 秒 = BPM 拍。同一时刻的后一条覆盖前一条，不产生零长度分段。
            double beat = previous.Beat + (n.Time - previous.Time) * previous.Bpm / 60;
            if (n.Time == previous.Time)
            {
                Segments[^1] = new(n.Time, beat, next);
            }
            else
            {
                Segments.Add(new(n.Time, beat, next));
            }
        }
    }

    /// <summary>在选择托管或原生构建器之前校验固定速度、初速和工程偏移（毫秒）。</summary>
    public static void ValidateArguments(double bpm, double offsetMs, double? fixedBpm)
    {
        if (!double.IsFinite(bpm) || bpm <= 0 || bpm > 10000)
        {
            throw new InvalidDataException("BPM must be between 0 and 10000.");
        }
        if (!double.IsFinite(offsetMs) || Math.Abs(offsetMs) > 3_600_000)
        {
            throw new InvalidDataException("Offset is out of range.");
        }
        if (fixedBpm is { } fixedValue && (!double.IsFinite(fixedValue) || fixedValue <= 0 || fixedValue > 10000))
        {
            throw new InvalidDataException("Invalid fixed BPM.");
        }
    }

    /// <summary>拍 → 秒（含 offset）。二分查询最后一个起点不晚于 beat 的分段。</summary>
    /// <param name="beat">谱面位置，单位为拍。</param>
    /// <returns>应用工程偏移后的歌曲秒数。</returns>
    public double Time(double beat)
    {
        var s = SegmentTiming.ByBeat(Segments, beat);
        return SegmentTiming.Time(s, beat, 60) + offset;
    }

    /// <summary>原版演出事件的起点（秒）和持续拍速率共用一个分段，不改变通用拍秒换算。</summary>
    public (double Time, double Bpm) NativeGimmickAtBeat(double beat)
    {
        var s = SegmentTiming.NativeGimmickByBeat(Segments, beat);
        return (SegmentTiming.Time(s, beat, 60) + offset, s.Bpm);
    }

    /// <summary>秒 → 拍，是 Time 的逆运算：先减掉 offset 再折算，两边必须成对，否则 offset 会被算两次。</summary>
    /// <param name="time">歌曲时刻，单位为秒。</param>
    /// <returns>该时刻的谱面拍数。</returns>
    public double Beat(double time)
    {
        time -= offset;
        var s = SegmentTiming.ByTime(Segments, time);
        return SegmentTiming.Beat(s, time, 60);
    }

    /// <summary>该拍所在分段的 BPM。按拍查询不涉及 offset，因此这里不做 offset 修正。</summary>
    /// <param name="beat">谱面位置，单位为拍。</param>
    /// <returns>该拍对应的每分钟拍数。</returns>
    public double BpmAtBeat(double beat)
    {
        if (double.IsNaN(beat)) return Segments[^1].Bpm;
        var s = SegmentTiming.ByBeat(Segments, beat);
        return s.Bpm;
    }
}

