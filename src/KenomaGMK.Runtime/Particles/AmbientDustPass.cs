using System.Numerics;
using KenomaGMK.Core;
using KenomaGMK.Graphics;
using KenomaGMK.Runtime.Timeline;

namespace KenomaGMK.Runtime.Particles;

public enum DustDensity { Off, OneChild, BothChildren }

public readonly record struct AmbientDustDraw(Vector2 Position, int Frame, bool Legacy, Color Tint, double Opacity, double HaloOpacity)
{
    public Rect Bounds => new(Position.X - 4, Position.Y - 4, 9, 9);
    public string Sprite => Legacy ? JudgmentEffectEmitter.LegacyDiamondDustSprite : "pt_diamonddust";
}

/// <summary>One allocation-free sample of the ambient dust stream. Both jacket bands
/// share the same clock, sibling selection, displacement integral, tint and fade.</summary>
public readonly struct AmbientDustPass
{
    readonly GimmickTimeline timeline;
    readonly double time, alpha, glow;
    readonly Vector2 power;
    readonly DustDensity density;
    readonly bool legacy, splitBursts;
    readonly int first;

    // Editor display values are OFF/FULL/LOW, not the four replay option labels.
    public static DustDensity FromPreviewDivisor(int divisor) => divisor switch
    {
        <= 0 => DustDensity.Off, >= 3 => DustDensity.OneChild, _ => DustDensity.BothChildren
    };

    // 6222 o_songgameplay_particlesystem: repeat(1 + 1 / op_bgparticles).
    // Moderate (1.5) still emits two children; Minimal (1.333...) emits one.
    public static DustDensity FromReplayDensity(int option) => option switch
    {
        0 => DustDensity.Off, 3 => DustDensity.OneChild, _ => DustDensity.BothChildren
    };

    public AmbientDustPass(GimmickTimeline timeline, double time, DustDensity density, bool legacyAvailable,
        bool softwareHalo, bool ambientEnabled = true)
    {
        this.timeline = timeline;
        this.time = time;
        first = timeline.Particles.Count;
        if (density == DustDensity.Off || first == 0 || timeline.Native?.HasBehavior("jacket-particles") == true) return;
        this.density = density;
        first = SortedSearch.LowerBound(timeline.Particles, time - 4, static p => p.Time);
        power = timeline.ParticleOffset(time);
        alpha = ambientEnabled ? timeline.Get("particle_alpha", time) : 0;
        glow = softwareHalo ? Math.Clamp(timeline.Get("fx_particleglow", time), 0, 2) : 0;
        legacy = legacyAvailable && timeline.LegacyParticlesAt(time);
        splitBursts = timeline.Native?.Data?.BurstAfterJacket == true;
    }

    public Band At(bool afterJacket) => new(this, afterJacket);

    public struct Band
    {
        readonly AmbientDustPass pass;
        readonly bool after;
        int index;
        public AmbientDustDraw Current { get; private set; }
        internal Band(in AmbientDustPass pass, bool after)
        {
            this.pass = pass;
            this.after = after;
            index = after && !pass.splitBursts ? pass.timeline.Particles.Count : pass.first;
        }
        public readonly Band GetEnumerator() => this;
        public bool MoveNext()
        {
            var particles = pass.timeline.Particles;
            while (index < particles.Count && particles[index].Time <= pass.time)
            {
                var p = particles[index++];
                if ((pass.density == DustDensity.OneChild && p.SecondChild) ||
                    after != (p.Burst && pass.splitBursts) || pass.time >= p.Death ||
                    (!p.Burst && pass.alpha <= 0)) continue;
                var offset = p.Burst && !p.FollowPower ? Vector2.Zero : pass.power - pass.timeline.ParticleOffset(p.Time);
                if (!AmbientDust.TryPose(p, pass.time, offset, out var pos, out var fade)) continue;
                double opacity = (p.Burst ? 1 : pass.alpha) * fade;
                Current = new(pos, p.Frame, pass.legacy, Color.Hsv(p.Hue, p.Saturation), opacity, opacity * pass.glow);
                return true;
            }
            return false;
        }
    }
}
