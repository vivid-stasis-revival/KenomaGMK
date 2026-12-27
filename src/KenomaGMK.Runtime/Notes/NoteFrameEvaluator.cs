using KenomaGMK.Core;
using KenomaGMK.Graphics.Notes;
using KenomaGMK.Native;
using KenomaGMK.Runtime.Behaviors;
using KenomaGMK.Runtime.Definitions;
using KenomaGMK.Runtime.Skins;
using KenomaGMK.Runtime.Timeline;

namespace KenomaGMK.Runtime.Notes;

/// <summary>单帧音符渲染共享状态：封装时间轴滚动/冻结/对齐/旋转/透明/换肤及 Driven 判定线决策。</summary>
public readonly record struct NoteFrameState(
    double Time,
    double VisualTime,
    double FreezeMs,
    double ScrollTime,
    double DrawUntilMs,
    double Beat,
    double BeatsPerSecond,
    double Alignment,
    double ScrollSpeed,
    double Velocity,
    double Driven,
    double Wave,
    double BoostTime,
    double BoostDistance,
    double XOffset,
    double YOffset,
    double BeatMotion,
    double NoteRotation,
    double NoteAlpha,
    bool Custom,
    MotionParameters MotionParameters,
    int CustomSkinIndex,
    string? NativeSkinName,
    bool HideTimingBumpers,
    double DrivenTargetY)
{
    public VsvScroll? Warp { get; init; }
    public double DrawStopMs { get; init; } = -double.MaxValue;
}

/// <summary>单次音符通道（pressedHolds 或普通音符）的候选时间轴查询窗口。</summary>
public readonly record struct NoteCandidateWindow(double FromSeconds, double ToSeconds, bool UsePreviewSpans);

/// <summary>候选音符的筛选结论。</summary>
public enum NoteCandidateDecision : byte
{
    Skip = 0,
    StopScan = 1,
    Include = 2
}

/// <summary>
/// 统一音符渲染帧求值、候选时间窗口与可见性筛选、越界轨道回退输入、
/// Timing Bumper/换肤策略及单音符绘制命令生成。
/// 标准轨道复用调用方缓冲区；越界轨道按原逻辑构造变量名。
/// </summary>
public static class NoteFrameEvaluator
{
    static readonly string[] ScrollIndNames =
    [
        "scrollind0", "scrollind1", "scrollind2", "scrollind3",
        "scrollind4", "scrollind5", "scrollind6", "scrollind7"
    ];
    static readonly string[] NoteAlpIndNames =
    [
        "notealpind0", "notealpind1", "notealpind2", "notealpind3",
        "notealpind4", "notealpind5", "notealpind6", "notealpind7"
    ];
    static readonly string[] XOffsetIndNames =
    [
        "xoffsetind0", "xoffsetind1", "xoffsetind2", "xoffsetind3",
        "xoffsetind4", "xoffsetind5", "xoffsetind6", "xoffsetind7"
    ];
    static readonly string[] XOffsetIndBNames =
    [
        "xoffsetindb0", "xoffsetindb1", "xoffsetindb2", "xoffsetindb3",
        "xoffsetindb4", "xoffsetindb5", "xoffsetindb6", "xoffsetindb7"
    ];
    static readonly string[] YOffsetIndNames =
    [
        "yoffsetind0", "yoffsetind1", "yoffsetind2", "yoffsetind3",
        "yoffsetind4", "yoffsetind5", "yoffsetind6", "yoffsetind7"
    ];
    static readonly string[] YOffsetIndBNames =
    [
        "yoffsetindb0", "yoffsetindb1", "yoffsetindb2", "yoffsetindb3",
        "yoffsetindb4", "yoffsetindb5", "yoffsetindb6", "yoffsetindb7"
    ];
    static readonly string[] BoostTimeIndNames =
    [
        "boost_timeind0", "boost_timeind1", "boost_timeind2", "boost_timeind3",
        "boost_timeind4", "boost_timeind5", "boost_timeind6", "boost_timeind7"
    ];
    static readonly string[] BoostDistanceIndNames =
    [
        "boost_distanceind0", "boost_distanceind1", "boost_distanceind2", "boost_distanceind3",
        "boost_distanceind4", "boost_distanceind5", "boost_distanceind6", "boost_distanceind7"
    ];

