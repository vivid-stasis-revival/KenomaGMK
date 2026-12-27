using System.Numerics;
using System.Text.RegularExpressions;
using KenomaGMK.Core;
using KenomaGMK.Native;
using KenomaGMK.Runtime.Definitions;
using KenomaGMK.Runtime.Events;
using KenomaGMK.Runtime.Effects;
using KenomaGMK.Runtime.Mpf;
using KenomaGMK.Runtime.Particles;
using KenomaGMK.Runtime.Profiles;

namespace KenomaGMK.Runtime.Timeline;

/// <summary>可接入完整 GimmickTimeline 的原生轨道批量求值运行时接口。</summary>
public interface ITimelineNativeRuntime
{
    void PrepareFrame(double time);
    bool TryGet(string name, int proxy, double time, out double value);
}

/// <summary>
/// 统一的自制及原版谱面演出时间轴：合并轨道编译、逐帧程序、MPF 离线采样、回调淡入、序列写入、粒子模拟与谱面诊断。
/// 构建后对查询只读；预览、任意倒拖与并发导出共享同一确定性结果。
/// </summary>
public sealed partial class GimmickTimeline
{
    sealed record FrameBinding(double StartBeat, double EndBeat, GimmickScalar Value);

    public sealed class Options
    {
        public double Duration { get; init; }
        public VsvScroll? ScrollWarp { get; init; }
        public double BaseBpm { get; init; } = 120;
        public double OffsetMs { get; init; }
        public double ScrollSpeed { get; init; } = 3;
        public string Difficulty { get; init; } = "";
        public Func<string, bool, bool>? Config { get; init; }
        public MpfSourceCatalog.Result? MpfSources { get; init; }
        public NativeGimmickProfile? Native { get; init; }
        public GameFxProfile? Fx { get; init; }
        public bool HasNoiseTexture { get; init; }
        public ChartEngineMode NativeMode { get; init; } = ChartEngineMode.Auto;
        public Action<string>? NativeDiagnostic { get; init; }
        public Func<GimmickTimeline, ITimelineNativeRuntime?>? NativeTrackFactory { get; init; }
    }

    readonly Dictionary<string, List<FrameBinding>> frameBindings = new(StringComparer.Ordinal);
    readonly Dictionary<string, List<double>> callbackTimes = new(StringComparer.Ordinal);
    readonly List<Vector2> particleOffsets = [];
    Chart chart;
    NativeFunctionTimeline? nativeFunctions;
    MpfOfflineTimeline? mpfScripts;
    bool liveScroll;

    public Dictionary<(string Name, int Proxy), CustomTimeline.Track> Tracks { get; private set; } = [];
    public List<CustomTimeline.Callback> Callbacks { get; } = [];
    public List<CustomTimeline.SlashSpan> SlashSpans { get; } = [];
    public List<CustomTimeline.LoreleiSlash> LoreleiSlashes { get; } = [];
    public List<CustomTimeline.Firework> Fireworks { get; } = [];
    public List<(double Time, int Scale)> Resolutions { get; } = [];
    public List<CustomTimeline.Ignored> SourceNoOps { get; } = [];
    public List<DustParticle> Particles { get; } = [];
    public List<DustParticle> ObjectParticles { get; } = [];
    public BpmMap Bpm { get; }
    public ChartPlaybackMap MusicPlayback { get; }
    public NativeGimmickProfile? Native { get; private set; }
    public string Difficulty { get; }
    public double Scroll { get; private set; }
    public double End { get; private set; }
    public bool IsCustomGimmick => chart.ObjectName == "obj_custom_gimmick";
    public VsvScroll? ScrollWarp { get; }
    public bool DegreeProxyTilt { get; }
    public bool PixelizedCustomShader { get; }
    public double SlashLookback { get; }
    public double SideSlashLookback { get; }

    // Include overshoot of Back / Elastic easing; sample the exact value at each birth.
    double CloseTimeWindow(string name)
    {
        if (!IsCustomGimmick || !Tracks.TryGetValue((name, -1), out var track)) return 1;
        double limit = 1;
        foreach (var s in track)
            limit = Math.Max(limit, Math.Max(s.From,s.To) + Math.Abs(s.From-s.To));
        return limit;
    }
    public bool CustomSkinChangeEnabled { get; }
    public bool HasMpfProxyWrites => mpfScripts?.HasProxyWrites == true;
    public ITimelineNativeRuntime? NativeTracks { get; private set; }

