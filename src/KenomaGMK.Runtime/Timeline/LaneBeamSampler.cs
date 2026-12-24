using KenomaGMK.Core;
using KenomaGMK.Graphics.Scene;

namespace KenomaGMK.Runtime.Timeline;

/// <summary>
/// 从音符索引或外部按键区间采样四条物理轨道的光效缩放，并与时间轴上的 UI 样式切换和 greenleft 叠加统一求值。
/// </summary>
public static class LaneBeamSampler
{
    /// <summary>
    /// 从谱面音符索引合成四条物理键的光效缩放：普通点击持续一次上升时长，长条持续到尾部释放，
    /// 宽键点亮其覆盖的两条相邻轨道；地雷不触发光效，反向长条按点击处理。
    /// </summary>
    public static void SampleFromNotes(
        NoteIndex index,
        double time,
        Span<(float Width, float Height)> beams,
        GimmickTimeline? transitions = null)
    {
        if (beams.Length < LaneBeam.LaneCount)
            throw new ArgumentException("Expected four lane beam slots.", nameof(beams));

        Span<double> pressed = stackalloc double[LaneBeam.LaneCount];
        Span<double> released = stackalloc double[LaneBeam.LaneCount];
        pressed.Fill(double.NegativeInfinity);
        released.Fill(double.NegativeInfinity);

        foreach (var item in index.PreviewVisible(time - LaneBeam.ReleaseSeconds - LaneBeam.RiseSeconds, time, 1))
        {
            var note = item.Value.Note;
            if (note.Type is not (0 or 1 or 2 or 8)) continue;
            bool wide = note.Type is 1 or 8;
            if ((uint)note.Lane >= (wide ? 3u : 4u)) continue;
            double end = note.Type == 2 && note.End > note.Time ? note.End : note.Time + LaneBeam.RiseSeconds;
            for (int lane = note.Lane; lane <= note.Lane + (wide ? 1 : 0); lane++)
            {
                if (note.Time > released[lane]) pressed[lane] = note.Time;
                released[lane] = Math.Max(released[lane], end);
            }
        }

        for (int lane = 0; lane < LaneBeam.LaneCount; lane++)
        {
            beams[lane] = transitions != null
                ? transitions.PressBeamAt(pressed[lane], released[lane], time)
                : LaneBeam.EvaluateScale(pressed[lane], released[lane], time);
        }
    }

    /// <summary>从宿主提供的四轨按键区间（例如自动演奏规划或实时按键记录）计算光效缩放。</summary>
    public static void SampleFromIntervals(
        ReadOnlySpan<LanePressInterval> intervals,
        double time,
        Span<(float Width, float Height)> beams,
        GimmickTimeline? transitions = null)
    {
        if (intervals.Length < LaneBeam.LaneCount)
            throw new ArgumentException("Expected four lane press intervals.", nameof(intervals));
        if (beams.Length < LaneBeam.LaneCount)
            throw new ArgumentException("Expected four lane beam slots.", nameof(beams));

        for (int lane = 0; lane < LaneBeam.LaneCount; lane++)
        {
            var interval = intervals[lane];
            beams[lane] = transitions != null
                ? transitions.PressBeamAt(interval.Press, interval.Release, time)
                : LaneBeam.EvaluateScale(interval.Press, interval.Release, time);
        }
    }

    /// <summary>从实时按键区间与可选的 UI 样式切换时间序列计算四轨光效缩放（无需 <see cref="GimmickTimeline"/>）。</summary>
    public static void SampleFromIntervals(
        ReadOnlySpan<LanePressInterval> intervals,
        double time,
        Span<(float Width, float Height)> beams,
        ReadOnlySpan<double> uiTransitionTimes)
    {
        if (intervals.Length < LaneBeam.LaneCount)
            throw new ArgumentException("Expected four lane press intervals.", nameof(intervals));
        if (beams.Length < LaneBeam.LaneCount)
            throw new ArgumentException("Expected four lane beam slots.", nameof(beams));

        for (int lane = 0; lane < LaneBeam.LaneCount; lane++)
        {
            var interval = intervals[lane];
            beams[lane] = LaneBeam.EvaluateScale(interval.Press, interval.Release, time, uiTransitionTimes);
        }
    }

    /// <summary>为实时宿主端到端求值四轨光效绘制四边形（无需 <see cref="GimmickTimeline"/> 与 <see cref="NoteIndex"/>）。</summary>
    public static int EvaluateQuads(
        ReadOnlySpan<LanePressInterval> keyIntervals,
        double time,
        double opacity,
        double backgroundAlpha,
        bool legacy,
        bool legacyAssetsAvailable,
        bool greenLeft,
        Span<LaneBeamQuad> output,
        ReadOnlySpan<double> uiTransitionTimes = default)
    {
        if (keyIntervals.Length < LaneBeam.LaneCount)
            throw new ArgumentException("Expected four lane press intervals.", nameof(keyIntervals));

        double alpha = (legacy ? LaneBeam.LegacyAlphaScale : LaneBeam.ModernAlphaScale) * opacity * backgroundAlpha;
        if (alpha <= 0)
            return 0;

        Span<(float Width, float Height)> scales = stackalloc (float, float)[LaneBeam.LaneCount];
        SampleFromIntervals(
            keyIntervals,
            time,
            scales,
            legacyAssetsAvailable ? uiTransitionTimes : default);
        return LaneBeam.EvaluateQuads(scales, opacity, backgroundAlpha, legacy && legacyAssetsAvailable, greenLeft, output);
    }

    /// <summary>端到端求值四轨光效绘制四边形（自动处理 UI 过渡门控与 chorus_greenleft_overlay 配色）。</summary>
    public static int EvaluateQuads(
        GimmickTimeline timeline,
        NoteIndex noteIndex,
        double time,
        double opacity,
        double backgroundAlpha,
        bool legacy,
        bool legacyAssetsAvailable,
        ReadOnlySpan<LanePressInterval> keyIntervals,
        Span<LaneBeamQuad> output)
    {
        double alpha = (legacy ? LaneBeam.LegacyAlphaScale : LaneBeam.ModernAlphaScale) * opacity * backgroundAlpha;
        if (alpha <= 0)
            return 0;

        var transitions = timeline.HasUiTransitions && legacyAssetsAvailable ? timeline : null;
        bool greenLeft = timeline.Get("chorus_greenleft_overlay", time) >= .5;
        Span<(float Width, float Height)> scales = stackalloc (float, float)[LaneBeam.LaneCount];
        if (keyIntervals.Length >= LaneBeam.LaneCount)
            SampleFromIntervals(keyIntervals, time, scales, transitions);
        else
            SampleFromNotes(noteIndex, time, scales, transitions);

        return LaneBeam.EvaluateQuads(scales, opacity, backgroundAlpha, legacy, greenLeft, output);
    }
}
