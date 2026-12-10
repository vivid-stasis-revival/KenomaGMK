using System.Globalization;
using KenomaGMK.Core;
using KenomaGMK.Graphics;
using KenomaGMK.Graphics.Scene;
using KenomaGMK.Runtime.Definitions;
using KenomaGMK.Runtime.Particles;
using KenomaGMK.Runtime.Timeline;

namespace KenomaGMK.Runtime.Behaviors;

/// <summary>
/// 离线预烘焙时间轴状态（<see cref="MaskedStarFieldState"/>、<see cref="SideStarFieldState"/>、
/// <see cref="LayeredParticlesState"/> 等）向 <see cref="NativeBehaviorEmitter"/> 与 <see cref="NativeEffectEvent"/> 的公共桥接。
/// </summary>
public static class NativeOfflineBehaviorEmitter
{
    public static NativeEffectEvent[] ToEffectEvents(IReadOnlyList<CustomTimeline.Callback> callbacks)
    {
        if (callbacks.Count == 0) return [];
        var events = new NativeEffectEvent[callbacks.Count];
        for (int i = 0; i < callbacks.Count; i++)
        {
            var cb = callbacks[i];
            int order = cb.SourceOrder >= 0 ? cb.SourceOrder : cb.Index;
            events[i] = new(cb.Name, cb.Time * 1000.0, 0, 0, cb.Value, 1, order);
        }
        return events;
    }

    public static void EmitMaskedStarFieldBehindMask(
        MaskedStarFieldState state,
        GimmickDefinition? definition,
        GimmickTimeline timeline,
        double time,
        List<NativeSpriteCommand> sprites,
        List<NativeRectCommand> rects)
    {
        double qTime = Math.Floor(Math.Max(0, time) * 60 + 1e-8) / 60.0;
        int nowTick = Math.Max(0, (int)Math.Floor(qTime * 60 + 1e-8));
        var checker = state.CheckerAt(qTime);
        int order = 10000;
        double checkerAlpha = timeline.Get("lasthours_checker_alpha", qTime);
        if (checker != null && checkerAlpha > 0)
        {
            for (int y = 0; y < 22; y++)
                for (int x = 0; x < 40; x++)
                    if (checker.Pixels[x + y * 40])
                        NativeBehaviorEmitter.AddRect(rects, ref order, x * 8, y * 8, 8, 8, 255, checkerAlpha, GimmickStages.BehindMask);
        }

        int firstRect = MaskedStarFieldState.FirstBornAtOrAfter(state.CenterRects, nowTick - 60, static r => r.Birth);
        var specs = definition?.Sprites;
        for (int i = firstRect; i < state.CenterRects.Count; i++)
        {
            var r = state.CenterRects[i];
            if (r.Birth > nowTick) break;
            double age = qTime - r.Birth / 60.0;
            if (age < 0 || age >= 1) continue;
            double e = NativeBehaviorEmitter.OutExpo(age), w = 161 * e, h = 91 * e;
            int frame = (int)Math.Round(1 + 4 * (1 - e), MidpointRounding.ToEven);
            string spriteName = r.Red ? "sp_sc_centerrect_red" : "sp_sc_centerrect_black";
            if (specs != null && specs.TryGetValue(spriteName, out var sp) && sp.EffectiveFrameCount > 0)
                frame = Math.Clamp(frame, 0, sp.EffectiveFrameCount - 1);
            NativeBehaviorEmitter.AddBox(sprites, specs, ref order, spriteName, 160 - w, 90 - h, w * 2, h * 2,
                frame: frame, stage: GimmickStages.BehindMask);
        }
    }

