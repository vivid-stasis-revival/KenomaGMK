using System.Numerics;
using KenomaGMK.Core;
using KenomaGMK.Graphics.Scene;
using KenomaGMK.Runtime.Definitions;
using KenomaGMK.Runtime.Events;
using KenomaGMK.Runtime.Particles;
using KenomaGMK.Runtime.Sequence;

namespace KenomaGMK.Runtime.Timeline;

/// <summary>
/// 实时 60 Hz 步进式谱面与原版对象状态机，供游戏实时播放与可回放寻址共用。
/// 集中管理全局/代理通道默认值、按激活顺序解析 573613 继承端点、freeze 锁存、
/// 原版逐帧内核、序列写入、回调淡入、侧边脉冲及音符运动位置计算。
/// </summary>
public sealed class GimmickSteppedEngine
{
    sealed class Tween(VsbMod source, string name, double start, double duration)
    {
        public VsbMod Source = source;
        public string Name = name;
        public double Start = start, Duration = duration, From;
        public bool Began;
    }

    sealed record TempoPoint(double Time, double Beat, double Bpm) : ITempoSegment;

    readonly GimmickDefinition? definition;
    readonly string difficulty;
    readonly double scrollSpeed;
    readonly Dictionary<string, double> global = new(StringComparer.Ordinal);
    readonly Dictionary<string, double>[] proxies;
    readonly IReadOnlyList<VsbCallback> callbacks;
    readonly Tween[] scheduled;
    readonly List<Tween> active = [];
    readonly List<ITempoSegment> effectBpm = [];
    readonly double effectOffset;
    readonly Dictionary<string, double> animationFrames = new(StringComparer.Ordinal);
    long burstSequence;
    long frameNumber;
    int cursor;
    double stepTime = double.NegativeInfinity;
    double toggleX = 1;

    public GimmickDefinition? Definition => definition;
    public string Difficulty => difficulty;
    public double ScrollSpeed => scrollSpeed;
    public double EffectOffsetMs => effectOffset;
    public IReadOnlyList<ITempoSegment> EffectBpm => effectBpm;
    public IReadOnlyDictionary<string, double> Globals => global;
    public IReadOnlyList<IReadOnlyDictionary<string, double>> Proxies => proxies;
    public IReadOnlyDictionary<string, double> AnimationFrames => animationFrames;
    public List<NativeEffectEvent> Events { get; } = [];
    public List<NativeParticleBurst> Bursts { get; } = [];
    public bool HasProxyTracks { get; }
    public bool ReplayingHistory { get; private set; }
    public double PreviousTimeMs { get; private set; } = double.NegativeInfinity;
    public double PreviousStepMs { get; private set; } = double.NegativeInfinity;

    public bool UsesHallOfMirrors =>
        scheduled.Any(static t => t.Name == "hom")
        || Value("hom") != 0
        || definition?.ValueBindings.ContainsKey("hom") == true
        || definition?.ModAliases.ContainsKey("hom") == true;

    public double NoteAlpha => Value("notealp", fallback: 1);
    public double UiAlpha => Value("uialpha", fallback: 1);
    public double Rotation => Value("noterot");
    public double DrawUntil => Value("drawuntil", fallback: double.PositiveInfinity);
    public double FreezeMs => Value("freeze");

