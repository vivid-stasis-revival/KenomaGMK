using System.Numerics;
using KenomaGMK.Core;
using KenomaGMK.Runtime.Definitions;
using KenomaGMK.Runtime.Profiles;

namespace KenomaGMK.Runtime.Particles;

/// <summary>烘焙好的演出/环境/爆发粒子（320×180 逻辑空间，速度为每 60 Hz tick 位移）。</summary>
public sealed record DustParticle(double Time, float X, float Y, float Vx, float Vy, int Frame, float Hue, float Saturation,
    double Death, bool Burst = false, double Life = 2, bool FollowPower = false)
{
    public bool SecondChild { get; init; }
}

/// <summary>One diamond dust child at a song-clock tick; independent of playhead history and gameplay RNG.</summary>
public static class AmbientDust
{
    public static DustParticle Birth(int tick, int child, double saturation, bool custom = false)
    {
        uint group = unchecked((uint)tick * 19 + 271);
        uint seed = unchecked(group + 2 + (uint)child * 5);
        double time = tick / 60d;
        return new(time, MathF.Floor(ParticleMotion.Hash(group) * 321), MathF.Floor(ParticleMotion.Hash(group + 1) * 181),
            (ParticleMotion.Hash(seed) * 2 - 1) * 1.5f, (ParticleMotion.Hash(seed + 1) * 2 - 1) * 1.5f,
            custom ? (int)(ParticleMotion.Hash(seed + 2) * 4) % 4 : AmbientParticleBuilder.DiamondFrame(ParticleMotion.Hash(seed + 2)),
            MathF.Floor(ParticleMotion.Hash(seed + 3) * 256) / 255f, (float)Math.Clamp(saturation, 0, 1), time + 2);
    }
    public static DustParticle SideBirth(double time,int sourceOrder,int group,int child,bool left,float speed,double saturation)
    {
        uint seed=unchecked((uint)sourceOrder*3011+(uint)group*23+1717);
        float y=MathF.Floor(ParticleMotion.Hash(seed)*281)-50;
        float power=(left?-1:1)*1.5f*(3+ParticleMotion.Hash(seed+1)*2)*speed;
        uint offset=unchecked((uint)child*2);
        return new(time,left?130:190,y,ParticleMotion.Hash(seed+2+offset)*.5f*power,0,
            Math.Min(3,(int)(ParticleMotion.Hash(seed+3+offset)*4)),MathF.Floor(ParticleMotion.Hash(seed+4+offset)*256)/255f,
            (float)Math.Clamp(saturation,0,1),time+4,true,4,true);
    }

    /// <summary>Analytic pose at a song instant. Power is a displacement integral from birth, not per-frame velocity.</summary>
    public static bool TryPose(DustParticle birth,double time,Vector2 powerDelta,out Vector2 position,out float fade)
    {
        float ticks=(float)(time-birth.Time)*60;
        position=new(birth.X+birth.Vx*ticks+powerDelta.X,birth.Y+birth.Vy*ticks+powerDelta.Y);
        fade=(float)(1-(time-birth.Time)/birth.Life);
        return time>=birth.Time && time<birth.Death && !ParticleMotion.OutsideField(position.X,position.Y);
    }

}

/// <summary>公共背景尘埃、pburstleft/pburstright、plaudite_pburst 及声明式粒子发射器的 60 Hz 预计算。</summary>
internal static class AmbientParticleBuilder
{
    const int LogicTicksPerSecond = 60;

    // Equal-time children blend in emission order. List.Sort(time) is not stable and can
    // reverse just one sibling pair when a later stream is appended to a long ambient list.
    internal static void OrderByBirth(List<DustParticle> particles)
    {
        for (int i=1;i<particles.Count;i++)
            if (particles[i].Time < particles[i-1].Time)
            {
                var ordered=particles.OrderBy(static p=>p.Time).ToArray();
                particles.Clear();
                particles.AddRange(ordered);
                return;
            }
    }

    internal static int DiamondFrame(float random) => Math.Clamp((int)MathF.Floor(random * 5), 0, 4) % 4;