    public GimmickTimeline(Chart c, Options options)
    {
        if (options.Native != null) c = options.Native.PlaybackChart(c);
        chart = c;
        ScrollWarp = IsCustomGimmick ? options.ScrollWarp : null;
        Func<string, bool, bool> config = options.Config ?? (static (_, fallback) => fallback);
        DegreeProxyTilt = IsCustomGimmick && config("NEW_PRTRX_CALCULATION", false);
        PixelizedCustomShader = IsCustomGimmick && config("PIXELIZED_CUSTOM_SHADER", false);
        CustomSkinChangeEnabled = IsCustomGimmick && config("ENABLE_SKIN_CHANGE", false);
        Scroll = options.ScrollSpeed;
        Native = options.Native;
        Difficulty = options.Difficulty.ToUpperInvariant();
        Bpm = new(c, options.BaseBpm, Native?.Data?.OffsetOverrideMs ?? options.OffsetMs, Native?.Data?.FixedBpm, Native?.Data?.BpmOverride);
        MusicPlayback = new(c, Bpm, config("ENABLE_MUSIC_CONTROL", true));
        End = options.Duration;
        if (Native?.Data?.Sequence is { AutomaticTriggers.Count: > 0 } automaticSequence)
            foreach (var window in automaticSequence.StoryWindows.Where(w => automaticSequence.AutomaticTriggers.ContainsKey(w.Trigger)))
                End = Math.Max(End, window.Destroy ?? (window.Clear is { } clear ? clear + window.ExitSeconds : window.Start));

        double end = End;
        TimelineCompiler.Compile(c.Mods, Bpm, c.Proxies, Scroll, IsCustomGimmick, Native, Native?.Data, config,
            c.Diagnostics.Add, Tracks, Callbacks, SlashSpans, LoreleiSlashes, Fireworks, Resolutions, SourceNoOps, ref end);
        End = end;
        SlashLookback = CloseTimeWindow("slash_anycol_close_time");
        SideSlashLookback = CloseTimeWindow("lr_slash_close_time");

        var ignoredEvents = SourceNoOps.Select(n => (n.Line, n.Name)).ToHashSet();
        var scopedNames = SourceNoOps.Where(n => n.Name != "fx_colorise").Select(n => n.Name).Distinct().ToArray();
        if (scopedNames.Length > 0)
            c.Diagnostics.Add(new("compatibility/scope", 0,
                "Original game skips these controls for this object/configuration: " + string.Join(", ", scopedNames) + ". See sourceNoOps in the report for source evidence."));
        if (c.Mods.Any(e => e.Name == "drawdist"))
            c.Diagnostics.Add(new("renderer", 0, "drawdist: evaluated onto its track, but the original build's live note "
                + "renderer never reads it (only the retired obj_noteNormal pooling path does), so it has no visible effect here either."));
        foreach (var group in c.Mods.Where(e => !e.Name.StartsWith('!') && !ignoredEvents.Contains((e.SourceLine, e.Name))
            && !(IsCustomGimmick && e.Name == "fx_colorise") && !ChartModNames.Supported.Contains(e.Name) && Native?.Supports(e.Name) != true
            && !VspImages.TryMod(e.Name, out _, out _) && !TextCues.TryMod(e.Name, out _, out _))
            .GroupBy(e => Regex.Replace(e.Name, @"\d+$", "*")))
        {
            c.Diagnostics.Add(new("renderer", 0,
                $"Unsupported mod: {group.Key} ({group.Count()} events, {group.Select(e => e.Name).Distinct().Count()} names retained)."));
        }
        var missingImages = c.Mods.Select(e => VspImages.TryMod(e.Name, out _, out var id) ? id : null).OfType<string>().Distinct()
            .Where(id => !c.ImageNames.Contains(id)).ToArray();
        if (missingImages.Length > 0)
            c.Diagnostics.Add(new("images", 0,
                $"{missingImages.Length} undeclared image IDs; load matching .vsp and image assets. First: {string.Join(", ", missingImages.Take(8))}"));
        var missingTexts = c.Mods.Where(e => TextCues.TryMod(e.Name, out var kind, out var id) && !c.TextNames.Contains(id)
            && !(kind is "textX" or "textY" && id.EndsWith('b') && c.TextNames.Contains(id[..^1]))).Select(e => e.Name).Distinct().ToArray();
        if (missingTexts.Length > 0)
            c.Diagnostics.Add(new("text", 0, $"Text tracks without matching text files: {string.Join(", ", missingTexts.Take(8))}"));

        if (options.MpfSources is { } mpfSources)
        {
            mpfScripts = MpfOfflineTimeline.Load(new MpfOfflineTimeline.Environment
            {
                Chart = c,
                Bpm = Bpm,
                CustomSkinChangeEnabled = CustomSkinChangeEnabled,
                TimelineEnd = End,
                NoteValue = new ScoreState(c, Bpm).NoteValue,
                Sources = mpfSources,
                IsNativeBound = name => Native?.Data?.PerFrameBindings.ContainsKey(name) == true
                    || NativeFunctionTimeline.Supports(Native?.Data, name),
                NativeRawValue = (name, proxy, t) => NativeRawValue(name, t, proxy),
                NativeTrackWriteTime = NativeTrackWriteTime,
                NativeTrackStartTime = NativeTrackStartTime,
                SongSpeedAt = t => MusicPlayback.RateAt(t)
            });
            if (mpfScripts != null) End = Math.Max(End, mpfScripts.End);
        }

        foreach (var f in c.PerFrame)
        {
            if (Native?.Data?.PerFrameBindings.ContainsKey(f.Function) != true && !NativeFunctionTimeline.Supports(Native?.Data, f.Function)
                && mpfScripts?.Supports(f.Function) != true)
            {
                c.Diagnostics.Add(new("renderer", 0, $"Unsupported per-frame function: {f.Function}"));
            }
        }
        if (Native?.CompleteObject != true && c.ObjectName is not ("obj_base_gimmick" or "obj_custom_gimmick"))
            c.Diagnostics.Add(new("renderer", 0, $"{c.ObjectName}: partial native object renderer; some game-specific effects remain unimplemented."));

        bool screenGlow = Tracks.Where(k => k.Key.Name == "fx_glow").SelectMany(k => k.Value)
            .Any(s => s.Data.To > 0 || s.Duration > 0 && s.Data.From > 0);
        if (!options.HasNoiseTexture && Native?.Supports("uhnoise") != true && c.Mods.Any(e => e.Name == "uhnoise" && (e.To != 0 || e.From != 0)))
            c.Diagnostics.Add(new("renderer", 0,
                "Horizontal noise uses the custom shader with deterministic substitute noise; exact original texture is unavailable."));
        if (options.Fx?.Find("FX_underwater") == null && Tracks.Where(k => k.Key.Name == "fx_underwater").SelectMany(k => k.Value)
            .Any(s => s.Data.To != 0 || s.Duration > 0 && s.Data.From != 0))
            c.Diagnostics.Add(new("renderer", 0,
                "Underwater uses the original filter and noise texture with fallback layer settings; exact FX_underwater room settings are unavailable. An external profile can now supply this layer."));
        foreach (var group in c.Mods.Where(e => e.Name is "video" or "cover1" or "cover2" or "cover3" or "spinradius" or "spiny" or "spinx").GroupBy(e => e.Name))
        {
            if (Native?.Supports(group.Key) != true && !(IsCustomGimmick && group.Key is "cover1" or "cover2" or "cover3") && group.Any(e => e.To != 0))
                c.Diagnostics.Add(new("renderer", 0, $"{group.Key}: value evaluated, drawing behavior not implemented in v0.1.0."));
        }

        IndexObjectBehavior();
        bool ambientParticles = c.ObjectName is "obj_base_gimmick" or "obj_custom_gimmick" || Native?.Data?.AmbientParticles == true;
        bool hasSideBursts = c.Mods.Any(e => e.Name is "pburstleft" or "pburstright");
        if (ambientParticles || hasSideBursts || c.Mods.Any(e => e.Name is "particlexpower" or "particleypower"))
        {
            BuildCustomParticles(Math.Min(End, 3600), emit: ambientParticles);
            if (IsCustomGimmick) BuildBursts(Math.Min(End, 3600));
            if (hasSideBursts) BuildSideBursts(Math.Min(End, 3600));
            AmbientParticleBuilder.OrderByBirth(Particles);
        }
        if (screenGlow && options.Fx?.Find("FX_glow") == null)
            c.Diagnostics.Add(new("renderer", 0, "Scene glow requires the original FX_glow layer settings; the missing layer is not rendered."));
        // cc.Step guards the particle setting with layer_exists("glow"). These
        // rooms have a foreground glow only, not a missing particle pass.
        bool roomWithoutParticleGlow = options.Fx?.Room is "scene_gameplay_firstbreath" or "scene_gameplay_lastwish";
        if (!roomWithoutParticleGlow && (ambientParticles || hasSideBursts || c.Mods.Any(e => e.Name == "fx_particleglow"))
            && options.Fx?.Find("glow") == null)
            c.Diagnostics.Add(new("renderer", 0, "Background particle glow requires the original glow layer settings; the missing layer is not rendered."));
        if (Native?.Data?.ParticleEmitter is { } emitter && Native.Sprites.ContainsKey(emitter.Sprite))
            BuildObjectParticles(Math.Min(End, 3600), emitter);
        BuildLegacyUiTransitions();
        NativeTracks = options.NativeTrackFactory != null
            ? options.NativeTrackFactory(this)
            : NativeTrackRuntime.TryCreate(Tracks, Initial, options.NativeMode, options.NativeDiagnostic);
    }