    public static void EmitMaskedStarFieldMaskObjects(
        MaskedStarFieldState state,
        double time,
        List<NativeSpriteCommand> sprites,
        List<NativeLineCommand> lines)
    {
        double qTime = Math.Floor(Math.Max(0, time) * 60 + 1e-8) / 60.0;
        int nowTick = Math.Max(0, (int)Math.Floor(qTime * 60 + 1e-8));
        int order = 11000;

        int firstStar = MaskedStarFieldState.FirstBornAtOrAfter(state.Stars, nowTick - 240, static s => s.Birth);
        for (int i = firstStar; i < state.Stars.Count; i++)
        {
            var star = state.Stars[i];
            if (star.Birth > nowTick) break;
            double age = qTime - star.Birth / 60.0;
            double alpha = MaskedStarFieldState.StarAlpha(star, qTime);
            if (age < 0 || qTime * 60 >= star.Death || alpha <= 0) continue;
            double move = star.Intro ? 0 : state.StarDisplacement(star, qTime);
            double x = star.X, y = star.Y + move, angle = star.InitialAngle + move * 4;
            NativeBehaviorEmitter.AddSprite(sprites, ref order, "sp_sc_firework_star", x, y,
                alpha: alpha, angle: angle, stage: GimmickStages.Mask);
            if (star.Intro)
            {
                double scale = 1.5 - .5 * NativeBehaviorEmitter.Clamp01(age / .5);
                NativeBehaviorEmitter.AddSprite(sprites, ref order, "sp_sc_firework_star", x, y,
                    scale, scale, alpha * .5, angle: angle, stage: GimmickStages.Mask);
            }
        }

        int firstSlash = MaskedStarFieldState.FirstBornAtOrAfter(state.Slashes, nowTick - 60, static s => s.Birth);
        for (int i = firstSlash; i < state.Slashes.Count; i++)
        {
            var slash = state.Slashes[i];
            if (slash.Birth > nowTick) break;
            double age = qTime - slash.Birth / 60.0;
            if (age < 0 || age >= 1) continue;
            float w = (float)(12 * Math.Pow(1 - age, 2));
            if (w > 0)
                lines.Add(new(new((float)slash.TopX, -10), new((float)slash.BottomX, 190), w, 0xFFFFFF, 1, GimmickStages.Mask)
                { DrawOrder = ++order });
        }

        int firstFw = MaskedStarFieldState.FirstBornAtOrAfter(state.Fireworks, nowTick - 22, static f => f.Birth);
        for (int i = firstFw; i < state.Fireworks.Count; i++)
        {
            var fw = state.Fireworks[i];
            if (fw.Birth > nowTick) break;
            double age = qTime - fw.Birth / 60.0;
            if (age < 0 || qTime * 60 >= fw.Burst) continue;
            double t = NativeBehaviorEmitter.Clamp01(age / .34), quad = t * (2 - t);
            NativeBehaviorEmitter.AddSprite(sprites, ref order, "sp_sc_firework_star", fw.X,
                190 + (fw.EndpointY - 190) * quad, 2 - quad, 2 - quad, angle: 360 * quad, stage: GimmickStages.MaskInvert);
        }

        int firstFrag = MaskedStarFieldState.FirstBornAtOrAfter(state.Fragments, nowTick - 240, static p => p.Birth);
        for (int i = firstFrag; i < state.Fragments.Count; i++)
        {
            var frag = state.Fragments[i];
            if (frag.Birth > nowTick) break;
            double age = qTime - frag.Birth / 60.0;
            if (age < 0 || qTime * 60 >= frag.Death) continue;
            double dist = MaskedStarFieldState.FragmentDistance(age, frag.Speed);
            double x = frag.X + Math.Cos(frag.Direction) * dist;
            double y = frag.Y - Math.Sin(frag.Direction) * dist + MaskedStarFieldState.FragmentGravity(age);
            NativeBehaviorEmitter.AddSprite(sprites, ref order, "sp_sc_firework_particle", x, y,
                frame: frag.Frame, stage: GimmickStages.MaskInvert);
        }
    }