    public GimmickSteppedEngine(
        VsbBlock? block,
        IReadOnlyList<ITempoSegment> baseBpmSegments,
        double baseOffsetMs,
        double scrollSpeed,
        string difficulty,
        GimmickDefinition? definition,
        Action<string>? unresolvedWarning = null)
    {
        this.definition = definition;
        this.difficulty = difficulty;
        this.scrollSpeed = scrollSpeed;
        effectOffset = definition?.OffsetOverrideMs ?? baseOffsetMs;

        if (definition?.FixedBpm is { } fixedBpm)
        {
            effectBpm.Add(new TempoPoint(0, 0, fixedBpm));
        }
        else if (definition?.BpmOverride is { Count: > 0 } replacement)
        {
            double ms = 0, lastBeat = 0, lastBpm = replacement[0].Bpm;
            foreach (var point in replacement)
            {
                ms += (point.Beat - lastBeat) * 60000 / lastBpm;
                effectBpm.Add(new TempoPoint(ms, point.Beat, point.Bpm));
                lastBeat = point.Beat;
                lastBpm = point.Bpm;
            }
        }
        else
        {
            effectBpm.AddRange(baseBpmSegments);
        }

        int proxyCount = block?.ProxyCount ?? 0;
        proxies = Enumerable.Range(0, proxyCount)
            .Select(static _ => new Dictionary<string, double>(StringComparer.Ordinal))
            .ToArray();
        callbacks = block?.Callbacks ?? Array.Empty<VsbCallback>();

        var list = new List<Tween>();
        IReadOnlyList<string> globalNames = ModCatalog.GlobalNames;
        foreach (var m in block?.Mods ?? Array.Empty<VsbMod>())
        {
            string? name = m.ModId < globalNames.Count
                ? globalNames[m.ModId]
                : m.ModId >= 129 && definition != null && m.ModId - 129 < definition.ExtraMods.Length
                    ? definition.ExtraMods[m.ModId - 129]
                    : null;
            if (name == null || m.Proxy >= proxies.Length)
            {
                unresolvedWarning?.Invoke($"unresolved-mod:{m.ModId}:proxy:{m.Proxy}");
                continue;
            }
            var (start, bpm) = SegmentTiming.SourceTimeMs(effectBpm, m.StartBeat, effectOffset,
                nativeGimmick: definition?.UsesNativeModTiming == true);
            list.Add(new(m, name, start, m.DurationBeats * 60000 / bpm));
        }
        scheduled = list.OrderBy(static t => t.Source.StartBeat).ToArray();
        HasProxyTracks = scheduled.Any(t => t.Source.Proxy >= 0 && t.Name != ChartModNames.ResetScrollSpeed
            && definition?.CallbackMods.Contains(t.Name) != true
            && NativeSequenceEmitter.SlashCount(definition?.Sequence, t.Name, t.Duration) == null
            && definition?.Signals.ContainsKey(t.Name) != true
            && definition?.SourceNoOps.ContainsKey(t.Name) != true);
        Reset();
    }

    public void Reset()
    {
        ModDefaults.InitializeNativeGlobals(global, scrollSpeed, definition?.Defaults);
        foreach (var p in proxies) ModDefaults.InitializeNativeProxy(p);
        active.Clear();
        Events.Clear();
        Bursts.Clear();
        animationFrames.Clear();
        cursor = 0;
        frameNumber = 0;
        toggleX = 1;
        stepTime = double.NegativeInfinity;
        PreviousStepMs = double.NegativeInfinity;
        foreach (var t in scheduled) t.Began = false;
    }

    public double Value(string name, int proxy = -1, double fallback = 0) =>
        (proxy >= 0 && proxy < proxies.Length ? proxies[proxy] : global).GetValueOrDefault(name, fallback);

    public void Set(string name, double value, int proxy = -1)
    {
        if (double.IsFinite(value) || (name == "drawuntil" && double.IsPositiveInfinity(value)))
            (proxy >= 0 && proxy < proxies.Length ? proxies[proxy] : global)[name] = value;
    }

    public (double Time, double Bpm) TimeAtBeat(double beat) => SegmentTiming.SourceTimeMs(effectBpm, beat, effectOffset);
    public double BeatAt(double ms) => SegmentTiming.SourceBeatMs(effectBpm, ms, effectOffset);
    public double TimeAt(double beat) => TimeAtBeat(beat).Time;

    public double Scalar(GimmickScalar scalar, double timeMs, double beat) =>
        scalar.Evaluate(timeMs / 1000, scalar.TimeOffset == 0 ? beat : BeatAt(timeMs + scalar.TimeOffset * 1000), n => Value(n), difficulty);

    public double TriggerTime(string? name)
    {
        if (string.IsNullOrEmpty(name)) return 0;
        double time = definition?.Sequence?.AutomaticTriggers.GetValueOrDefault(name, double.PositiveInfinity) * 1000 ?? double.PositiveInfinity;
        foreach (var item in scheduled)
            if (item.Name == name) time = Math.Min(time, item.Start);
        return time;
    }