    /// <summary>只更新流速轨道的默认值和继承端点，不重载歌曲、音频或粒子。</summary>
    public void SetScrollSpeed(double speed)
    {
        if (!double.IsFinite(speed) || speed <= 0 || speed > 50)
            throw new ArgumentOutOfRangeException(nameof(speed));
        if (Scroll == speed) return;
        Scroll = speed;
        liveScroll = true;
        foreach (var key in Tracks.Keys.Where(key => key.Name == "scrollspeed").ToArray())
        {
            var updated = new CustomTimeline.Track(Initial(key.Name, key.Proxy));
            foreach (var segment in Tracks[key])
            {
                double atStart = Evaluate(updated, segment.Time, updated.InitialValue);
                var mod = segment.Source;
                if (mod?.Name == ChartModNames.ResetScrollSpeed)
                {
                    updated.Add(segment with { Data = new(segment.Time, 0, speed, speed, "linear") });
                    continue;
                }
                double from = mod?.From == 573613 ? atStart : segment.Data.From;
                double to = mod?.To == 573613 ? atStart : segment.Data.To;
                updated.Add(new(new(segment.Time, segment.Duration, from, to, segment.Data.Ease), segment.SourceIndex, mod));
            }
            Tracks[key] = updated;
        }
    }

    public GimmickTimeline ForkForRender(Chart owner, NativeGimmickProfile? profile)
    {
        var copy = (GimmickTimeline)MemberwiseClone();
        copy.chart = profile?.PlaybackChart(owner) ?? owner;
        copy.Native = profile;
        copy.sequenceTriggers = null;
        copy.Tracks = Tracks.ToDictionary(pair => pair.Key, pair =>
        {
            var t = new CustomTimeline.Track(pair.Value.InitialValue);
            t.AddRange(pair.Value);
            return t;
        });
        copy.nativeFunctions = nativeFunctions?.ForkForRender(copy);
        copy.mpfScripts = mpfScripts?.Fork(copy.NativeTrackWriteTime, copy.NativeTrackStartTime);
        return copy;
    }

