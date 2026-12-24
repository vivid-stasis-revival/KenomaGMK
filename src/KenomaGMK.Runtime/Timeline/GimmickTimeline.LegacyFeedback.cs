using KenomaGMK.Core;
using KenomaGMK.Graphics.Scene;

namespace KenomaGMK.Runtime.Timeline;

public sealed partial class GimmickTimeline
{
    // Transitions are shared by render forks. Repeated writes of the same value
    // must not restart a beam animation or reset an indicator's age.
    readonly record struct UiEdge(double Time, bool Legacy, double Elapsed);
    UiEdge[] uiEdges = [];

    void BuildLegacyUiTransitions()
    {
        if (!IsCustomGimmick) return;
        IEnumerable<double> times = Tracks.TryGetValue(("uimode", -1), out var track)
            ? track.Select(s => s.Time) : [];
        if (mpfScripts != null) times = times.Concat(mpfScripts.WriteTimes("uimode")).Order();
        List<UiEdge> changes = [];
        UiEdge last = default;
        foreach (double at in times)
        {
            bool legacy = LegacyUiAt(at);
            if (legacy == last.Legacy) continue;
            last = new(at, legacy, last.Elapsed + (last.Legacy ? at - last.Time : 0));
            changes.Add(last);
        }
        uiEdges = changes.ToArray();
    }

    double LegacyElapsed(double time)
    {
        int i = SortedSearch.UpperBound(uiEdges, time, static edge => edge.Time) - 1;
        if (i < 0) return 0;
        var edge = uiEdges[i];
        return edge.Elapsed + (edge.Legacy ? time - edge.Time : 0);
    }

    /// <summary>指示框旧版期间按双倍速度推进。切换样式不改变已经累计的年龄。</summary>
    public double HitIndicatorAge(double birth, double time) =>
        time - birth + (uiEdges.Length == 0 ? 0 : LegacyElapsed(time) - LegacyElapsed(birth));

    /// <summary>切换 HUD 时，从光柱当时的缩放重新开始补间。输入与输出均不依赖上一渲染帧。</summary>
    public (float Width, float Height) PressBeamAt(double press, double release, double time)
    {
        if (!double.IsFinite(press) || double.IsNaN(release) || !double.IsFinite(time) || time < press)
            return (0, 0);
        if (uiEdges.Length == 0)
            return LaneBeam.EvaluateScale(press, release, time);
        const double rise = LaneBeam.RiseSeconds, decay = LaneBeam.ReleaseSeconds;
        double width = 1, start = press, missingHeight = 1;
        int index = SortedSearch.UpperBound(uiEdges, press, static edge => edge.Time);
        for (; index < uiEdges.Length && uiEdges[index].Time <= time; index++)
        {
            double at = uiEdges[index].Time;
            if (at < release)
                missingHeight *= LaneBeam.CubicRemaining(at - start, rise);
            else
                width *= LaneBeam.CubicRemaining(at - Math.Max(start, release), decay);
            start = at;
        }
        if (time >= release)
            return ((float)(width * LaneBeam.CubicRemaining(time - Math.Max(start, release), decay)), 1);
        return (1, (float)(1 - missingHeight * LaneBeam.CubicRemaining(time - start, rise)));
    }

    public bool HasUiTransitions => uiEdges.Length != 0;
}