    internal static void BuildCustomParticles(Chart chart, NativeGimmickProfile? native, double duration, bool emit,
        Func<string, double, double> get, List<Vector2> offsets, List<DustParticle> particles)
    {
        offsets.Add(Vector2.Zero);
        int frames = (int)Math.Ceiling(duration * 60);
        for (int frame = 1; frame <= frames; frame++)
        {
            double t = frame / 60.0;
            offsets.Add(offsets[^1] + new Vector2((float)get("particlexpower", t), (float)get("particleypower", t)));
        }
        if (!emit) return;
        double destroyAt = double.PositiveInfinity;
        if (native?.Data?.HasBehavior("ambient-lifecycle") == true)
        {
            var lifecycle = native.Data.Behavior("ambient-lifecycle")!;
            string destroyMod = lifecycle.Text("destroyMod", "uialpha");
            double destroyThreshold = lifecycle.Number("destroyThreshold", 0);
            for (int frame = 0; frame <= frames; frame++)
                if (get(destroyMod, frame / 60.0) <= destroyThreshold) { destroyAt = frame / 60.0; break; }
        }
        for (int frame = 2; frame <= frames; frame += 2)
        {
            double t = frame / 60.0;
            if (t >= destroyAt) break;
            double saturation = get("rainbow", t);
            for (int i = 0; i < 2; i++)
            {
                var birth = AmbientDust.Birth(frame, i, saturation, chart.ObjectName == "obj_custom_gimmick") with { SecondChild = i != 0 };
                double death = t + 2;
                for (int at = frame + 1; at <= Math.Min(frame + 120, frames); at++)
                {
                    var offset = offsets[at] - offsets[frame];
                    float px = birth.X + birth.Vx * (at - frame) + offset.X, py = birth.Y + birth.Vy * (at - frame) + offset.Y;
                    if (ParticleMotion.OutsideField(px, py)) { death = at / 60.0; break; }
                }
                particles.Add(death == birth.Death ? birth : birth with { Death = death });
            }
        }
    }

    internal static void BuildBursts(Chart chart, IBeatClock bpm, double duration, Func<string, double, double> get,
        List<DustParticle> particles)
    {
        var events = chart.Mods.Where(e => e.Name == "plaudite_pburst" && e.Proxy == -1)
            .OrderBy(e => e.Beat).ThenBy(e => e.Order)
            .Select(e => new BurstEvent(e.Name, bpm.Time(e.Beat), e.From, e.To, e.Order));
        BurstSchedule.Plaudite(events, duration, chart.Diagnostics.Add, (time, groups, seedBase) =>
        {
            float speed = (float)get("pburstspeed", time);
            for (int group = 0; group < groups; group++)
            {
                uint seed = unchecked(seedBase + (uint)group * 19 + 8191);
                float x = Math.Min(320, MathF.Floor(ParticleMotion.Hash(seed) * 321));
                for (uint i = 0; i < 2; i++)
                {
                    float vy = ParticleMotion.Hash(seed + 1 + i * 3) * .75f * speed;
                    double death = time + 2;
                    if (vy > 0) death = Math.Min(death, time + (Math.Floor(240 / vy) + 1) / 60);
                    else if (vy < 0) death = Math.Min(death, time + (Math.Floor(40 / -vy) + 1) / 60);
                    particles.Add(new DustParticle(time, x, -10, 0, vy, (int)Math.Min(3, ParticleMotion.Hash(seed + 2 + i * 3) * 4), 0, 0, death, true) { SecondChild = i != 0 });
                }
            }
        });
    }

    internal static void BuildSideBursts(Chart chart, IBeatClock bpm, double duration, Func<string, double, double> get,
        Func<double, Vector2> particleOffset, List<DustParticle> particles)
    {
        var events = chart.Mods.Where(e => e.Name is "pburstleft" or "pburstright")
            .OrderBy(e => e.Beat).ThenBy(e => e.Order)
            .Select(e => new BurstEvent(e.Name, bpm.Time(e.Beat), e.From, e.To, e.Order));
        BurstSchedule.Side(events, duration, chart.Diagnostics.Add, (e, groups) =>
        {
            double time = e.Time;
            float speed = (float)get("pburstspeed", time);
            double saturation = get("rainbow",time);
            var born = particleOffset(time);
            for (int group = 0; group < groups; group++)
                for (int i = 0; i < 2; i++)
                {
                    var particle=AmbientDust.SideBirth(time,e.Order,group,i,e.Name=="pburstleft",speed,saturation) with { SecondChild = i != 0 };
                    double death=particle.Death;
                    for (int frame=1;frame<=240;frame++)
                    {
                        double at=time+frame/60d;
                        if(!AmbientDust.TryPose(particle,at,particleOffset(at)-born,out _,out _)) {death=at;break;}
                    }
                    particles.Add(death==particle.Death?particle:particle with {Death=death});
                }
        });
    }

