// 将谱面音符转换为可见性区间索引及供批处理使用的连续数据。

using System.Collections;
using System.Runtime.InteropServices;

namespace KenomaGMK.Core;

/// <summary>用于原生音符计算的顺序布局记录，保存秒数、轨道和保留位。</summary>
[StructLayout(LayoutKind.Sequential)]
public readonly struct NoteRuntimeData(double time, double end, uint lane)
{
    public readonly double Time = time, End = end;
    public readonly uint Lane = lane, Reserved = 0;
}

/// <summary>会话级音符快照，在构建时一次完成拍数换算及原生数据准备。</summary>
public sealed class NoteIndex
{
    /// <summary>为可见性查询缓存拍数的音符。</summary>
    public readonly record struct Item(Note Note, double Beat, double EndBeat);

    readonly IntervalIndex<Item> index;
    readonly IntervalIndex<Item>? previewIndex;
    readonly ushort[]? previewOrdinals;
    readonly double maxReversedLead;

    public NoteRuntimeData[] Runtime { get; }
    public NoteRuntimeData[]? PreviewRuntime { get; }
    /// <summary>已为重复层建立独立的预览索引。</summary>
    public bool HasDensePreview => previewIndex != null;
    /// <summary>已纳入索引的可绘制音符数，不含类型 3、4、5。</summary>
    public int Count => index.Entries.Count;

    /// <summary>构建区间查询和原生绘制数据，并按需要建立精简预览。</summary>
    public NoteIndex(IReadOnlyList<Note> source, IBeatClock? map = null)
    {
        int count = 0;
        for (int i = 0; i < source.Count; i++) if (source[i].Type is not (3 or 4 or 5)) count++;
        var items = new IntervalIndex<Item>.Entry[count];
        int next = 0;
        for (int i = 0; i < source.Count; i++)
        {
            var n = source[i];
            if (n.Type is 3 or 4 or 5) continue;
            if (n.IsReversedHold) maxReversedLead = Math.Max(maxReversedLead, n.Time - n.End);
            items[next++] = new(new(n, map?.Beat(n.Time) ?? double.NaN, map?.Beat(n.End) ?? double.NaN), n.Time, n.End, i);
        }
        index = new(items, owned: true);
        var preview = DensePreview.Reduce(index.Entries, static e => e.Start,
            static e => (e.Value.Note.Type, e.Value.Note.Lane, e.End));
        if (preview != null)
        {
            previewIndex = new(preview.Items, owned: true);
            previewOrdinals = preview.Ordinals;
            PreviewRuntime = new NoteRuntimeData[preview.Items.Length];
            for (int i = 0; i < preview.Items.Length; i++)
            {
                var n = preview.Items[i].Value.Note;
                PreviewRuntime[i] = new(n.Time, n.End, unchecked((uint)(n.Type is 1 or 7 or 8 ? n.Lane + 4 : n.Lane)));
            }
        }
        Runtime = new NoteRuntimeData[count];
        for (int i = 0; i < Runtime.Length; i++)
        {
            var n = index.Entries[i].Value.Note;
            Runtime[i] = new(n.Time, n.End, unchecked((uint)(n.Type is 1 or 7 or 8 ? n.Lane + 4 : n.Lane)));
        }
    }

    /// <summary>按起始时刻查找最近的音符拍数，等距时选较早音符，空索引返回 null。</summary>
    public double? NearestBeat(double beat, IBeatClock map)
    {
        int i = SortedSearch.LowerBound(index.Entries, map.Time(beat), static n => n.Start);
        double? left = i > 0 ? map.Beat(index.Entries[i - 1].Start) : null;
        double? right = i < Count ? map.Beat(index.Entries[i].Start) : null;
        return left == null ? right : right == null || beat - left.Value <= right.Value - beat ? left : right;
    }

    /// <summary>查询与指定时间窗口重叠的完整音符记录。</summary>
    public IntervalIndex<Item>.Query Visible(double earliestEnd, double latestStart) => index.Overlap(earliestEnd, latestStart);

    /// <summary>在启用预览限制时按层数过滤重叠音符，否则使用完整索引。</summary>
    public PreviewQuery PreviewVisible(double earliestEnd, double latestStart,
        int layers = DensePreview.DefaultStackLayers, bool enabled = true)
        => new((enabled ? previewIndex ?? index : index).Overlap(earliestEnd, latestStart),
            enabled ? previewOrdinals : null, DensePreview.ValidStackLayers(layers));

    /// <summary>绘制用区间查询。较早的尾锚也可以进入视野；按键查询和原生批处理下标仍按头时刻排列。</summary>
    public PreviewQuery PreviewSpans(double from, double to, int layers = DensePreview.DefaultStackLayers, bool enabled = true)
        => maxReversedLead == 0 ? PreviewVisible(from, to, layers, enabled)
            : PreviewVisible(from, Math.BitIncrement(to + maxReversedLead), layers, enabled) with { VisualEnd = to };

    public readonly struct PreviewQuery(IntervalIndex<Item>.Query query, ushort[]? ordinals, int layers)
        : IEnumerable<IntervalIndex<Item>.Entry>
    {
        internal double? VisualEnd { get; init; }
        public PreviewEnumerator GetEnumerator() => new(query.GetEnumerator(), ordinals, layers) { VisualEnd = VisualEnd };
        IEnumerator<IntervalIndex<Item>.Entry> IEnumerable<IntervalIndex<Item>.Entry>.GetEnumerator() => GetEnumerator();
        IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
    }

    public struct PreviewEnumerator(IntervalIndex<Item>.Enumerator source, ushort[]? ordinals, int layers)
        : IEnumerator<IntervalIndex<Item>.Entry>
    {
        internal double? VisualEnd { get; init; }
        public IntervalIndex<Item>.Entry Current => source.Current;
        public int CurrentIndex => source.CurrentIndex;
        object IEnumerator.Current => Current;
        public bool MoveNext()
        {
            while (source.MoveNext())
            {
                if (ordinals != null && ordinals[source.CurrentIndex] >= layers) continue;
                if (VisualEnd is double to && source.Current.Start > to && source.Current.End > to) continue;
                return true;
            }
            return false;
        }
        public void Dispose() { }
        public void Reset() => throw new NotSupportedException();
    }

    /// <summary>仅枚举与指定时间窗口重叠的音符对象。</summary>
    public Query Candidates(double earliestEnd, double latestStart) => new(Visible(earliestEnd, latestStart));

    public readonly struct Query(IntervalIndex<Item>.Query query) : IEnumerable<Note>
    {
        public Enumerator GetEnumerator() => new(query.GetEnumerator());
        IEnumerator<Note> IEnumerable<Note>.GetEnumerator() => GetEnumerator();
        IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
    }

    public struct Enumerator(IntervalIndex<Item>.Enumerator source) : IEnumerator<Note>
    {
        public Note Current => source.Current.Value.Note;
        object IEnumerator.Current => Current;
        public bool MoveNext() => source.MoveNext();
        public void Dispose() { }
        public void Reset() => throw new NotSupportedException();
    }
}
