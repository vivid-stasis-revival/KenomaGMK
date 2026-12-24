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
    double DrivenTargetY);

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
    static readonly string[] YOffsetIndNames =
    [
        "yoffsetind0", "yoffsetind1", "yoffsetind2", "yoffsetind3",
        "yoffsetind4", "yoffsetind5", "yoffsetind6", "yoffsetind7"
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
        Span<double> laneAlphas)
    {
        if (laneInputs.Length < NoteGeometry.LogicalLaneCount)
            throw new ArgumentException("Expected at least 8 lane motion inputs.", nameof(laneInputs));
        if (laneAlphas.Length < NoteGeometry.LogicalLaneCount)
            throw new ArgumentException("Expected at least 8 lane alpha slots.", nameof(laneAlphas));

        double visualTime = time - visualDelayMs / 1000;
        double freezeMs = timeline.Get("freeze", time);
        double scrollTime = freezeMs == 0 ? visualTime : (freezeMs - visualDelayMs) / 1000;
        double drawUntilMs = timeline.Get("drawuntil", time);
        double beat = timeline.Bpm.Beat(time);
        double bpm = timeline.Bpm.BpmAtBeat(beat);
        double beatsPerSecond = bpm / 60;
        double alignment = NoteGeometry.AlignmentOffset(normalizedAlignment);

        double scrollSpeed = timeline.Get("scrollspeed", time);
        double velocity = timeline.Get("velocity", time);
        double yOffset = timeline.Get("yoffset", time);
        double driven = timeline.Get("driven", time);
        double wave = timeline.Get("wave", time);
        double boostTime = timeline.Get("boost_time", time);
        double boostDistance = timeline.Get("boost_distance", time);
        double xOffset = timeline.Get("xoffset", time);
        double beatMotion = timeline.Get("beat", time);
        double noteRotation = timeline.Get("noterot", time);
        double noteAlpha = timeline.Get("notealp", time);
        bool custom = timeline.IsCustomGimmick;

        for (int lane = 0; lane < NoteGeometry.LogicalLaneCount; lane++)
        {
            double laneScroll = NoteMovement.ScrollMultiplier(scrollSpeed, timeline.Get(ScrollIndNames[lane], time), velocity);
            laneAlphas[lane] = noteAlpha * timeline.Get(NoteAlpIndNames[lane], time);
            laneInputs[lane] = new MotionInput(
                0,
                0,
                laneScroll,
                xOffset + timeline.Get(XOffsetIndNames[lane], time),
                yOffset + timeline.Get(YOffsetIndNames[lane], time),
                boostTime + timeline.Get(BoostTimeIndNames[lane], time),
                boostDistance == 0 ? 0 : boostDistance + timeline.Get(BoostDistanceIndNames[lane], time));
        }

        int customSkinIndex = ResolveCustomSkinIndex(timeline, time, legacyAssetsAvailable);
        var nativeRule = NativeNoteSkinState.At(definition, timeline, time);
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
            DrivenTargetY: drivenTargetY);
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

    /// <summary>结合 drawuntil（含 BitIncrement 上界）与最远未来可见距离，得到候选扫描截止秒数。</summary>
    public static double ComputeLatestStart(in NoteFrameState state, ReadOnlySpan<MotionInput> laneInputs)
    {
        double futureDistance = ComputeFutureDistance(in state, laneInputs);
        return Math.Min(Math.BitIncrement(state.DrawUntilMs / 1000), state.ScrollTime + futureDistance / 1000);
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
        if (note.Time * 1000 > state.DrawUntilMs) return NoteCandidateDecision.StopScan;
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
        Note note)
    {
        int lane = NoteGeometry.LogicalLane(note.Type, note.Lane);
        MotionInput baseInput = (uint)lane < NoteGeometry.LogicalLaneCount
            ? laneInputs[lane]
            : new MotionInput(
                0,
                0,
                NoteMovement.ScrollMultiplier(state.ScrollSpeed, timeline.Get("scrollind" + lane, state.Time), state.Velocity),
                state.XOffset + timeline.Get("xoffsetind" + lane, state.Time),
                state.YOffset + timeline.Get("yoffsetind" + lane, state.Time),
                state.BoostTime + timeline.Get("boost_timeind" + lane, state.Time),
                state.BoostDistance == 0 ? 0 : state.BoostDistance + timeline.Get("boost_distanceind" + lane, state.Time));
        return baseInput with
        {
            Distance = (note.Time - state.ScrollTime) * 1000,
            EndDistance = (note.End - state.ScrollTime) * 1000
        };
    }

    /// <summary>判断某条音符的逻辑轨道是否位于标准 8 槽以内（可用于索引批处理路径）。</summary>
    public static bool IsIndexedLane(Note note) =>
        (uint)NoteGeometry.LogicalLane(note.Type, note.Lane) < NoteGeometry.LogicalLaneCount;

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
        out NoteDrawCommand command)
    {
        verticallyVisible = NoteGeometry.IsVerticallyVisible(motion.Y, motion.EndY, pressedHolds);
        if (!verticallyVisible)
        {
            command = default;
            return false;
        }
        if (ShouldHideTimingBumper(in state, note.Type, note.Lane, partialSkinActive))
        {
            command = default;
            return false;
        }

        int lane = NoteGeometry.LogicalLane(note.Type, note.Lane);
        double laneAlpha = (uint)lane < NoteGeometry.LogicalLaneCount
            ? laneAlphas[lane]
            : state.NoteAlpha * timeline.Get("notealpind" + lane, state.Time);
        bool isHold = note.Type == 2;
        laneAlpha = NoteGeometry.ResolveAlpha(laneAlpha, isHold, phase);

        float x = (float)(NoteGeometry.LaneX(note.Type, note.Lane) + motion.XOffset);
        command = new NoteDrawCommand(
            Type: note.Type,
            Lane: note.Lane,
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