    /// <summary>原版规则命中时覆盖自定义索引；未知名称直接回退默认皮肤。</summary>
    public static int ResolveSkinIndex(string? nativeName, int customIndex, IReadOnlyList<string> names, bool legacyAvailable)
    {
        if (nativeName == null) return customIndex;
        if (nativeName == "legacy200") return legacyAvailable ? CustomScope.Legacy200Skin : 0;
        for (int i = 0; i < names.Count; i++)
            if (names[i] == nativeName) return i;
        return 0;
    }

    /// <summary>解析自定义换肤索引；缺少 Legacy200 资源时回退至默认皮肤 0。</summary>
    public static int ResolveCustomSkinIndex(GimmickTimeline timeline, double time, bool legacyAssetsAvailable)
    {
        int skin = timeline.CustomSkinAt(time);
        return skin == CustomScope.Legacy200Skin && !legacyAssetsAvailable ? 0 : skin;
    }

    /// <summary>
    /// 求值当前帧全部不变的音符运动参数、逐轨 <see cref="MotionInput"/>、逐轨透明度及皮肤状态。
    /// 同一帧的 pressedHolds 与普通音符通道可复用同一份求值结果。
    /// </summary>
    public static NoteFrameState EvaluateFrame(
        GimmickTimeline timeline,
        GimmickDefinition? definition,
        double time,
        double visualDelayMs,
        double normalizedAlignment,
        bool legacyAssetsAvailable,
        Span<MotionInput> laneInputs,
        Span<double> laneAlphas) =>
        EvaluateFrame(timeline, definition, time, visualDelayMs, normalizedAlignment,
            legacyAssetsAvailable, laneInputs, laneAlphas, time);

    /// <summary>Sample beat controls at time; advance notes on the independent song clock.
    /// A freeze replaces the song clock, never the visual delay.</summary>
    public static NoteFrameState EvaluateFrame(
        GimmickTimeline timeline,
        GimmickDefinition? definition,
        double time,
        double visualDelayMs,
        double normalizedAlignment,
        bool legacyAssetsAvailable,
        Span<MotionInput> laneInputs,
        Span<double> laneAlphas,
        double songTime)
    {
        double beat = timeline.Bpm.Beat(time);
        double bpm = timeline.Bpm.BpmAtBeat(beat);
        int customSkinIndex = ResolveCustomSkinIndex(timeline, time, legacyAssetsAvailable);
        var nativeRule = NativeNoteSkinState.At(definition, timeline, time);
        return EvaluateFrameCore(
            timeline,
            null,
            time,
            visualDelayMs,
            normalizedAlignment,
            beat,
            bpm,
            timeline.IsCustomGimmick,
            customSkinIndex,
            nativeRule,
            laneInputs,
            laneAlphas, songTime);
    }

    /// <summary>
    /// 为实时步进宿主（如 <see cref="GimmickSteppedEngine"/> + 实时 MPF）求值单帧共享音符状态，
    /// 无需构造离线 <see cref="GimmickTimeline"/>。
    /// </summary>
    public static NoteFrameState EvaluateFrame(
        GimmickDefinition? definition,
        Func<string, double> readMod,
        double time,
        double visualDelayMs,
        double normalizedAlignment,
        double beat,
        double bpm,
        bool custom,
        int customSkinIndex,
        Span<MotionInput> laneInputs,
        Span<double> laneAlphas) =>
        EvaluateFrameCore(
            null,
            readMod,
            time,
            visualDelayMs,
            normalizedAlignment,
            beat,
            bpm,
            custom,
            customSkinIndex,
            NativeNoteSkinState.At(definition, time, readMod),
            laneInputs,
            laneAlphas);

