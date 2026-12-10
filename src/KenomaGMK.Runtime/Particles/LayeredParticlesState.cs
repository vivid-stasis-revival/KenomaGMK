using KenomaGMK.Core;
using KenomaGMK.Runtime.Effects;
using KenomaGMK.Runtime.Timeline;

namespace KenomaGMK.Runtime.Particles;

/// <summary>重建 Plaudite 的曲绘锁存、红色粒子的持续状态及定向爆发。</summary>
public sealed class LayeredParticlesState
{
    public readonly record struct RedWrite(double Time, bool Front);
    public List<RedWrite> RedWrites { get; } = [];
    public List<DustParticle> Bursts { get; } = [];
    public double EndingTime { get; }

    public static DustParticle BurstBirth(double time,int index,int group,int child,float speed,double saturation)
    {
        uint seed=unchecked((uint)index*65537+(uint)group*83+1741);
        uint random=seed+(uint)child*13+1;
        return new(time,MathF.Floor(ParticleMotion.Hash(seed)*321),-10,0,(float)(ParticleMotion.Hash(random)*.75*speed),
            AmbientParticleBuilder.DiamondFrame(ParticleMotion.Hash(random+1)),MathF.Floor(ParticleMotion.Hash(random+2)*256)/255,
            (float)Math.Clamp(saturation,0,1),time+4,true,4,true);
    }

    public LayeredParticlesState(GimmickTimeline timeline)
    {
        var ending = timeline.Callbacks.FirstOrDefault(static e => e.Name == "plaudite_ending_event");
        EndingTime = ending.Name != null ? ending.Time : double.PositiveInfinity;
        for (int tick = 0; tick <= Math.Ceiling(Math.Min(3600, timeline.End) * 60); tick++)
        {
            double time = tick / 60.0;
            if (RoomVisibility.Enabled(timeline.Get("plaudite_red_particle", time)))
                RedWrites.Add(new(time, timeline.Get("plaudite_sect7bg", time) > .5));
        }
        foreach (var callback in timeline.Callbacks.Where(e => e.Name == "plaudite_pburst"))
        {
            double requested = Math.Ceiling(Math.Max(0, callback.Value));
            if (requested > 50_000 || Bursts.Count + requested * 2 > 100_000)
            {
                timeline.Native?.Fail("plaudite-pburst", "Directional particle count exceeds the 100000-instance preview budget.");
                continue;
            }
            for (int group = 0; group < requested; group++)
            {
                for (int child = 0; child < 2; child++)
                {
                    var particle = BurstBirth(callback.Time,callback.Index,group,child,
                        (float)timeline.Get("pburstspeed",callback.Time),timeline.Get("rainbow",callback.Time));
                    double death = particle.Death;
                    var startOffset = timeline.ParticleOffset(particle.Time);
                    for (int tick = 1; tick <= 240; tick++)
                    {
                        double time = particle.Time + tick / 60.0;
                        var offset = timeline.ParticleOffset(time) - startOffset;
                        double y = particle.Y + particle.Vy * tick + offset.Y;
                        if (ParticleMotion.OutsideField(particle.X + offset.X, y)) { death = time; break; }
                    }
                    Bursts.Add(particle with { Death = death });
                }
            }
        }
        AmbientParticleBuilder.OrderByBirth(Bursts);
    }

    public (bool Red, bool Front) ParticleState(double birth, double time)
    {
        int index = SortedSearch.UpperBound(RedWrites, time, static x => x.Time) - 1;
        return index >= 0 && RedWrites[index].Time >= birth ? (true, RedWrites[index].Front) : (false, false);
    }
}
