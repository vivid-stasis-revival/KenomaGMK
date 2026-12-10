using System.Diagnostics;
using KenomaGMK.Native;

namespace KenomaGMK.Runtime.Timeline;

/// <summary>基于 <see cref="TrackSnapshot"/> 的线程安全多轨道原生运行时，按帧缓存求值供并发展开与导出读取。</summary>
public sealed class NativeTrackRuntime : ITimelineNativeRuntime, IDisposable
{
    sealed class FrameValues(int count)
    {
        public readonly double[] Values = new double[count];
        public double Time;
        public bool Ready;
    }

    static readonly bool Profile = Environment.GetEnvironmentVariable("KENOMA_TIMELINE_PROFILE") == "1"
        || Environment.GetEnvironmentVariable("KG_RUST_TIMELINE_PROFILE") == "1";

    readonly TrackSnapshot snapshot;
    readonly Dictionary<(string Name, int Proxy), int> indices;
    readonly ThreadLocal<FrameValues> frame;
    readonly Action<string>? diagnostic;
    readonly bool strict;
    int disabled;
    int reported;
    long profiledFrames;
    long profileTicks;

    /// <summary>当前原生批量求值是否仍处于激活状态。</summary>
    public bool Active => Volatile.Read(ref disabled) == 0 && snapshot.IsNative;

    /// <summary>快照中包含的轨道数量。</summary>
    public int TrackCount => snapshot.Count;

    NativeTrackRuntime(TrackSnapshot snapshot, Dictionary<(string Name, int Proxy), int> indices, bool strict, Action<string>? diagnostic)
    {
        this.snapshot = snapshot;
        this.indices = indices;
        this.strict = strict;
        this.diagnostic = diagnostic;
        frame = new ThreadLocal<FrameValues>(() => new FrameValues(snapshot.Count));
    }

    /// <summary>为轨道集合构建原生批量运行时；未启用或原生不可用时返回 null（Required 模式除外）。</summary>
    public static NativeTrackRuntime? TryCreate(
        IReadOnlyDictionary<(string Name, int Proxy), CustomTimeline.Track> tracks,
        Func<string, int, double> initial,
        ChartEngineMode mode = ChartEngineMode.Auto,
        Action<string>? diagnostic = null)
    {
        if (mode == ChartEngineMode.Managed) return null;
        if (!TrackSnapshot.NativeAvailable)
        {
            if (mode == ChartEngineMode.Required)
                throw new InvalidOperationException("Kenoma native library is unavailable for required timeline evaluation.");
            return null;
        }
        try
        {
            var ranges = new TrackRange[tracks.Count];
            var segments = new List<TrackSegment>();
            var indices = new Dictionary<(string Name, int Proxy), int>(tracks.Count);
            int slot = 0;
            foreach (var pair in tracks)
            {
                if (pair.Value.Count > int.MaxValue - segments.Count)
                    throw new InvalidDataException("Timeline segment count overflow.");
                double defaultValue = initial(pair.Key.Name, pair.Key.Proxy);
                ranges[slot] = new TrackRange((uint)segments.Count, (uint)pair.Value.Count, defaultValue);
                indices.Add(pair.Key, slot);
                foreach (var segment in pair.Value)
                {
                    uint ease = TrackSnapshot.EaseId(segment.Ease);
                    segments.Add(new TrackSegment(segment.Time, segment.Duration, segment.From, segment.To, ease));
                }
                slot++;
            }
            var snapshot = new TrackSnapshot(ranges, segments.ToArray(), mode);
            if (!snapshot.IsNative)
            {
                snapshot.Dispose();
                if (mode == ChartEngineMode.Required)
                    throw new InvalidOperationException("Kenoma native track snapshot failed to initialize.");
                return null;
            }
            diagnostic?.Invoke($"[KenomaTimeline] native batch evaluator ready: {tracks.Count} tracks, {segments.Count} segments ({mode}).");
            return new NativeTrackRuntime(snapshot, indices, mode is ChartEngineMode.Required or ChartEngineMode.Verify, diagnostic);
        }
        catch (Exception ex) when (! (mode is ChartEngineMode.Required or ChartEngineMode.Verify) &&
            ex is DllNotFoundException or EntryPointNotFoundException or InvalidDataException or InvalidOperationException or BadImageFormatException or OverflowException)
        {
            diagnostic?.Invoke($"[KenomaTimeline] {ex.Message}; falling back to managed tracks.");
            return null;
        }
    }

    public void PrepareFrame(double time)
    {
        if (Volatile.Read(ref disabled) != 0) return;
        var current = frame.Value!;
        if (current.Ready && current.Time == time) return;
        current.Ready = false;
        long started = Profile ? Stopwatch.GetTimestamp() : 0;
        try
        {
            snapshot.Evaluate(time, current.Values);
            current.Time = time;
            current.Ready = true;
            if (Profile)
            {
                Interlocked.Add(ref profileTicks, Stopwatch.GetTimestamp() - started);
                long frames = Interlocked.Increment(ref profiledFrames);
                if (frames % 600 == 0)
                {
                    double averageMs = Interlocked.Read(ref profileTicks) * 1000.0 / Stopwatch.Frequency / frames;
                    Console.Error.WriteLine($"[KenomaTimeline] evaluated {snapshot.Count} tracks/frame, avg={averageMs:F3} ms ({frames} frames).");
                }
            }
        }
        catch (Exception ex) when (!strict && ex is DllNotFoundException or EntryPointNotFoundException or InvalidDataException or InvalidOperationException or BadImageFormatException)
        {
            Volatile.Write(ref disabled, 1);
            if (Interlocked.Exchange(ref reported, 1) == 0)
                diagnostic?.Invoke($"[KenomaTimeline] {ex.Message}; falling back to managed tracks.");
        }
    }

    public bool TryGet(string name, int proxy, double time, out double value)
    {
        value = 0;
        if (Volatile.Read(ref disabled) != 0 || !indices.TryGetValue((name, proxy), out int slot)) return false;
        var current = frame.Value!;
        if (!current.Ready || current.Time != time) return false;
        value = current.Values[slot];
        return true;
    }

    public void Dispose()
    {
        Volatile.Write(ref disabled, 1);
        snapshot.Dispose();
        frame.Dispose();
    }
}