    static double ReadControl(GimmickTimeline? timeline, Func<string, double>? readMod, string name, double time) =>
        timeline != null ? timeline.Get(name, time) : readMod!(name);

    static NoteFrameState EvaluateFrameCore(
        GimmickTimeline? timeline,
        Func<string, double>? readMod,
        double time,
        double visualDelayMs,
        double normalizedAlignment,
        double beat,
        double bpm,
        bool custom,
        int customSkinIndex,
        GimmickSkinRule? nativeRule,
        Span<MotionInput> laneInputs,
        Span<double> laneAlphas,
        double? songTime = null)
    {
        if (laneInputs.Length < NoteGeometry.LogicalLaneCount)
            throw new ArgumentException("Expected at least 8 lane motion inputs.", nameof(laneInputs));
        if (laneAlphas.Length < NoteGeometry.LogicalLaneCount)
            throw new ArgumentException("Expected at least 8 lane alpha slots.", nameof(laneAlphas));

        double visualTime = (songTime ?? time) - visualDelayMs / 1000;
        double freezeMs = ReadControl(timeline, readMod, "freeze", time);
        double scrollTime = freezeMs == 0 ? visualTime : (freezeMs - visualDelayMs) / 1000;
        double drawUntilMs = ReadControl(timeline, readMod, "drawuntil", time);
        double beatsPerSecond = bpm / 60;
        double alignment = NoteGeometry.AlignmentOffset(normalizedAlignment);

        double scrollSpeed = ReadControl(timeline, readMod, "scrollspeed", time);
        double velocity = ReadControl(timeline, readMod, "velocity", time);
        double baseYOffset = ReadControl(timeline, readMod, "yoffset", time);
        double driven = ReadControl(timeline, readMod, "driven", time);
        double wave = ReadControl(timeline, readMod, "wave", time);
        double boostTime = ReadControl(timeline, readMod, "boost_time", time);
        double boostDistance = ReadControl(timeline, readMod, "boost_distance", time);
        double baseXOffset = ReadControl(timeline, readMod, "xoffset", time);
        double xOffset = custom ? baseXOffset + ReadControl(timeline, readMod, "xoffsetb", time) : baseXOffset;
        double yOffset = custom ? baseYOffset + ReadControl(timeline, readMod, "yoffsetb", time) : baseYOffset;
        double beatMotion = ReadControl(timeline, readMod, "beat", time);
        double noteRotation = ReadControl(timeline, readMod, "noterot", time);
        double noteAlpha = ReadControl(timeline, readMod, "notealp", time);

        for (int lane = 0; lane < NoteGeometry.LogicalLaneCount; lane++)
        {
            double laneScroll = NoteMovement.ScrollMultiplier(scrollSpeed, ReadControl(timeline, readMod, ScrollIndNames[lane], time), velocity);
            if (custom)
            {
                laneAlphas[lane] = noteAlpha * ReadControl(timeline, readMod, NoteAlpIndNames[lane], time);
                laneInputs[lane] = new MotionInput(
                    0,
                    0,
                    laneScroll,
                    xOffset + ReadControl(timeline, readMod, XOffsetIndNames[lane], time) + ReadControl(timeline, readMod, XOffsetIndBNames[lane], time),
                    yOffset + ReadControl(timeline, readMod, YOffsetIndNames[lane], time) + ReadControl(timeline, readMod, YOffsetIndBNames[lane], time),
                    boostTime + ReadControl(timeline, readMod, BoostTimeIndNames[lane], time),
                    boostDistance == 0 ? 0 : boostDistance + ReadControl(timeline, readMod, BoostDistanceIndNames[lane], time));
            }
            else
            {
                laneAlphas[lane] = noteAlpha;
                laneInputs[lane] = new MotionInput(
                    0,
                    0,
                    laneScroll,
                    xOffset,
                    yOffset,
                    boostTime,
                    boostDistance);
            }
        }

        // GML: W(note) + visualDelay - W(freezeOrCurrent + laneYOffset).
        // Keep the unshifted X beat phase and warp only the Y reference point.
        if (custom && timeline?.ScrollWarp is { } warp)
        {
            double now = freezeMs == 0 ? (songTime ?? time) * 1000 : freezeMs;
            for (int lane = 0; lane < NoteGeometry.LogicalLaneCount; lane++)
                laneInputs[lane] = laneInputs[lane] with { YOffset = warp.At(now + laneInputs[lane].YOffset) - now };
        }
        double drivenTargetY = Particles.JudgmentEffectEmitter.JudgmentLineY(driven, bpm, scrollSpeed, velocity);

        return new NoteFrameState(
            Time: time,
            VisualTime: visualTime,
            FreezeMs: freezeMs,
            ScrollTime: scrollTime,
            DrawUntilMs: drawUntilMs,
            Beat: beat,
            BeatsPerSecond: beatsPerSecond,
            Alignment: alignment,
            ScrollSpeed: scrollSpeed,
            Velocity: velocity,
            Driven: driven,
            Wave: wave,
            BoostTime: boostTime,
            BoostDistance: boostDistance,
            XOffset: xOffset,
            YOffset: yOffset,
            BeatMotion: beatMotion,
            NoteRotation: noteRotation,
            NoteAlpha: noteAlpha,
            Custom: custom,
            MotionParameters: new MotionParameters(beat, alignment, driven, beatsPerSecond, wave, beatMotion, custom ? 1u : 0u),
            CustomSkinIndex: customSkinIndex,
            NativeSkinName: nativeRule?.Skin,
            HideTimingBumpers: nativeRule?.HideTimingBumpers == true,
            DrivenTargetY: drivenTargetY)
        {
            Warp = custom ? timeline?.ScrollWarp : null,
            DrawStopMs = custom && timeline != null ? timeline.Get("drawstop", time) : -double.MaxValue
        };
    }

