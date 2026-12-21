using KenomaGMK.Core;
using KenomaGMK.Runtime.Timeline;

namespace KenomaGMK.Runtime.Mpf;

/// <summary>在固定 60 Hz 逻辑时钟上离线模拟 CGMK 1.14.x MPF 脚本、采样轨道并遵循原生覆盖优先级。</summary>
public sealed class MpfOfflineTimeline
{
    public readonly record struct Write(double Time, double Value, double? TweenRegistered = null);

    public sealed class Environment
    {
        public required Chart Chart { get; init; }
        public required IBeatClock Bpm { get; init; }
        public bool CustomSkinChangeEnabled { get; init; }
        public required double TimelineEnd { get; init; }
        public required double NoteValue { get; init; }
        public required MpfSourceCatalog.Result Sources { get; init; }
        public Func<string, bool>? IsNativeBound { get; init; }
        public required Func<string, int, double, double> NativeRawValue { get; init; }
        public required Func<string, int, double, double> NativeTrackWriteTime { get; init; }
        public required Func<string, int, double, double> NativeTrackStartTime { get; init; }
        public required Func<double, double> SongSpeedAt { get; init; }
    }

    sealed class ScriptEntry(string name, string path, MpfScriptLanguage language)
    {
        internal readonly string Name = name;
        internal readonly string Path = path;
        internal readonly MpfScriptLanguage Language = language;
        internal int DebugMessages;
        internal bool OfflineStateNotice;
    }

    sealed class OfflineSessionAdapter(MpfOfflineTimeline owner) : IMpfSessionAdapter
    {
        readonly MpfOfflineGameState game = new(owner.env.NoteValue);
        bool inputNotice;

        public double GetJudgmentCount(int kind) => game.Judge(kind);
        public double GetEarlyCount(int kind) => game.Early(kind);
        public double GetLateCount(int kind) => game.Late(kind);
        public double Combo => game.Combo;
        public double MaxCombo => game.MaxCombo;
        public double Score => game.Score;
        public double MinusScore => game.MinusScore;
        public double ExScore => game.ExScore;
        public double AccuracySum => game.AccuracySum;
        public double TotalJudgeCount => game.Count;
        public double NoteValue => game.NoteValue;
        public bool Autoplay => false;
        public double GameFps => 60d;
        public IReadOnlyList<double> TimingWindows => game.Timings;
        public double SongSpeedAt(double seconds) => owner.env.SongSpeedAt(seconds);

        public void AddJudgmentCount(int kind, double delta, bool extraFlag, bool allowExternalEffects) => game.Add(kind, delta, extraFlag);
        public void SetTimingWindow(int kind, double ms) => game.Timings[kind] = ms;
        public void ResetTimingWindows() => game.ResetTimings();

        public bool CheckLane(int lane, MpfInputState state) => false;
        public bool CheckKeyboardKey(int device, int key) => false;
        public bool CheckMouseButton(int device, int button) => false;
        public bool CheckMouseWheelUp() => false;
        public bool CheckMouseWheelDown() => false;
        public (double X, double Y) GetMousePosition() => (0d, 0d);

        public void WriteLog(string script, string function, string formattedMessage, bool allowExternalEffects)
        {
            var entry = owner.scripts[script];
            if (entry.DebugMessages++ < 8)
                owner.env.Chart.Diagnostics.Add(new(entry.Path, 0, "MPF " + function + ": " + formattedMessage));
        }

        public void NotifySessionStateAccessed(string script, string function)
        {
            var entry = owner.scripts[script];
            if (entry.OfflineStateNotice) return;
            entry.OfflineStateNotice = true;
            owner.env.Chart.Diagnostics.Add(new(entry.Path, 0,
                "MPF " + entry.Name + ": zeroed offline preview counters are shared and updated by script judgment calls; "
                + "live player input, autoplay hits and real AC/FC state are NOT simulated."));
        }

        public void NotifyInputAccessed(string script, string function)
        {
            if (inputNotice) return;
            inputNotice = true;
            owner.env.Chart.Diagnostics.Add(new(owner.scripts[script].Path, 0,
                "MPF input uses an idle offline snapshot: no held/pressed/released keys, no wheel, mouse at (0,0). Live player input is not recorded."));
        }
    }

    sealed class Host(MpfOfflineTimeline owner) : IMpfSessionHost
    {
        public IBeatClock Clock => owner.env.Bpm;
        public int ProxyCount => owner.env.Chart.Proxies;
        public MpfSchedule Schedule => owner.schedule;
        public IMpfSessionAdapter Session => owner.adapter;
        public bool QueueSetAtByBeat => true;