    public static void EmitMaskedStarFieldLateDust(
        DirectionalDustTimeline state,
        double time,
        List<NativeSpriteCommand> sprites)
    {
        int tick = Math.Max(0, (int)Math.Floor(time * 60 + 1e-8));
        int order = 12000;
        foreach (var dust in state.Diamonds)
        {
            if (dust.Birth > tick) break;
            if (dust.Death <= tick) continue;
            var pos = state.PositionAt(dust, tick);
            NativeBehaviorEmitter.AddSprite(sprites, ref order, "pt_diamonddust", pos.X, pos.Y,
                frame: dust.Frame, stage: GimmickStages.SceneInvert);
        }
    }

    public static void EmitLayeredParticles(
        LayeredParticlesState state,
        GimmickBehaviorDefinition? behavior,
        GimmickTimeline timeline,
        IReadOnlyList<NativeEffectEvent> events,
        double time,
        bool emitBackgroundParticles,
        bool emitForegroundParticles,
        bool emitSlashes,
        bool emitEnding,
        List<NativeSpriteCommand> sprites,
        List<NativeRectCommand> rects,
        List<NativeLineCommand> lines)
    {
        int order = 13000;
        var visibleDust = new List<NativeBehaviorEmitter.PlauditeDustPose>();
        if (emitBackgroundParticles || emitForegroundParticles)
        {
            var currentOffset = timeline.ParticleOffset(time);
            void Collect(List<DustParticle> source)
            {
                for (int i = SortedSearch.LowerBound(source, time - 4, static p => p.Time); i < source.Count && source[i].Time <= time; i++)
                {
                    var p = source[i];
                    if (p.Time > time || time >= p.Death || !p.Burst && p.Time >= state.EndingTime) continue;
                    var colorState = state.ParticleState(p.Time, time);
                    if (colorState.Front ? !emitForegroundParticles : !emitBackgroundParticles) continue;
                    double age = time - p.Time;
                    var offset = currentOffset - timeline.ParticleOffset(p.Time);
                    double x = p.X + p.Vx * age * 60 + offset.X;
                    double y = p.Y + p.Vy * age * 60 + offset.Y;
                    visibleDust.Add(new(x, y, 1 - age / p.Life, p.Frame, p.Hue, colorState.Red, colorState.Front));
                }
            }
            Collect(timeline.Particles);
            Collect(state.Bursts);
        }

        double rainbow = NativeBehaviorEmitter.Clamp01(timeline.Get("rainbow", time));
        double invertAlpha = timeline.Get("plaudite_sect7bg", time);
        foreach (var p in visibleDust)
        {
            string stage = p.Front ? GimmickStages.AfterJacket : GimmickStages.Background;
            NativeBehaviorEmitter.AddSprite(sprites, ref order, "pt_diamonddust", p.X, p.Y, alpha: p.Alpha, frame: p.Frame,
                colorBgr: p.Red ? 255 : Color.HsvToBgr(p.Hue, rainbow), stage: stage);
            NativeBehaviorEmitter.AddSprite(sprites, ref order, "pt_invertdiamond", p.X, p.Y, alpha: invertAlpha, frame: p.Frame, stage: stage);
        }

        if (emitSlashes)
        {
            foreach (var e in events)
            {
                double age = time - e.TimeMs / 1000.0;
                if (age < 0 || age >= 1) continue;
                if (e.Name is "plaudite_slash_saturday" or "plaudite_slash_dawn" or "plaudite_slash_neutral")
                {
                    uint seed = unchecked((uint)e.SourceOrder * 65537 + 9127);
                    lines.Add(new(
                        new(-6, (float)(ParticleMotion.Hash(seed) * 180)),
                        new(326, (float)(ParticleMotion.Hash(seed + 1) * 180)),
                        (float)(12 * Math.Pow(1 - age, 2)),
                        e.Name == "plaudite_slash_saturday" ? 14418175u : e.Name == "plaudite_slash_dawn" ? 16711731u : 0,
                        1,
                        e.Name == "plaudite_slash_neutral" ? GimmickStages.AfterJacket : GimmickStages.Background,
                        e.Name == "plaudite_slash_neutral" ? "alpha" : "inverse-destination-zero")
                    { DrawOrder = ++order });
                }
            }
        }

        if (emitEnding)
        {
            foreach (var e in events)
            {
                double age = time - e.TimeMs / 1000.0;
                if (e.Name != "plaudite_ending_event" || age < 0 || age >= 7) continue;
                double eased = NativeBehaviorEmitter.OutExpo(age / 4), alpha = age < 3 ? 1 : 1 - (age - 3) / 4;
                NativeBehaviorEmitter.AddSprite(sprites, ref order, "sp_plaudite_finalplay1", 114 - 45 * eased, 6 * eased, alpha: alpha, stage: GimmickStages.Gui);
                NativeBehaviorEmitter.AddSprite(sprites, ref order, "sp_plaudite_finalplay2", 114 + 37 * eased, 82 - 5 * eased, alpha: alpha, stage: GimmickStages.Gui);
            }
            if (time >= state.EndingTime)
            {
                NativeBehaviorEmitter.AddRect(rects, ref order, 0, 0, 320, 180, 0xFFFFFF, 1, GimmickStages.Scene);
                double age = time - state.EndingTime;
                if (age < 2)
                    lines.Add(new(new(-8, 109), new(328, 65), (float)(12 * Math.Pow(1 - age / 2, 2)), 0, 1, GimmickStages.Scene)
                    { DrawOrder = ++order });
            }
            double transition = Math.Max(behavior?.Number("transitionTime", 0) ?? 0, timeline.SequenceTriggerTime("setup_co_end")) + 1;
            if (time >= transition)
            {
                double age = NativeBehaviorEmitter.Clamp01(time - transition);
                NativeBehaviorEmitter.AddSprite(sprites, ref order, "sp_transition_diamond", 160, 90,
                    1 + 319 * (1 - Math.Pow(1 - age, 2)), 1 + 179 * (1 - Math.Pow(1 - age, 2)),
                    stage: GimmickStages.Cover, angle: 360 * NativeBehaviorEmitter.OutExpo(age));
            }
        }
    }