    public void PrepareFrame(double time)
    {
        NativeTracks?.PrepareFrame(time);
        KenomaGMK.Graphics.Scene.RenderPipeline.PrepareFeedbackOpacity(FeedbackOpacity(time));
    }

    public double FixedHudOpacity(double time) => Math.Clamp(Get("uialpha", time), 0, 1);

    public double FeedbackOpacity(double time)
    {
        var (enabled, intro) = RoomEffectEvaluator.FeedbackFade(Native?.Data, Native?.ResourceRoom,
            Native?.ResourcePackLoaded == true);
        if (!enabled) return 1;
        if (intro != null && callbackTimes.TryGetValue(intro.Callback, out var cues) &&
            cues.Count > 0 && time >= cues[0] + intro.Duration) return 1;
        return FixedHudOpacity(time);
    }

    bool TryNativeBase(string name, double time, int proxy, out double value)
    {
        value = 0;
        if (liveScroll && name == "scrollspeed") return false;
        if (NativeTracks == null) return false;
        if (proxy == -1 && Native?.Data is { } definition &&
            (definition.ModAliases.ContainsKey(name) || frameBindings.ContainsKey(name) || definition.CallbackFades.ContainsKey(name)))
            return false;
        return NativeTracks.TryGet(name, proxy, time, out value);
    }