    /// <summary>按当前帧状态返回是否应绘制 Driven 判定线及其几何与颜色。</summary>
    public static bool TryBuildDrivenLine(in NoteFrameState state, bool pressedHolds, out DrivenJudgmentLine line) =>
        NoteGeometry.TryBuildDrivenLine(state.Driven, state.DrivenTargetY, pressedHolds, out line);

    /// <summary>计算 8 条逻辑轨道上最保守的未来可见距离（毫秒）。</summary>
    public static double ComputeFutureDistance(in NoteFrameState state, ReadOnlySpan<MotionInput> laneInputs)
    {
        double futureDistance = double.NegativeInfinity;
        int count = Math.Min(laneInputs.Length, NoteGeometry.LogicalLaneCount);
        for (int lane = 0; lane < count; lane++)
        {
            var input = laneInputs[lane];
            futureDistance = Math.Max(futureDistance, NoteMovement.FutureDistance(
                state.Alignment,
                input.YOffset,
                state.Driven,
                state.BeatsPerSecond,
                input.Scroll,
                state.Wave,
                input.BoostTime,
                input.BoostDistance,
                state.Custom));
        }
        return futureDistance;
    }

    /// <summary>CGMK applies drawstop only to incoming heads, drawuntil to each Y endpoint.</summary>
    public static bool ApplyDistanceLimits(in NoteFrameState state, in MotionInput input, bool pressed, ref MotionOutput output)
    {
        double head = input.Distance - input.YOffset;
        if (!pressed && head < state.DrawStopMs) return false;
        double outside = input.Scroll >= 0 ? -2147483647 : 2147483647;
        if (head > state.DrawUntilMs) output = output with { Y = outside };
        if (input.EndDistance - input.YOffset > state.DrawUntilMs) output = output with { EndY = outside };
        return true;
    }