    public static void EmitSpriteDialogueForeground(
        SpriteDialogueState state,
        GimmickDefinition definition,
        GimmickTimeline timeline,
        double time,
        List<NativeSpriteCommand> sprites)
    {
        int order = 14000;
        var cubes = new List<NativeBehaviorEmitter.PictureCubePose>();
        if (time < state.CubeDeath)
        {
            foreach (var batch in state.CubeBatches)
            {
                if (batch.Time > time) break;
                for (int i = 0; i < batch.Count; i++)
                {
                    uint seed = unchecked(batch.Seed + (uint)i * 29);
                    double x = ParticleMotion.Hash(seed) * 320, y = ParticleMotion.Hash(seed + 1) * 180;
                    for (int p = 0; p < 4; p++)
                        cubes.Add(new(x + p % 2, y + p / 2, Math.Min(2, (int)(ParticleMotion.Hash(seed + 2 + (uint)p) * 3))));
                }
            }
        }
        int firstPulse = SortedSearch.LowerBound(state.Pulses, time - 1.0 / 3, static x => x);
        var pulses = new List<double>();
        for (int i = firstPulse; i < state.Pulses.Count && state.Pulses[i] <= time; i++)
            pulses.Add(time - state.Pulses[i]);

        NativeBehaviorEmitter.EmitSpriteDialogue(definition, name => timeline.Get(name, time),
            false, 0, pulses, cubes, sprites, ref order);
        // 离线前景不重复发射 sp_pictured_2_pics（它在背景层单独提交）。
        sprites.RemoveAll(static s => s.Stage == GimmickStages.Background && s.Sprite == "sp_pictured_2_pics");
    }
}