    public double CueTime(double seconds, string? trigger) => Math.Max(seconds * 1000, TriggerTime(trigger));

    public bool WasControlWritten(string name, double ms) =>
        scheduled.Any(t => t.Name == name && t.Source.Proxy < 0 && t.Start <= ms &&
            (t.Start > PreviousStepMs || t.Duration > 0 && ms <= t.Start + t.Duration
                || t.Start + t.Duration > PreviousStepMs && t.Start + t.Duration <= ms));

    public long NextBurstId() => ++burstSequence;

    public void AddSideBurst(double timeMs, string name, int count, float speed, int? sourceOrder=null) =>
        Bursts.Add(new(++burstSequence, timeMs, name == "pburstleft" ? count : 0, name == "pburstright" ? count : 0, speed){SourceOrder=sourceOrder});

    public IEnumerable<NativeEffectEvent> PastEvents(string name, double timeMs, double lifetimeSeconds = double.PositiveInfinity) =>
        Events.Where(e => e.Name == name && e.TimeMs <= timeMs && timeMs < e.TimeMs + lifetimeSeconds * 1000);

    public bool Downscroll(int lane) =>
        NoteMovement.IsDownscroll(NoteMovement.ScrollMultiplier(
            Value("scrollspeed"), Value("scrollind" + lane, fallback: 1), Value("velocity", fallback: 1)));

    public double TargetY(double sourceBps) =>
        NoteMovement.TargetY(Value("driven"), sourceBps, Value("scrollspeed") * Value("velocity", fallback: 1));

    public double CurrentSourceBpm(double songTimeMs)
    {
        double bpm = 120;
        foreach (var segment in effectBpm)
        {
            if (segment.Time > songTimeMs - effectOffset) break;
            bpm = segment.Bpm;
        }
        return Value("source_bps", fallback: bpm / 60) * 60;
    }

    public Vector2 NotePosition(double noteMs, int lane, double lanePosition, double songTimeMs,
        double timingAndVisualOffsetMs, double currentBeat, double sourceBps)
    {
        double freeze = Value("freeze");
        double distance = noteMs + timingAndVisualOffsetMs - (freeze == 0 ? songTimeMs : freeze)
            - Value("yoffsetb") - Value("yoffsetind" + lane) - Value("yoffsetindb" + lane);
        double scroll = NoteMovement.ScrollMultiplier(
            Value("scrollspeed"), Value("scrollind" + lane, fallback: 1), Value("velocity", fallback: 1));
        double xOffset = Value("xoffset") + Value("xoffsetb") + Value("xoffsetind" + lane) + Value("xoffsetindb" + lane);
        var (x, y) = NoteMovement.CustomPosition(
            distance, currentBeat, lanePosition, scroll,
            Value("yoffset"), Value("driven"), sourceBps, Value("wave"),
            Value("boost_time", fallback: 300), Value("boost_distance"), xOffset, Value("beat"));
        return new((float)x, (float)y);
    }

    public void Advance(
        double timeMs,
        bool seek,
        double? frameDeltaMs,
        string resolvedRoom,
        Func<string, bool>? skipScheduledMod = null,
        Func<string, bool?>? resolveCondition = null,
        Action<string>? reportWarning = null,
        Action? onReset = null,
        Action<double, double>? onAfterStep = null)
    {
        if (!double.IsFinite(timeMs)) throw new ArgumentOutOfRangeException(nameof(timeMs));
        if (seek)
        {
            ReplayingHistory = true;
            Reset();
            onReset?.Invoke();
            double begin = Math.Min(0, scheduled.FirstOrDefault()?.Start ?? 0);
            for (double replay = begin; replay < timeMs; replay += 1000d / 60)
            {
                double dt = Step(replay, null, resolvedRoom, skipScheduledMod, resolveCondition, reportWarning);
                onAfterStep?.Invoke(replay, dt);
                PreviousStepMs = replay;
            }
        }
        if (seek || timeMs != PreviousTimeMs)
        {
            double dt = Step(timeMs, seek ? null : frameDeltaMs, resolvedRoom, skipScheduledMod, resolveCondition, reportWarning);
            onAfterStep?.Invoke(timeMs, dt);
            PreviousStepMs = timeMs;
        }
        PreviousTimeMs = timeMs;
        ReplayingHistory = false;
    }