        public void BeginPhase(MpfFrame frame)
        {
            owner.currentTick = frame.Tick;
            owner.currentTime = frame.Seconds;
        }
        public double ReadMod(string name, int proxy, double seconds, MpfFrame frame) => owner.ValueAt(name, proxy, frame);
        public void WriteMod(string name, int proxy, double value, double? tweenRegistered) => owner.WriteMod(name, proxy, value, tweenRegistered);
        public void ExtendEnd(double seconds) => owner.ExtendEnd(seconds);
        public void ResetSimulation() => owner.ResetSimulation();
        public void ReportError(string script, MpfFrame frame, Exception error) =>
            owner.env.Chart.Diagnostics.Add(new(owner.scripts[script].Path, 0, "MPF " + script + " / " + frame.Phase + ": " + error.Message, true));
    }

    readonly Environment env;
    readonly Dictionary<string, ScriptEntry> scripts;
    readonly Dictionary<(string Name, int Proxy), List<Write>> writes;
    readonly List<(double Time, int Skin)> skinCallbacks;
    readonly Func<string, int, double, double> nativeWriteTime;
    readonly Func<string, int, double, double> nativeStartTime;
    readonly MpfSchedule schedule;
    readonly OfflineSessionAdapter adapter;
    bool randomNotice, durationNotice;
    int writeCount, currentTick = -1;
    double currentTime;

    public double End { get; private set; }
    public bool HasProxyWrites => writes.Keys.Any(static key => key.Proxy >= 0);
    public bool Supports(string name) => scripts.ContainsKey(name);
    internal IEnumerable<double> WriteTimes(string name) =>
        writes.TryGetValue((name, -1), out var track) ? track.Select(static write => write.Time) : [];

    MpfOfflineTimeline(Environment env)
    {
        this.env = env;
        scripts = new Dictionary<string, ScriptEntry>(StringComparer.Ordinal);
        writes = [];
        skinCallbacks = [];
        nativeWriteTime = env.NativeTrackWriteTime;
        nativeStartTime = env.NativeTrackStartTime;
        schedule = new(MpfWriteOrder.Registration, 1e-8, true, Easings.Eval, WriteMod, ApplyPresentation)
        {
            AcceptCallback = name => env.Chart.ObjectName == "obj_custom_gimmick" &&
                CustomScope.IsPresentationCallback(name) && (name != "changeskin" || env.CustomSkinChangeEnabled)
        };
        adapter = new(this);
    }

    MpfOfflineTimeline(MpfOfflineTimeline source, Func<string, int, double, double> writeTime, Func<string, int, double, double> startTime)
    {
        env = source.env;
        scripts = source.scripts;
        writes = source.writes;
        skinCallbacks = source.skinCallbacks;
        nativeWriteTime = writeTime;
        nativeStartTime = startTime;
        schedule = source.schedule;
        adapter = source.adapter;
        End = source.End;
    }

    /// <summary>创建只读快照副本以绑定独立的原生轨道查询（用于并行导出渲染）。</summary>
    public MpfOfflineTimeline Fork(Func<string, int, double, double> writeTime, Func<string, int, double, double> startTime) =>
        new(this, writeTime, startTime);

    void WarnRandom()
    {
        if (randomNotice) return;
        randomNotice = true;
        env.Chart.Diagnostics.Add(new("cmpf", 0,
            "MPF uses one deterministic offline RNG shared by scripts; its sequence is not guaranteed to match GameMaker or other game systems."));
    }

    void ResetSimulation()
    {
        if (currentTick >= 0 && writeCount != 0)
            throw new InvalidOperationException("Build a new MPF timeline to resample.");
        schedule.Reset();
        currentTick = -1;
    }

    double ValueAt(string name, int proxy, MpfFrame frame)
    {
        currentTick = frame.Tick;
        currentTime = frame.Seconds;
        if (writes.TryGetValue((name, proxy), out var list) && list.Count > 0 && list[^1].Time == currentTime)
            return list[^1].Value;
        double previousTick = (currentTick - 1) / 60.0;
        return TryValue(name, previousTick, proxy, out double value) ? value : env.NativeRawValue(name, proxy, previousTick);
    }

    void WriteMod(string name, int proxy, double value, double? tweenRegistered = null)
    {
        if (!double.IsFinite(value)) throw new InvalidDataException("ValueError: non-finite MPF mod value.");
        if (++writeCount > 1_000_000) throw new InvalidDataException("MaxLoopReached: MPF preview output exceeds one million writes.");
        var key = (name, proxy);
        if (!writes.TryGetValue(key, out var track)) writes[key] = track = [];
        if (track.Count > 0 && track[^1].Time == currentTime) track[^1] = new(currentTime, value, tweenRegistered);
        else track.Add(new(currentTime, value, tweenRegistered));
    }

    void ApplyPresentation(MpfCallback callback)
    {
        if (CustomScope.PresentationValue(callback.Name, callback.From, callback.To) is not { } value) return;
        if (callback.Name == "changeskin")
        {
            // The skin callback replaces lane_sprites; it does not write mod_changeskin.
            skinCallbacks.Add((currentTime, (int)value));
        }
        else WriteMod(callback.Name, -1, value, currentTime);
    }

