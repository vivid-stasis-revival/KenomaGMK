using System.Numerics;
using KenomaGMK.Core;
using KenomaGMK.Runtime.Definitions;
using KenomaGMK.Runtime.Profiles;

namespace KenomaGMK.Runtime.Particles;

/// <summary>烘焙好的演出/环境/爆发粒子（320×180 逻辑空间，速度为每 60 Hz tick 位移）。</summary>
public sealed record DustParticle(double Time, float X, float Y, float Vx, float Vy, int Frame, float Hue, float Saturation,
    double Death, bool Burst = false, double Life = 2, bool FollowPower = false);

/// <summary>公共背景尘埃、pburstleft/pburstright、plaudite_pburst 及声明式粒子发射器的 60 Hz 预计算。</summary>
internal static class AmbientParticleBuilder
{
    const int LogicTicksPerSecond = 60;
    const int MaximumObjectParticles = 100_000;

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
            uint n = (uint)(frame * 19 + 271);
            float x = MathF.Floor(ParticleMotion.Hash(n) * 321), y = MathF.Floor(ParticleMotion.Hash(n + 1) * 181);
            for (uint i = 0; i < 2; i++)
            {
                uint seed = n + 2 + i * 5;
                float vx = (ParticleMotion.Hash(seed) * 2 - 1) * 1.5f, vy = (ParticleMotion.Hash(seed + 1) * 2 - 1) * 1.5f;
                double death = t + 2;
                for (int at = frame + 1; at <= Math.Min(frame + 120, frames); at++)
                {
                    var offset = offsets[at] - offsets[frame];
                    float px = x + vx * (at - frame) + offset.X, py = y + vy * (at - frame) + offset.Y;
                    if (ParticleMotion.OutsideField(px, py)) { death = at / 60.0; break; }
                }
                particles.Add(new(t, x, y, vx, vy, DiamondFrame(ParticleMotion.Hash(seed + 2)),
                    MathF.Floor(ParticleMotion.Hash(seed + 3) * 256) / 255f,
                    (float)Math.Clamp(get("rainbow", t), 0, 1), death));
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
                    particles.Add(new(time, x, -10, 0, vy, (int)Math.Min(3, ParticleMotion.Hash(seed + 2 + i * 3) * 4), 0, 0, death, true));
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
            float x = e.Name == "pburstleft" ? 130 : 190, dir = e.Name == "pburstleft" ? -1 : 1;
            float speed = (float)get("pburstspeed", time);
            for (int group = 0; group < groups; group++)
            {
                uint seed = unchecked((uint)e.Order * 3011 + (uint)group * 23 + 1717);
                float y = MathF.Floor(ParticleMotion.Hash(seed) * 281) - 50;
                float power = dir * 1.5f * (3 + ParticleMotion.Hash(seed + 1) * 2) * speed;
                for (uint i = 0; i < 2; i++)
                {
                    float vx = ParticleMotion.Hash(seed + 2 + i * 2) * .5f * power;
                    double death = time + 4;
                    float hue = MathF.Floor(ParticleMotion.Hash(seed + 4 + i * 2) * 256) / 255f;
                    float saturation = (float)Math.Clamp(get("rainbow", time), 0, 1);
                    var born = particleOffset(time);
                    for (int frame = 1; frame <= 240; frame++)
                    {
                        double at = time + frame / 60.0;
                        var offset = particleOffset(at) - born;
                        if (ParticleMotion.OutsideField(x + vx * frame + offset.X, y + offset.Y)) { death = at; break; }
                    }
                    particles.Add(new(time, x, y, vx, 0, (int)Math.Min(3, ParticleMotion.Hash(seed + 3 + i * 2) * 4),
                        hue, saturation, death, true, 4, true));
                }
            }
        });
    }

    internal static void BuildObjectParticles(Chart chart, NativeGimmickProfile native, double duration,
        GimmickParticleEmitter emitter, Func<string, double, double> get, List<DustParticle> objectParticles)
    {
        double timer = 0;
        int emissionIndex = 0;
        bool invalidIntervalReported = false;
        int frameCount = native.Sprites[emitter.Sprite].Frames.Count;
        for (int tick = 1; tick <= Math.Ceiling(duration * LogicTicksPerSecond); tick++)
        {
            double time = tick / (double)LogicTicksPerSecond;
            double interval = get(emitter.IntervalMod, time);
            if (!double.IsFinite(interval) || interval <= 0)
            {
                if (!invalidIntervalReported)
                    chart.Diagnostics.Add(new("native-gimmick/particles", 0,
                        "Emission interval must be positive; emission pauses while the value is invalid.", true));
                invalidIntervalReported = true;
                timer = 0;
                continue;
            }
            timer++;
            while (timer >= interval)
            {
                if (objectParticles.Count + emitter.ParticlesPerEmission > MaximumObjectParticles)
                {
                    chart.Diagnostics.Add(new("native-gimmick/particles", 0,
                        "Particle emission exceeds 100000 particles/session; later particles are omitted.", true));
                    return;
                }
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
                    float saturation = emitter.SaturationMod == null ? 0 : (float)Math.Clamp(get(emitter.SaturationMod, time), 0, 1);
                    objectParticles.Add(new(time, x, y, vx, vy, Math.Min(frameCount - 1, (int)(ParticleMotion.Hash(particle + 2) * frameCount)),
                        MathF.Floor(ParticleMotion.Hash(particle + 3) * 256) / 255, saturation, death, Life: emitter.Lifetime));
                }
            }
        }
    }
}
