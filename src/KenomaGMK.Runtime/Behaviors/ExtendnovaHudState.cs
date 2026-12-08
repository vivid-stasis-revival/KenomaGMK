using KenomaGMK.Core;
using KenomaGMK.Runtime.Effects;
using KenomaGMK.Runtime.Particles;
using KenomaGMK.Runtime.Timeline;

namespace KenomaGMK.Runtime.Behaviors;

/// <summary>原版 NoteScoring 在成功命中时将震动设为 1，Step 每秒衰减一个单位。</summary>
public static class ExtendnovaHudState
{
    public static (double X, double Y) Shake(GimmickTimeline timeline, ScoreState score, double time, string mod)
    {
        double strength = 0;
        foreach (var hit in score.HitsBetween(time - 1, time))
            if (hit.Kind != ScoreState.HitKind.Mine && RoomVisibility.Enabled(timeline.Get(mod, hit.Time)))
                strength = Math.Max(strength, Math.Max(0, 1 - time + hit.Time));
        uint tick = unchecked((uint)Math.Max(0, Math.Floor(time * 60)));
        double angle = ParticleMotion.Hash(tick * 8171 + 12983) * Math.PI * 2;
        return (strength * Math.Cos(angle), -strength * Math.Sin(angle));
    }
}
