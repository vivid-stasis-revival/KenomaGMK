using System.Runtime.InteropServices;
using KenomaGMK.Core;
using Microsoft.Win32.SafeHandles;

namespace KenomaGMK.Native;

/// <summary>轨道的首片段索引、连续片段数和首段开始前的采样值。</summary>
[StructLayout(LayoutKind.Sequential)]
public readonly record struct TrackRange(uint Offset, uint Count, double Initial);

/// <summary>Time 与 Duration 的单位均为秒。Ease 使用轨道 ABI 编号，可通过 TrackSnapshot.EaseId 从名字取得。</summary>
[StructLayout(LayoutKind.Sequential)]
public readonly record struct TrackSegment(double Time, double Duration, double From, double To, uint Ease, uint Reserved = 0);

/// <summary>不可变的多轨道快照。Evaluate 仅读取轨道，可在独立输出区并发求值。宿主在所有调用结束后释放快照。</summary>
public sealed unsafe partial class TrackSnapshot : IDisposable
{
    private static readonly string[] Names = ("linear inSine outSine inOutSine inQuad outQuad inOutQuad inCubic outCubic inOutCubic " +
        "inQuart outQuart inOutQuart inQuint outQuint inOutQuint inExpo outExpo inOutExpo inCirc outCirc inOutCirc " +
        "inBack outBack inOutBack inElastic outElastic inOutElastic inBounce outBounce inOutBounce").Split(' ');
    private readonly TrackRange[] ranges;
    private readonly TrackSegment[] segments;
    private readonly Handle handle = new();
    private bool disposed;

    /// <summary>将命名缓动转换为轨道 ABI 编号。未知名称抛出 InvalidDataException。</summary>
    public static uint EaseId(string name)
    {
        int index = Array.IndexOf(Names, Easings.Normalize(name));
        return index >= 0 ? (uint)index : throw new InvalidDataException($"未知轨道缓动 {name}");
    }

    private sealed class Handle : SafeHandleZeroOrMinusOneIsInvalid
    {
        internal Handle() : base(true) { }
        internal void Attach(nint pointer) => SetHandle(pointer);
        protected override bool ReleaseHandle() { Free(handle); return true; }
    }

    [LibraryImport("kenoma_native", EntryPoint = "kg_core_tracks_create")]
    private static partial int Create(TrackRange* ranges, nuint count, TrackSegment* segments, nuint length, out nint handle);

    [LibraryImport("kenoma_native", EntryPoint = "kg_core_tracks_free")]
    private static partial void Free(nint handle);

    [LibraryImport("kenoma_native", EntryPoint = "kg_core_tracks_eval")]
    private static partial int Sample(Handle handle, double seconds, double* outputs, nuint count);

    [LibraryImport("kenoma_native", EntryPoint = "kg_core_tracks_abi_version")]
    private static partial uint Version();

    /// <summary>复制输入表并验证区间、片段起点顺序和编号。缺少原生库时保留托管快照。</summary>
    public TrackSnapshot(ReadOnlySpan<TrackRange> tracks, ReadOnlySpan<TrackSegment> items, bool preferNative = true)
    {
        foreach (var track in tracks)
        {
            if ((ulong)track.Offset + track.Count > (ulong)items.Length)
                throw new ArgumentException("轨道区间越界。", nameof(tracks));
            double previous = double.NegativeInfinity;
            foreach (var segment in items.Slice((int)track.Offset, (int)track.Count))
            {
                if (previous > segment.Time || segment.Ease >= Names.Length || segment.Reserved != 0)
                    throw new ArgumentException("片段顺序或 ABI 字段无效。", nameof(items));
                previous = segment.Time;
            }
        }
        if (preferNative && NoteMotion.NativeAvailable && Version() == 0x00030000)
        {
            fixed (TrackRange* r = tracks)
            fixed (TrackSegment* s = items)
            {
                int status = Create(r, (nuint)tracks.Length, s, (nuint)items.Length, out var pointer);
                if (status == 0) handle.Attach(pointer);
                else if (status != -2) throw new InvalidOperationException($"创建轨道失败 {status}");
            }
        }
        Count = tracks.Length;
        ranges = handle.IsInvalid ? tracks.ToArray() : [];
        segments = handle.IsInvalid ? items.ToArray() : [];
    }

    /// <summary>待采样的轨道数。</summary>
    public int Count { get; }

    /// <summary>同时刻选择最后声明的片段，回退只改变查询位置。非正持续时间直接取得终值。</summary>
    public void Evaluate(double seconds, Span<double> outputs)
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        if (outputs.Length < Count) throw new ArgumentException("输出不足。", nameof(outputs));
        if (!handle.IsInvalid)
        {
            fixed (double* output = outputs)
                if (Sample(handle, seconds, output, (nuint)Count) != 0) throw new InvalidOperationException("轨道求值失败。");
            return;
        }
        for (int i = 0; i < Count; i++)
        {
            var r = ranges[i];
            int start = (int)r.Offset, lo = start, hi = start + (int)r.Count;
            while (lo < hi)
            {
                int mid = lo + (hi - lo) / 2;
                if (segments[mid].Time <= seconds) lo = mid + 1;
                else hi = mid;
            }
            if (lo == start) { outputs[i] = r.Initial; continue; }
            var s = segments[lo - 1];
            outputs[i] = s.Duration <= 0 ? s.To : s.From + (s.To - s.From) * Easings.Eval(Names[s.Ease], (seconds - s.Time) / s.Duration);
        }
    }

    /// <summary>释放原生快照。后续求值抛出 ObjectDisposedException。</summary>
    public void Dispose() { disposed = true; handle.Dispose(); }
}