    internal static void BuildObjectParticles(Chart chart, NativeGimmickProfile native, double duration,
        GimmickParticleEmitter emitter, Func<string, double, double> get, List<DustParticle> objectParticles)
    {
        var stream = new ObjectParticleStream();
        int frames = native.Sprites[emitter.Sprite].Frames.Count;
        void Report(string message) => chart.Diagnostics.Add(new("native-gimmick/particles",0,message,true));
        for (int tick=1; tick<=Math.Ceiling(duration*60) && !stream.Exhausted; tick++)
        {
            double time=tick/60d;
            stream.Tick(emitter,frames,time,get(emitter.IntervalMod,time),
                emitter.SaturationMod is {} mod ? get(mod,time) : 0,objectParticles,Report);
        }
    }
}

/// <summary>One authored emitter's 60 Hz counter and source RNG ordinal. Offline stores all births;
/// a live consumer can release expired births without changing the session limit or the next seed.</summary>
internal sealed class ObjectParticleStream
{
    const int LogicTicksPerSecond=60, MaximumObjectParticles=100_000;
    double timer;
    int emissionIndex,total;
    bool invalidIntervalReported;
    public bool Exhausted {get;private set;}

    public void Tick(GimmickParticleEmitter emitter,int frameCount,double time,double interval,
        double birthSaturation,List<DustParticle> objectParticles,Action<string> report)
    {
        if(Exhausted || frameCount<=0) return;
        float saturation=(float)Math.Clamp(birthSaturation,0,1);
        if (!double.IsFinite(interval) || interval <= 0)
        {
            if (!invalidIntervalReported)
                report("Emission interval must be positive; emission pauses while the value is invalid.");
            invalidIntervalReported = true;
            timer = 0;
            return;
        }
        timer++;
        while (timer >= interval)
        {
            if (total + emitter.ParticlesPerEmission > MaximumObjectParticles)
            {
                report("Particle emission exceeds 100000 particles/session; later particles are omitted.");
                Exhausted = true;
                return;
            }
            total += emitter.ParticlesPerEmission;
            timer -= interval;
            uint seed = unchecked((uint)emissionIndex++ * 31 + emitter.Seed);
            float x = MathF.Floor(ParticleMotion.Hash(seed) * (float)(emitter.Width + 1));
            float y = MathF.Floor(ParticleMotion.Hash(seed + 1) * (float)(emitter.Height + 1));
            for (uint index = 0; index < emitter.ParticlesPerEmission; index++)
            {
                uint particle = seed + 2 + index * 5;
                float vx = (ParticleMotion.Hash(particle) * 2 - 1) * (float)emitter.Speed;
                float vy = (ParticleMotion.Hash(particle + 1) * 2 - 1) * (float)emitter.Speed;
                double death = time + emitter.Lifetime;
                for (int step = 1; step <= Math.Ceiling(emitter.Lifetime * LogicTicksPerSecond); step++)
                {
                    float px = x + vx * step, py = y + vy * step;
                    if (px < -emitter.Margin || px > emitter.Width + emitter.Margin
                        || py < -emitter.Margin || py > emitter.Height + emitter.Margin)
                    {
                        death = Math.Min(death, time + step / (double)LogicTicksPerSecond);
                        break;
                    }
                }
                objectParticles.Add(new(time, x, y, vx, vy, Math.Min(frameCount - 1, (int)(ParticleMotion.Hash(particle + 2) * frameCount)),
                    MathF.Floor(ParticleMotion.Hash(particle + 3) * 256) / 255, saturation, death, Life: emitter.Lifetime));
            }
        }
    }
}