    /// <summary>Only the base game tests absolute note time against drawuntil.</summary>
    public static double ComputeLatestStart(in NoteFrameState state, ReadOnlySpan<MotionInput> laneInputs)
    {
        double futureDistance = ComputeFutureDistance(in state, laneInputs);
        if (state.Warp != null)
            return Math.BitIncrement(state.Warp.LastTimeAtOrBelow(state.ScrollTime * 1000 + futureDistance) / 1000);
        if (state.Custom) return state.ScrollTime + futureDistance / 1000;
        return Math.Min(Math.BitIncrement(state.DrawUntilMs / 1000), state.ScrollTime + futureDistance / 1000);
    }

    /// <summary>Replay judgment state, not the preview auto plan, owns release timing.
    /// Released holds dim until the judgment clock reaches their tail.</summary>
    public static bool InReplayPass(int type, NoteHoldPhase phase, bool pressedHolds,
        double judgeMs, double endMs)
    {
        if (phase == NoteHoldPhase.Incoming) return !pressedHolds;
        return pressedHolds && type == 2 && (phase != NoteHoldPhase.Released || judgeMs < endMs);
    }

    /// <summary>计算本次通道（pressedHolds 或普通音符）应向音符索引查询的时间窗口。</summary>
    public static NoteCandidateWindow ComputeCandidateWindow(
        in NoteFrameState state,
        ReadOnlySpan<MotionInput> laneInputs,
        bool pressedHolds,
        bool hasAutoPlan)
    {
        double from = hasAutoPlan ? state.VisualTime - .200 : state.VisualTime;
        if (pressedHolds)
            return new NoteCandidateWindow(from, Math.BitIncrement(state.VisualTime + (hasAutoPlan ? .150 : 0)), UsePreviewSpans: false);
        double latestStart = ComputeLatestStart(in state, laneInputs);
        return new NoteCandidateWindow(from, latestStart, UsePreviewSpans: true);
    }

    /// <summary>
    /// 按 drawuntil、音符可见窗口、反向长条与按住队列规则筛选单个候选音符，并分类其 <see cref="NoteHoldPhase"/>。
    /// </summary>
    public static NoteCandidateDecision FilterCandidate(
        Note note,
        double windowStart,
        double windowEnd,
        double windowDimAt,
        bool pressedHolds,
        bool hasAutoPlan,
        in NoteFrameState state,
        out NoteHoldPhase phase)
    {
        phase = default;
        if (pressedHolds && note.Type != 2) return NoteCandidateDecision.Skip;
        if (!state.Custom && note.Time * 1000 > state.DrawUntilMs) return NoteCandidateDecision.StopScan;
        if (windowEnd < state.VisualTime || (windowEnd == state.VisualTime && (note.IsReversedHold || hasAutoPlan && note.Type == 2)))
            return NoteCandidateDecision.Skip;
        if (pressedHolds != (note.Type == 2 && windowStart <= state.VisualTime))
            return NoteCandidateDecision.Skip;
        phase = !pressedHolds
            ? NoteHoldPhase.Incoming
            : state.VisualTime >= windowDimAt ? NoteHoldPhase.Released : NoteHoldPhase.Held;
        return NoteCandidateDecision.Include;
    }

    /// <summary>为非索引回退路径构造单音符 <see cref="MotionInput"/>（兼容越界轨道编号）。</summary>
    public static MotionInput BuildMotionInput(
        GimmickTimeline timeline,
        in NoteFrameState state,
        ReadOnlySpan<MotionInput> laneInputs,
        Note note) =>
        BuildMotionInputCore(timeline, null, in state, laneInputs, note.Type, note.Lane, note.Time, note.End);