    public double Initial(string name, int proxy) =>
        ModDefaults.Initial(name, proxy, Scroll, IsCustomGimmick, Native?.Data?.Defaults);

    /// <summary>旧版 HUD、轨道与命中反馈，不切换音符或背景粒子。</summary>
    public bool LegacyUiAt(double time) => IsCustomGimmick && Get("uimode", time) >= .5;

    /// <summary>旧版背景粒子独立于 HUD 和音符皮肤。</summary>
    public bool LegacyParticlesAt(double time) => IsCustomGimmick && Get("bgparticles200", time) >= .5;

    /// <summary>CGM 的实际皮肤由回调写入；MPF 直接修改同名变量不替换精灵表。</summary>
    public int CustomSkinAt(double time) => !CustomSkinChangeEnabled ? 0 :
        mpfScripts?.SkinAt(time) ?? (int)NativeRawValue("changeskin", time);

    string ResolveNativeMod(string name)
    {
        for (int depth = 0; depth < 128 && Native?.Data?.ModAliases.TryGetValue(name, out var alias) == true; depth++) name = alias;
        return name;
    }

    public double NativeRawValue(string name, double time, int proxy = -1) =>
        Tracks.TryGetValue((ResolveNativeMod(name), proxy), out var list) ? Evaluate(list, time, list.InitialValue) : Initial(name, proxy);

    public double NativeTrackStartTime(string name, int proxy, double time)
    {
        if (!Tracks.TryGetValue((ResolveNativeMod(name), proxy), out var list)) return double.NegativeInfinity;
        int index = SortedSearch.UpperBound(list, time, static x => x.Time) - 1;
        return index < 0 ? double.NegativeInfinity : list[index].Time;
    }

    public double NativeTrackWriteTime(string name, int proxy, double time)
    {
        if (!Tracks.TryGetValue((ResolveNativeMod(name), proxy), out var list)) return double.NegativeInfinity;
        int index = SortedSearch.UpperBound(list, time, static x => x.Time) - 1;
        if (index < 0) return double.NegativeInfinity;
        var item = list[index];
        double end = Math.Max(item.Time, item.Time + item.Duration);
        return Math.Min(time, Math.Ceiling(end * 60 - 1e-8) / 60);
    }

    public double EvaluateScalar(GimmickScalar scalar, double time)
    {
        double seconds = time + scalar.TimeOffset;
        return scalar.Evaluate(time, Bpm.Beat(seconds), name => Get(name, seconds), Difficulty,
            (name, component) => Native?.ParameterNumber(name, component)
                ?? throw new InvalidDataException("No resource parameters are loaded."));
    }

    public double EvaluateDrawing(GimmickDrawing drawing, string property, double age, double time) =>
        drawing.Bindings.TryGetValue(property, out var scalar) ? EvaluateScalar(scalar, time) : drawing.Value(property, age);