    double Step(
        double timeMs,
        double? frameDeltaMs,
        string resolvedRoom,
        Func<string, bool>? skipScheduledMod,
        Func<string, bool?>? resolveCondition,
        Action<string>? reportWarning)
    {
        Bursts.Clear();
        double dt = frameDeltaMs is { } supplied
            ? Math.Max(0, supplied) / 1000
            : double.IsFinite(stepTime) ? Math.Max(0, timeMs - stepTime) / 1000 : 0;
        stepTime = timeMs;
        foreach (string name in (definition?.RoomLayers ?? []).Select(static r => r.FrameSpeedMod).OfType<string>().Distinct())
            animationFrames[name] = animationFrames.GetValueOrDefault(name) + dt * Value(name);

        frameNumber++;
        double beat = BeatAt(timeMs);
        double bpmAtTime = effectBpm.Count > 0 ? effectBpm[0].Bpm : 120;
        foreach (var part in effectBpm)
        {
            if (part.Time > timeMs - effectOffset) break;
            bpmAtTime = part.Bpm;
        }
        Set("source_bps", bpmAtTime / 60);

        while (cursor < scheduled.Length && scheduled[cursor].Start <= timeMs)
        {
            var scheduledTween = scheduled[cursor++];
            if (skipScheduledMod?.Invoke(scheduledTween.Name) == true) continue;
            if (definition?.SourceNoOps.ContainsKey(scheduledTween.Name) == true) continue;
            if (scheduledTween.Name == ChartModNames.ResetScrollSpeed)
            {
                Set("scrollspeed", scrollSpeed);
                continue;
            }
            if (definition?.Signals.TryGetValue(scheduledTween.Name, out var route) == true)
            {
                if (route.MinimumExclusive is { } min && scheduledTween.Source.To <= min) continue;
                if (route.Operation == "random-write" && route.Target is { } target)
                {
                    Set(target, Math.Floor(ParticleMotion.Hash(unchecked((uint)scheduledTween.Source.Index * route.SeedMultiplier + route.SeedOffset)) * route.RandomScale));
                }
                else
                {
                    Events.Add(new(route.Signal, scheduledTween.Start, scheduledTween.Duration,
                        scheduledTween.Source.From, scheduledTween.Source.To, scheduledTween.Source.EaseId, scheduledTween.Source.Index) {EmissionIndex=Events.Count});
                }
                continue;
            }
            // Sequence roles are callbacks even in raw profiles without a duplicate CallbackMods list.
            var count = NativeSequenceEmitter.SlashCount(definition?.Sequence, scheduledTween.Name, scheduledTween.Duration);
            if (count.HasValue || definition?.CallbackMods.Contains(scheduledTween.Name) == true)
            {
                if (count > 4096) { reportWarning?.Invoke("Sequence slash callback exceeds 4096 instances; skipped."); continue; }
                Events.Add(new(scheduledTween.Name, scheduledTween.Start, scheduledTween.Duration,
                    scheduledTween.Source.From, count ?? scheduledTween.Source.To, scheduledTween.Source.EaseId, scheduledTween.Source.Index){EmissionIndex=Events.Count});
            }
            else
            {
                active.Add(scheduledTween);
            }
        }

        // 与原版逐帧执行顺序保持一致：per-frame callback 先于本帧 active tweens。
        if (definition != null)
        {
            foreach (var callback in callbacks)
            {
                if (beat <= callback.BeginBeat || beat >= callback.EndBeat) continue;
                if (definition.FunctionPrograms.TryGetValue(callback.Name, out var program))
                {
                    NativeKernelEvaluator.ExecuteStepped(
                        program,
                        beat,
                        proxies.Length,
                        (mod, p) => Value(mod, p),
                        (p, mod, val) => Set(mod, val, p),
                        (mod, val) => Set(mod, val),
                        ref toggleX);
                }
                if (definition.PerFrameBindings.TryGetValue(callback.Name, out var bindings))
                    foreach (var pair in bindings) Set(pair.Key, Scalar(pair.Value, timeMs, beat));
            }
        }

        for (int i = 0; i < active.Count;)
        {
            var t = active[i];
            bool ended = timeMs >= t.Start + t.Duration;
            if (!t.Began)
            {
                t.Began = true;
                t.From = t.Source.From == 573613 ? Value(t.Name, t.Source.Proxy) : t.Source.From;
            }
            if (t.Name == "freeze")
                Set("freeze", ModSegment.FreezeValue(t.Start, ended ? t.Source.To : t.Source.From));
            else
                Set(t.Name, ModSegment.SampleBinary(timeMs, t.Start, t.Duration, t.From, t.Source.To, t.Source.EaseId), t.Source.Proxy);
            if (ended) active.RemoveAt(i);
            else i++;
        }

        if (definition != null)
        {
            foreach (var binding in definition.ValueBindings) Set(binding.Key, Scalar(binding.Value, timeMs, beat));
            foreach (var alias in definition.ModAliases) Set(alias.Key, Value(alias.Value));
        }

        ApplySequenceWrites(timeMs, resolveCondition, reportWarning);
        ApplyCallbackFades(timeMs, resolvedRoom);

        int BurstCount(string name)
        {
            double amount = Value(name);
            return amount > 0 ? (int)Math.Min(int.MaxValue, Math.Ceiling(amount)) : 0;
        }
        int left = BurstCount("pburstleft"), right = BurstCount("pburstright");
        if (left > 0 || right > 0)
            Bursts.Add(new(++burstSequence, timeMs, left, right, (float)Value("pburstspeed", fallback: 1)));
        Set("pburstleft", 0);
        Set("pburstright", 0);
        return dt;
    }

