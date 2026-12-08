// 通过有序起点和子树最大终点索引跨越查询区间的事件。

using System.Collections;

namespace KenomaGMK.Core;

/// <summary>按区间起点排列记录，并缓存子树的最大终点；查询保留跨过窗口起点的区间。</summary>
/// <typeparam name="T">与每个区间关联的业务值类型。</typeparam>
public sealed class IntervalIndex<T>
{
    /// <summary>具有稳定来源顺序的区间索引项。</summary>
    public readonly record struct Entry(T Value, double Start, double End, int Order);
    readonly Entry[] entries;
    readonly double[] maxEnd;
    readonly int leaf;
    Dictionary<int, int>? orderPositions;

    /// <summary>按起点顺序存储的区间记录。</summary>
    public IReadOnlyList<Entry> Entries => entries;

    /// <summary>复制输入记录并建立子树最大结束位置的索引。</summary>
    public IntervalIndex(IEnumerable<Entry> source) : this(source.ToArray(), true) { }

    internal IntervalIndex(Entry[] source, bool owned)
    {
        entries = owned ? source : source.ToArray();
        bool sorted = true;
        for (int i = 1; i < entries.Length; i++)
            if (entries[i - 1].Start > entries[i].Start) { sorted = false; break; }
        if (!sorted)
            Array.Sort(entries, static (a, b) =>
            {
                int c = a.Start.CompareTo(b.Start);
                return c != 0 ? c : a.Order.CompareTo(b.Order);
            });
        leaf = 1;
        while (leaf < entries.Length) leaf = checked(leaf * 2);
        // 叶节点已经存放在 entries，只需为内部节点保存最大终点。
        maxEnd = new double[leaf];
        for (int i = leaf - 1; i > 0; i--) maxEnd[i] = Math.Max(EndAt(i * 2), EndAt(i * 2 + 1));
    }

    double EndAt(int node)
    {
        if (node < leaf) return maxEnd[node];
        int i = node - leaf;
        return i < entries.Length ? Math.Max(entries[i].Start, entries[i].End) : double.NegativeInfinity;
    }

    /// <summary>仅供编辑器在起点顺序不变时增量替换。若必须重建则返回 false，原区间不变。更新与查询不能并发执行。</summary>
    public bool TryUpdate(IReadOnlyList<Entry> replacement)
    {
        if (replacement.Count != entries.Length) return false;
        orderPositions ??= entries.Select((e, i) => (e.Order, Index: i)).ToDictionary(e => e.Order, e => e.Index);
        foreach (var e in replacement)
            if (!orderPositions.TryGetValue(e.Order, out int i) || entries[i].Start != e.Start) return false;
        foreach (var e in replacement)
        {
            int i = orderPositions[e.Order];
            if (EqualityComparer<Entry>.Default.Equals(entries[i], e)) continue;
            entries[i] = e;
            int node = leaf + i;
            while ((node /= 2) > 0) maxEnd[node] = Math.Max(EndAt(node * 2), EndAt(node * 2 + 1));
        }
        return true;
    }

    /// <summary>返回与闭区间重叠的记录视图。</summary>
    public Query Overlap(double start, double end) => new(this, start, end);

    /// <summary>按需遍历重叠项的值类型查询视图。</summary>
    public readonly struct Query(IntervalIndex<T> index, double start, double end) : IEnumerable<Entry>
    {
        public Enumerator GetEnumerator() => new(index, start, end);
        IEnumerator<Entry> IEnumerable<Entry>.GetEnumerator() => GetEnumerator();
        IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
    }

    /// <summary>按起点顺序遍历并跳过不可能重叠的子树。</summary>
    public struct Enumerator : IEnumerator<Entry>
    {
        readonly IntervalIndex<T> index;
        readonly double start, end;
        int node;

        public Entry Current { get; private set; }
        public int CurrentIndex { get; private set; }
        object IEnumerator.Current => Current;

        internal Enumerator(IntervalIndex<T> index, double start, double end)
        {
            this.index = index;
            this.start = start;
            this.end = end;
            node = 1;
            Current = default;
            CurrentIndex = -1;
        }

        void NextSubtree()
        {
            while (node > 1 && (node & 1) != 0) node /= 2;
            node = node == 1 ? 0 : node + 1;
        }

        public bool MoveNext()
        {
            while (node != 0)
            {
                if (node < index.leaf)
                {
                    if (index.maxEnd[node] < start)
                    {
                        NextSubtree();
                        continue;
                    }
                    node *= 2;
                    continue;
                }
                int i = node - index.leaf;
                if (i >= index.entries.Length || index.entries[i].Start > end)
                {
                    node = 0;
                    break;
                }
                NextSubtree();
                var entry = index.entries[i];
                if (Math.Max(entry.Start, entry.End) < start) continue;
                Current = entry;
                CurrentIndex = i;
                return true;
            }
            return false;
        }

        public void Dispose() { }
        public void Reset() => throw new NotSupportedException();
    }
}