    public double Get(string name, double t, int proxy = -1)
    {
        if (proxy == -1 && TrySequenceWrite(name, t, out double sourceWrite)) return ModDefaults.VisibleValue(name, sourceWrite);
        if (proxy == -1 && Native?.Data?.ValueBindings.TryGetValue(name, out var forced) == true)
            return ModDefaults.VisibleValue(name, EvaluateScalar(forced, t));
        if (mpfScripts?.TryValue(name, t, proxy, out double scriptValue) == true)
            return ModDefaults.VisibleValue(name, scriptValue);
        if (nativeFunctions?.TryValue(name, t, proxy, out double programValue) == true)
            return ModDefaults.VisibleValue(name, programValue);
        if (TryNativeBase(name, t, proxy, out double nativeValue))
            return ModDefaults.VisibleValue(name, nativeValue);
        double initial = Initial(name, proxy);
        var key = (name, proxy);
        var v = Tracks.TryGetValue(key, out var list) ? Evaluate(list, t, initial) : initial;
        if (proxy == -1 && Native?.Data is { } definition)
        {
            if (definition.ModAliases.TryGetValue(name, out var alias)) return ModDefaults.VisibleValue(name, Get(alias, t));
            if (frameBindings.TryGetValue(name, out var bindings))
            {
                double beat = Bpm.Beat(t);
                foreach (var binding in bindings)
                    if (beat > binding.StartBeat && beat < binding.EndBeat)
                        return ModDefaults.VisibleValue(name, EvaluateScalar(binding.Value, t));
            }
            if (definition.CallbackFades.TryGetValue(name, out var fade) && (!fade.RequireResourcePack || Native.ResourcePackLoaded)
                && (fade.RequireResourceRoom == null || Native.ResourceRoom == fade.RequireResourceRoom))
            {
                callbackTimes.TryGetValue(fade.Callback, out var times);
                var sample = CallbackFade.Evaluate(t, times, fade.Duration, fade.RestartUntilInitialCompletion);
                if (!sample.Completed || list == null || !list.Any(segment => sample.YieldsTo(t, segment.Time, segment.Duration)))
                    return ModDefaults.VisibleValue(name, fade.From + (fade.To - fade.From) * Easings.Eval(fade.Ease, sample.Progress));
            }
        }
        return ModDefaults.VisibleValue(name, v);
    }

    bool TrySequenceWrite(string name, double time, out double value)
    {
        value = 0;
        if (Native?.Data?.Sequence is not { ModWrites.Count: > 0 } sequence) return false;
        double last = double.NegativeInfinity;
        foreach (var write in sequence.ModWrites)
        {
            if (write.Mod != name) continue;
            double trigger = SequenceTriggerTime(write.Trigger);
            double at = Math.Max(write.Time, trigger);
            if (at <= time && at >= last) { last = at; value = write.Value; }
        }
        return last > double.NegativeInfinity && last >= NativeTrackWriteTime(name, -1, time);
    }

    /// <summary>按当前对象的轨道编译规则返回事件起点（秒）与起拍 BPM。</summary>
    public (double Time, double Bpm) ModTimingAtBeat(double beat) =>
        TimelineCompiler.ModTimingAtBeat(Bpm, Native?.Data, beat);

    // Use the effective playback chart, not the editor source or an unpatched replay chart.
    // Delay applies to authored mod events only. Automatic dialogue is on the song clock.
    IReadOnlyDictionary<string,double>? sequenceTriggers;
    public IReadOnlyDictionary<string,double> AuthoredTriggersMs => sequenceTriggers ??= CollectSequenceTriggers();

    IReadOnlyDictionary<string,double> CollectSequenceTriggers()
    {
        var times = new Dictionary<string,double>(StringComparer.Ordinal);
        foreach (var mod in chart.Mods)
            times[mod.Name] = Math.Min(times.GetValueOrDefault(mod.Name,double.PositiveInfinity),
                ModTimingAtBeat(mod.Beat).Time * 1000);
        return times;
    }

    public double AuthoredTriggerMs(string? trigger, double delayMs = 0) =>
        string.IsNullOrEmpty(trigger) ? double.PositiveInfinity :
            AuthoredTriggersMs.GetValueOrDefault(trigger,double.PositiveInfinity) + delayMs;

    public double SequenceTriggerMs(string? trigger, double delayMs = 0)
    {
        if (string.IsNullOrEmpty(trigger)) return 0;
        double automatic = Native?.Data?.Sequence?.AutomaticTriggers.GetValueOrDefault(trigger,double.PositiveInfinity)
            ?? double.PositiveInfinity;
        return Math.Min(automatic*1000,AuthoredTriggerMs(trigger,delayMs));
    }

    public double SequenceTriggerTime(string trigger) => SequenceTriggerMs(trigger)/1000;

    public int CustomResolutionAt(double time,int normalWidth) => TimelineCompiler.ResolutionAt(Resolutions,time,End,normalWidth);

    public double CustomFireworkColor(double time, bool burst) =>
        CustomTimeline.SwapColor(Get(burst ? "scfw_burst_col" : "scfw_star_col", time));