    void ApplySequenceWrites(double timeMs, Func<string, bool?>? resolveCondition, Action<string>? reportWarning)
    {
        if (definition?.Sequence is not { } sequence) return;
        foreach (var write in sequence.ModWrites)
        {
            double start = CueTime(write.Time, write.Trigger);
            if (start > timeMs) continue;
            if (write.Condition is { } condition)
            {
                bool invert = condition.StartsWith('!');
                string key = invert ? condition[1..] : condition;
                bool? answer = resolveCondition?.Invoke(key);
                if (answer == null)
                {
                    reportWarning?.Invoke("condition:" + condition);
                    continue;
                }
                if (answer.Value == invert) continue;
            }
            if (scheduled.Any(t => t.Name == write.Mod && t.Start <= timeMs && (t.Start >= start || t.Start + t.Duration > start))) continue;
            Set(write.Mod, write.Value);
        }
    }

    void ApplyCallbackFades(double nowMs, string resolvedRoom)
    {
        foreach (var item in definition?.CallbackFades ?? [])
        {
            var fade = item.Value;
            if (fade.RequireResourcePack || fade.RequireResourceRoom is { } room && resolvedRoom != room) continue;
            double first = double.PositiveInfinity, latest = double.PositiveInfinity;
            foreach (var ev in Events)
            {
                if (ev.Name != fade.Callback) continue;
                double time = ev.TimeMs / 1000d;
                if (double.IsPositiveInfinity(first)) first = latest = time;
                if (time <= nowMs / 1000d && time < first + fade.Duration) latest = time;
            }
            var sample = CallbackFade.Evaluate(nowMs / 1000d, first, latest, fade.Duration, fade.RestartUntilInitialCompletion);
            if (!sample.Completed || !scheduled.Any(t => t.Name == item.Key && sample.YieldsTo(nowMs / 1000d, t.Start / 1000d, t.Duration / 1000d)))
                Set(item.Key, fade.From + (fade.To - fade.From) * Easings.EvalOrLinear(fade.Ease, sample.Progress));
        }
    }
}
