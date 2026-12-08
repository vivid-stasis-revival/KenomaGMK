using KenomaGMK.Core;
using KenomaGMK.Runtime.Timeline;

namespace KenomaGMK.Runtime.Particles;

/// <summary>根据 obj_starcrashers_gimmick.Create、Particle_Spawners 与 o_pt_diamonddust_invmask.Step 重建后段定向钻尘。</summary>
public sealed class DirectionalDustTimeline
{
    public readonly record struct Dust(int Birth, int Death, float X, float Y, float Vx, int Frame);
    public List<Dust> Diamonds { get; } = [];
    const int MaxDust = 25000;
    uint seed = 0xC76E9A21;
    readonly GimmickTimeline timeline;

    public DirectionalDustTimeline(GimmickTimeline timeline, Chart chart, double duration)
    {
        this.timeline = timeline;
        var events = chart.Mods
            .Where(e => e.Name is "chorus_satalli_alli_particles" or "chorus_satalli_sat_particles")
            .OrderBy(e => e.Beat).ThenBy(e => e.Order);
        int finalTick = Math.Clamp((int)Math.Ceiling(duration * 60), 0, 60 * 3600);
        foreach (var evt in events)
        {
            int birth = Math.Max(0, (int)Math.Ceiling(timeline.Bpm.Time(evt.Beat) * 60 - 1e-8));
            bool fromLeft = evt.Name == "chorus_satalli_alli_particles";
            int repeats = double.IsFinite(evt.To) ? (int)Math.Clamp(Math.Round(evt.To, MidpointRounding.ToEven), 0, 2500) : 0;
            for (int n = 0; n < repeats && Diamonds.Count < MaxDust; n++)
            {
                float y = ParticleMotion.DirectionalY(ref seed);
                for (int duplicate = 0; duplicate < ParticleMotion.Count(1, 1) && Diamonds.Count < MaxDust; duplicate++)
                {
                    var (x, speed, frame) = ParticleMotion.DirectionalChild(fromLeft, ref seed);
                    var dust = new Dust(birth, finalTick + 1, (float)x, y, (float)speed, frame);
                    for (int tick = birth; tick <= finalTick; tick++)
                        if (ParticleMotion.InInverseMask(PositionAt(dust, tick).X))
                        {
                            dust = dust with { Death = tick };
                            break;
                        }
                    Diamonds.Add(dust);
                }
            }
        }
        Diamonds.Sort(static (a, b) => a.Birth.CompareTo(b.Birth));
    }

    public (float X, float Y) PositionAt(Dust dust, int tick)
    {
        var offset = timeline.ParticleOffset(tick / 60.0) - timeline.ParticleOffset(Math.Max(0, dust.Birth - 1) / 60.0);
        return (dust.X + dust.Vx * (tick - dust.Birth + 1) + offset.X, dust.Y + offset.Y);
    }

    public static int FirstSince(List<Dust> dust, int tick)
    {
        int lo = 0, hi = dust.Count;
        while (lo < hi)
        {
            int mid = (lo + hi) / 2;
            if (dust[mid].Birth < tick) lo = mid + 1;
            else hi = mid;
        }
        return lo;
    }
}
