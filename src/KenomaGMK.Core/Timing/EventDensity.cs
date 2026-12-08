namespace KenomaGMK.Core;

/// <summary>按秒统计谱面演出事件密度并缓存等宽时间桶，供时间轴热力条或总览复用。</summary>
public sealed class EventDensity
{
    readonly double[] times;
    double duration = double.NaN;
    int[] bins = [];
    public int Peak { get; private set; } = 1;

    public EventDensity(Chart chart, IBeatClock map)
    {
        times = new double[chart.Mods.Count];
        for (int i = 0; i < times.Length; i++) times[i] = map.Time(chart.Mods[i].Beat);
        Array.Sort(times);
    }

    public ReadOnlySpan<int> Bins(int count, double length)
    {
        count = Math.Max(1, count);
        if (bins.Length == count && duration == length) return bins;
        bins = new int[count];
        duration = length;
        Peak = 1;
        if (!double.IsFinite(length) || length <= 0) return bins;
        int previous = SortedSearch.LowerBound(times, 0, static t => t);
        for (int i = 0; i < count; i++)
        {
            int next = SortedSearch.LowerBound(times, length * (i + 1) / count, static t => t);
            bins[i] = next - previous;
            previous = next;
            Peak = Math.Max(Peak, bins[i]);
        }
        return bins;
    }
}