    /// <summary>为实时宿主或无 <see cref="Note"/> 对象的路径构造单音符 <see cref="MotionInput"/>。</summary>
    public static MotionInput BuildMotionInput(
        Func<string, double>? readMod,
        in NoteFrameState state,
        ReadOnlySpan<MotionInput> laneInputs,
        int noteType,
        int chartLane,
        double noteTimeSeconds,
        double noteEndSeconds) =>
        BuildMotionInputCore(null, readMod, in state, laneInputs, noteType, chartLane, noteTimeSeconds, noteEndSeconds);

    static MotionInput BuildMotionInputCore(
        GimmickTimeline? timeline,
        Func<string, double>? readMod,
        in NoteFrameState state,
        ReadOnlySpan<MotionInput> laneInputs,
        int noteType,
        int chartLane,
        double noteTimeSeconds,
        double noteEndSeconds)
    {
        int lane = NoteGeometry.LogicalLane(noteType, chartLane);
        MotionInput baseInput;
        if ((uint)lane < NoteGeometry.LogicalLaneCount)
        {
            baseInput = laneInputs[lane];
        }
        else if (timeline != null)
        {
            double scroll = NoteMovement.ScrollMultiplier(state.ScrollSpeed, timeline.Get("scrollind" + lane, state.Time), state.Velocity);
            baseInput = state.Custom
                ? new MotionInput(
                    0,
                    0,
                    scroll,
                    state.XOffset + timeline.Get("xoffsetind" + lane, state.Time) + timeline.Get("xoffsetindb" + lane, state.Time),
                    state.YOffset + timeline.Get("yoffsetind" + lane, state.Time) + timeline.Get("yoffsetindb" + lane, state.Time),
                    state.BoostTime + timeline.Get("boost_timeind" + lane, state.Time),
                    state.BoostDistance == 0 ? 0 : state.BoostDistance + timeline.Get("boost_distanceind" + lane, state.Time))
                : new MotionInput(0, 0, scroll, state.XOffset, state.YOffset, state.BoostTime, state.BoostDistance);
        }
        else
        {
            double M(string k, double fb = 0) => readMod != null ? readMod(k) : fb;
            double scroll = NoteMovement.ScrollMultiplier(state.ScrollSpeed, M("scrollind" + lane, 1), state.Velocity);
            baseInput = state.Custom
                ? new MotionInput(
                    0,
                    0,
                    scroll,
                    state.XOffset + M("xoffsetind" + lane) + M("xoffsetindb" + lane),
                    state.YOffset + M("yoffsetind" + lane) + M("yoffsetindb" + lane),
                    state.BoostTime + M("boost_timeind" + lane, 300),
                    state.BoostDistance == 0 ? 0 : state.BoostDistance + M("boost_distanceind" + lane))
                : new MotionInput(0, 0, scroll, state.XOffset, state.YOffset, state.BoostTime, state.BoostDistance);
        }
        return baseInput with
        {
            Distance = state.Warp is { } w ? w.At(noteTimeSeconds * 1000) - state.ScrollTime * 1000 : (noteTimeSeconds - state.ScrollTime) * 1000,
            EndDistance = state.Warp is { } v ? v.At(noteEndSeconds * 1000) - state.ScrollTime * 1000 : (noteEndSeconds - state.ScrollTime) * 1000
        };
    }

    /// <summary>判断某条音符的逻辑轨道是否位于标准 8 槽以内（可用于索引批处理路径）。</summary>
    public static bool IsIndexedLane(Note note) =>
        (uint)NoteGeometry.LogicalLane(note.Type, note.Lane) < NoteGeometry.LogicalLaneCount;

    /// <summary>判断给定音符类型与谱面轨号是否位于标准 8 槽以内。</summary>
    public static bool IsIndexedLane(int noteType, int chartLane) =>
        (uint)NoteGeometry.LogicalLane(noteType, chartLane) < NoteGeometry.LogicalLaneCount;

    /// <summary>判断某条 Type 8 Timing Bumper 在当前原版换肤与局部换肤状态下是否应被隐藏。</summary>
    public static bool ShouldHideTimingBumper(in NoteFrameState state, int noteType, int noteLane, bool partialSkinActive) =>
        noteType == 8 && state.HideTimingBumpers && !PartialSkinBlendState.OverridesTimingBumper(partialSkinActive, noteLane);