    public Vector2 ParticleOffset(double time)
    {
        if (particleOffsets.Count == 0) return default;
        double frame = Math.Clamp(time * 60, 0, particleOffsets.Count - 1);
        int i = (int)frame;
        return Vector2.Lerp(particleOffsets[i], particleOffsets[Math.Min(i + 1, particleOffsets.Count - 1)], (float)(frame - i));
    }

    static readonly string[] LaneXOffsetNames =
    [
        "xoffsetind0", "xoffsetind1", "xoffsetind2", "xoffsetind3",
        "xoffsetind4", "xoffsetind5", "xoffsetind6", "xoffsetind7"
    ];

    public static float Hash(uint n) => ParticleMotion.Hash(n);
    public static int DiamondFrame(float random) => AmbientParticleBuilder.DiamondFrame(random);
    public double NoteX(double time, int lane, double distance)
    {
        string laneKey = (uint)lane < (uint)LaneXOffsetNames.Length ? LaneXOffsetNames[lane] : "xoffsetind" + lane;
        double extra = IsCustomGimmick ? Get("xoffsetb",time) + Get("xoffsetindb"+lane,time) : 0;
        return NoteMovement.XFromValues(Bpm.Beat(time), distance, Get("xoffset", time) + Get(laneKey, time) + extra, Get("beat", time));
    }
    public double NoteY(double time, int lane, double distance)
    {
        if (!IsCustomGimmick) return NoteMovement.Y((n,s) => Get(n,s),Bpm,time,lane,distance);
        double M(string name) => Get(name,time);
        double offset = M("yoffset")+M("yoffsetb")+M("yoffsetind"+lane)+M("yoffsetindb"+lane);
        double now = M("freeze");
        if (now == 0) now=time*1000;
        double exact = ScrollWarp == null ? distance-offset : distance+now-ScrollWarp.At(now+offset);
        double scroll = NoteMovement.ScrollMultiplier(M("scrollspeed"),M("scrollind"+lane),M("velocity"));
        if (exact > M("drawuntil")) return scroll >= 0 ? -2147483647 : 2147483647;
        return NoteMovement.YFromScroll(exact,0,M("driven"),Bpm.BpmAtBeat(Bpm.Beat(time))/60,scroll,M("wave"))
            + NoteMovement.CustomBoost(exact,M("boost_time")+M("boost_timeind"+lane),
                M("boost_distance")==0 ? 0 : M("boost_distance")+M("boost_distanceind"+lane));
    }

    public static double Evaluate(IReadOnlyList<CustomTimeline.Segment> list, double t, double initial) =>
        ModSegment.Sample(list, t, initial, static s => s.Time, static s => s.Data);

    void IndexObjectBehavior()
    {
        foreach (var callback in Callbacks)
        {
            if (!callbackTimes.TryGetValue(callback.Name, out var times)) callbackTimes[callback.Name] = times = [];
            times.Add(callback.Time);
        }
        if (Native?.Data is not { } definition) return;
        nativeFunctions = new NativeFunctionTimeline(this, chart, definition);
        foreach (var function in chart.PerFrame)
        {
            if (!definition.PerFrameBindings.TryGetValue(function.Function, out var outputs)) continue;
            foreach (var (name, scalar) in outputs)
            {
                if (!frameBindings.TryGetValue(name, out var bindings)) frameBindings[name] = bindings = [];
                bindings.Add(new(function.StartBeat, function.EndBeat, scalar));
            }
        }
    }

    void BuildCustomParticles(double duration, bool emit) =>
        AmbientParticleBuilder.BuildCustomParticles(chart, Native, duration, emit, (n, t) => Get(n, t), particleOffsets, Particles);

    void BuildBursts(double duration) =>
        AmbientParticleBuilder.BuildBursts(chart, Bpm, duration, (n, t) => Get(n, t), Particles);

    void BuildSideBursts(double duration) =>
        AmbientParticleBuilder.BuildSideBursts(chart, Bpm, duration, (n, t) => Get(n, t), ParticleOffset, Particles);

    void BuildObjectParticles(double duration, GimmickParticleEmitter emitter) =>
        AmbientParticleBuilder.BuildObjectParticles(chart, Native!, duration, emitter, (n, t) => Get(n, t), ObjectParticles);
}