    internal int? SkinAt(double time)
    {
        int index = SortedSearch.UpperBound(skinCallbacks, time, static x => x.Time) - 1;
        if (index < 0 || skinCallbacks[index].Time < nativeStartTime("changeskin", -1, time)) return null;
        return skinCallbacks[index].Skin;
    }

    void ExtendEnd(double time)
    {
        if (!double.IsFinite(time) || time > 3600)
        {
            if (!durationNotice)
                env.Chart.Diagnostics.Add(new("cmpf", 0, "MPF preview is limited to 3600 seconds; later scheduled actions are not simulated.", true));
            durationNotice = true;
        }
        End = Math.Max(End, Math.Min(time, 3600));
    }

    /// <summary>裁决 MPF 写入在采样时刻是否覆盖同通道的原版 VSM/VSB 写入。</summary>
    public static bool WinsAgainstNative(double writeTime, double? tweenRegistered, double nativeWriteTime, double nativeStartTime)
    {
        if (nativeWriteTime < writeTime - 1e-9) return true;
        // updateMods 先注册 VSM 缓动再执行 MPF，随后按注册顺序运行。同刻新注册的 MPF 缓动覆盖已有写入，较早注册的未来缓动不能。
        return tweenRegistered is double registered && nativeWriteTime <= writeTime + 1e-9
            && Math.Ceiling(nativeStartTime * 60 - 1e-8) / 60 <= registered + 1e-9;
    }

    /// <summary>只读采样指定时刻的有效脚本写入；遵循同刻与缓动注册优先级。</summary>
    public bool TryValue(string name, double time, int proxy, out double value)
    {
        value = 0;
        if (!double.IsFinite(time) || !writes.TryGetValue((name, proxy), out var list)) return false;
        int i = SortedSearch.UpperBound(list, time, static write => write.Time) - 1;
        if (i < 0) return false;
        Write selected = list[i];
        // Discrete chart callbacks are visible at the exact event time, even between MPF ticks.
        double tick = env.Chart.ObjectName == "obj_custom_gimmick" && name is "uimode" or "bgparticles200"
            ? time : Math.Floor(time * 60 + 1e-8) / 60;
        double nativeWrite = nativeWriteTime(name, proxy, tick);
        if (nativeWrite >= selected.Time - 1e-9)
        {
            double nativeStart = nativeStartTime(name, proxy, tick);
            if (!WinsAgainstNative(selected.Time, selected.TweenRegistered, nativeWrite, nativeStart)) return false;
        }
        value = selected.Value;
        return true;
    }

    /// <summary>发现并解析谱面引用的 MPF 脚本，在 60 Hz 时钟下执行一次并将轨道保存为只读快照。</summary>
    public static MpfOfflineTimeline? Load(Environment env)
    {
        Chart chart = env.Chart;
        if (chart.PerFrame.Count == 0) return null;
        string dir = Path.Combine(env.Sources.Root ?? "", "cmpf");
        if (!chart.PerFrame.Any(frame => env.Sources.Files.ContainsKey(frame.Function)) && env.Sources.Errors.Count == 0) return null;

        if (env.Sources.Errors.Count > 0)
        {
            foreach (string error in env.Sources.Errors)
                chart.Diagnostics.Add(new(dir, 0, error, true));
            return null;
        }
        var runtime = new MpfOfflineTimeline(env);
        var loaded = MpfSourceCatalog.LoadScripts(
            env.Sources,
            chart.PerFrame,
            env.IsNativeBound,
            (src, msg, err) => chart.Diagnostics.Add(new(src, 0, msg, err)),
            reportMissingScript: false,
            throwOnInvalidOrOversized: false);
        foreach (var entry in loaded.Scripts.Values)
        {
            runtime.scripts.Add(entry.Name, new(entry.Name, entry.Path, entry.Language));
            if (entry.Language.RiskLevel is "HIGH_RISK" or "CRITICAL_RISK")
                chart.Diagnostics.Add(new(entry.Path, 0, "MPF declares " + entry.Language.RiskLevel
                    + "; judgment changes affect only the shared offline script state, not real player results."));
        }
        var ranges = loaded.Ranges;
        if (ranges.Count == 0) return null;
        double last = ranges.Max(x => env.Bpm.Time(x.EndBeat));
        runtime.ExtendEnd(Math.Max(env.TimelineEnd, last + .1));
        try
        {
            var programs = runtime.scripts.ToDictionary(p => p.Key, p => p.Value.Language, StringComparer.Ordinal);
            var host = new Host(runtime);
            var playback = new MpfPlayback(programs, ranges, host, false, runtime.WarnRandom);
            for (int tick = 0; tick <= Math.Ceiling(runtime.End * 60); tick++)
                playback.Update(tick / 60d);
        }
        catch (Exception e) when (e is InvalidDataException or DivideByZeroException or OverflowException)
        {
            chart.Diagnostics.Add(new(dir, 0, "MPF preview stopped: " + e.Message, true));
        }
        return runtime;
    }
}