    /// <summary>
    /// 将批量运动输出解释为可执行的 <see cref="NoteDrawCommand"/>：
    /// 包含垂直裁剪、逐轨透明度、Released Hold 折减、Timing Bumper 隐藏与横坐标偏移。
    /// 返回 <paramref name="verticallyVisible"/> 以便宿主保留原有可见音符计数语义。
    /// </summary>
    public static bool TryBuildDrawCommand(
        GimmickTimeline timeline,
        in NoteFrameState state,
        ReadOnlySpan<double> laneAlphas,
        Note note,
        in MotionOutput motion,
        NoteHoldPhase phase,
        bool pressedHolds,
        bool partialSkinActive,
        out bool verticallyVisible,
        out NoteDrawCommand command) =>
        TryBuildDrawCommand(
            note.Type,
            note.Lane,
            in state,
            laneAlphas,
            in motion,
            phase,
            pressedHolds,
            partialSkinActive,
            out verticallyVisible,
            out command,
            timeline,
            null);

    /// <summary>
    /// 无 <see cref="GimmickTimeline"/> / <see cref="Note"/> 分配的绘制命令构造重载（供实时步进宿主直接调用）。
    /// 标准 8 槽轨道零委托调用。
    /// </summary>
    public static bool TryBuildDrawCommand(
        Func<string, double>? readMod,
        in NoteFrameState state,
        ReadOnlySpan<double> laneAlphas,
        int noteType,
        int chartLane,
        in MotionOutput motion,
        NoteHoldPhase phase,
        bool pressedHolds,
        bool partialSkinActive,
        out bool verticallyVisible,
        out NoteDrawCommand command) =>
        TryBuildDrawCommand(
            noteType,
            chartLane,
            in state,
            laneAlphas,
            in motion,
            phase,
            pressedHolds,
            partialSkinActive,
            out verticallyVisible,
            out command,
            null,
            readMod);

    static bool TryBuildDrawCommand(
        int noteType,
        int chartLane,
        in NoteFrameState state,
        ReadOnlySpan<double> laneAlphas,
        in MotionOutput motion,
        NoteHoldPhase phase,
        bool pressedHolds,
        bool partialSkinActive,
        out bool verticallyVisible,
        out NoteDrawCommand command,
        GimmickTimeline? timeline,
        Func<string, double>? readMod)
    {
        verticallyVisible = NoteGeometry.IsVerticallyVisible(motion.Y, motion.EndY, pressedHolds);
        if (!verticallyVisible)
        {
            command = default;
            return false;
        }
        if (ShouldHideTimingBumper(in state, noteType, chartLane, partialSkinActive))
        {
            command = default;
            return false;
        }

        int lane = NoteGeometry.LogicalLane(noteType, chartLane);
        double laneAlpha = (uint)lane < NoteGeometry.LogicalLaneCount
            ? laneAlphas[lane]
            : !state.Custom
                ? state.NoteAlpha
                : state.NoteAlpha * (timeline != null
                    ? timeline.Get("notealpind" + lane, state.Time)
                    : readMod?.Invoke("notealpind" + lane) ?? 1.0);
        bool isHold = noteType == 2;
        laneAlpha = NoteGeometry.ResolveAlpha(laneAlpha, isHold, phase);

        float x = (float)(NoteGeometry.LaneX(noteType, chartLane) + motion.XOffset);
        command = new NoteDrawCommand(
            Type: noteType,
            Lane: chartLane,
            X: x,
            Y: (float)motion.Y,
            EndY: (float)motion.EndY,
            Alpha: laneAlpha,
            Rotation: (float)state.NoteRotation,
            IsHold: isHold,
            HoldPressed: phase != NoteHoldPhase.Incoming);
        return true;
    }
}
