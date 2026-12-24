using KenomaGMK.Core;
using KenomaGMK.Runtime.Timeline;

namespace KenomaGMK.Runtime.Mpf;

/// <summary>实时游玩模式查询基础轨道段信息时返回的结果。</summary>
public readonly record struct MpfTrackSample(bool HasTrack, double SegmentStart, double SegmentEnd, double BaseValue);

/// <summary>实时 60 Hz 游戏宿主的公共 MPF 运行时：按激活顺序调度、维护写入覆盖状态并发出回调与侧边脉冲。</summary>
public sealed class MpfLiveRuntime : IMpfSessionHost
{
    readonly IBeatClock clock;
    readonly int proxyCount;
    readonly IMpfSessionAdapter adapter;
    readonly Func<string, double, int, MpfTrackSample> resolveBaseTrack;
    readonly Func<string, double, int, double> fallbackValue;
    readonly Action<double, string, double, double, int>? onCallback;
    readonly MpfPlayback? playback;
    readonly Dictionary<(string Name, int Proxy), (double Time, double Value, double Registered)> writes = [];
    readonly List<(double Time, int Skin)> skinCallbacks = [];
    readonly MpfSchedule schedule;
    double now;

    /// <summary>当前帧提交的侧边粒子突发脉冲；每次 <see cref="Advance"/> 时刷新。</summary>
    public List<(double Time, string Name, int Count)> SideBursts { get; } = [];

    /// <summary>脚本运行时诊断输出（例如缺失脚本、执行异常）。</summary>
    public Action<string>? Diagnostic { get; set; }

    /// <summary>是否已向任一非负 proxy 写入过变量。</summary>
    public bool HasProxyWrites => writes.Keys.Any(static k => k.Proxy >= 0);

    /// <summary>当前已被脚本写入过的所有轨道键。</summary>
    public IEnumerable<(string Name, int Proxy)> Keys => writes.Keys;

    public MpfLiveRuntime(
        string? chartPath,
        IEnumerable<FrameEvent> perFrame,
        IBeatClock clock,
        int proxyCount,
        IMpfSessionAdapter adapter,
        Func<string, double, int, MpfTrackSample> resolveBaseTrack,
        Func<string, double, int, double> fallbackValue,
        Action<string, int, string, bool> chartDiagnostic,
        Action<double, string, double, double, int>? onCallback = null,
        bool customGimmick = true,
        bool customSkinChangeEnabled = false)
    {
        this.clock = clock;
        this.proxyCount = proxyCount;
        this.adapter = adapter;
        this.resolveBaseTrack = resolveBaseTrack;
        this.fallbackValue = fallbackValue;
        this.onCallback = onCallback;
        schedule = new(
            MpfWriteOrder.Activation,
            1e-9,
            false,
            Easings.Eval,
            WriteMod,
            e =>
            {
                if (customGimmick && CustomScope.IsPresentationCallback(e.Name)
                    && (e.Name != "changeskin" || customSkinChangeEnabled))
                {
                    if (CustomScope.PresentationValue(e.Name, e.From, e.To) is { } pv)
                    {
                        if (e.Name == "changeskin")
                            skinCallbacks.Add((now, (int)pv));
                        else
                            WriteMod(e.Name, -1, pv, now);
                    }
                    return;
                }
                this.onCallback?.Invoke(e.Start, e.Name, e.From, e.To, e.Order);
            })
        {
            AcceptCallback = name => (customGimmick && CustomScope.IsPresentationCallback(name)
                && (name != "changeskin" || customSkinChangeEnabled))
                || this.onCallback != null
        };

        string? root = string.IsNullOrEmpty(chartPath) ? null : Path.GetDirectoryName(chartPath);
        if (root == null || !Directory.Exists(Path.Combine(root, "cmpf"))) return;
        string difficulty = SongResources.Difficulty(chartPath!);
        var catalog = MpfSourceCatalog.FindFiles(root, difficulty, null);
        var loaded = MpfSourceCatalog.LoadScripts(
            catalog,
            perFrame,
            isSkipped: null,
            (src, msg, err) => chartDiagnostic(src, 0, msg, err),
            reportMissingScript: true,
            throwOnInvalidOrOversized: true);
        if (loaded.Ranges.Count == 0) return;
        var programs = loaded.Scripts.ToDictionary(p => p.Key, p => p.Value.Language, StringComparer.Ordinal);
        playback = new(programs, loaded.Ranges, (IMpfSessionHost)this, realtime: true);
    }

    public void Advance(double seconds, bool seek)
    {
        SideBursts.Clear();
        if (seek) playback?.Seek(seconds);
        else playback?.Update(seconds);
    }

    public double Get(string name, double time, int proxy = -1)
    {
        if (proxy == -1 && name is ("pburstleft" or "pburstright"))
            return writes.TryGetValue((name, proxy), out var pulse) ? pulse.Value : 0;
        if (writes.TryGetValue((name, proxy), out var w))
        {
            var sample = resolveBaseTrack(name, time, proxy);
            if (!sample.HasTrack || Math.Min(time, sample.SegmentEnd) < w.Time || w.Registered >= sample.SegmentStart)
                return w.Value;
        }
        return fallbackValue(name, time, proxy);
    }

    public void WriteMod(string name, int proxy, double value, double? tweenRegistered)
    {
        if (!double.IsFinite(value)) throw new InvalidDataException("Non-finite mod value.");
        writes[(name, proxy)] = (now, value, tweenRegistered ?? double.NegativeInfinity);
    }

    /// <summary>返回时刻 <paramref name="time"/> 之前最后一次高于基础轨道段的 MPF <c>changeskin</c> 回调皮肤编号。</summary>
    public int? SkinAt(double time)
    {
        int index = SortedSearch.UpperBound(skinCallbacks, time, static x => x.Time) - 1;
        if (index < 0) return null;
        var sample = resolveBaseTrack("changeskin", time, -1);
        if (sample.HasTrack && sample.SegmentStart <= time && skinCallbacks[index].Time < sample.SegmentStart)
            return null;
        return skinCallbacks[index].Skin;
    }

    IBeatClock IMpfSessionHost.Clock => clock;
    int IMpfSessionHost.ProxyCount => proxyCount;
    MpfSchedule IMpfSessionHost.Schedule => schedule;
    IMpfSessionAdapter IMpfSessionHost.Session => adapter;
    bool IMpfSessionHost.QueueSetAtByBeat => false;
    void IMpfSessionHost.BeginPhase(MpfFrame frame) => now = frame.Seconds;
    double IMpfSessionHost.ReadMod(string name, int proxy, double seconds, MpfFrame frame) => Get(name, seconds, proxy);
    void IMpfSessionHost.ExtendEnd(double seconds) { }

    void IMpfSessionHost.AfterScheduleAdvance(MpfFrame frame)
    {
        now = frame.Seconds;
        ConsumeSide("pburstleft");
        ConsumeSide("pburstright");
        void ConsumeSide(string name)
        {
            if (!writes.Remove((name, -1), out var w) || !frame.AllowExternalEffects) return;
            double groups = Math.Round(w.Value, MidpointRounding.ToEven);
            if (groups is > 0 and <= 4096) SideBursts.Add((now, name, (int)groups));
        }
    }

    void IMpfSessionHost.ResetSimulation()
    {
        schedule.Reset();
        writes.Clear();
        skinCallbacks.Clear();
        adapter.ResetTimingWindows();
    }

    void IMpfSessionHost.ReportError(string script, MpfFrame frame, Exception error) =>
        Diagnostic?.Invoke($"MPF {script}/{frame.Phase}: {error.Message}");
}
