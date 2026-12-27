using KenomaGMK.Core;
using KenomaGMK.Runtime.Particles;
using KenomaGMK.Runtime.Skins;
using KenomaGMK.Runtime.Timeline;

/// <summary>两种换肤锁存边界与冻结中遮罩星体的连续位移。</summary>
internal static class StarSkinChecks
{
    internal static void Run()
    {
        CheckLegacyPresentation();
        double Overlay(double t) => t < .5 ? .5 : t < 1 ? 1 : t < 2 ? 0 : .5;
        var custom = new PartialSkinBlendState(3, true, [2.5], Overlay);
        var native = new PartialSkinBlendState(3, false, [], Overlay);
        if (!custom.Sample(2).Active || custom.Sample(2.5) is not { Time: 2.5, Active: true, Alpha: .5 }
            || !native.Sample(2.6).Direct)
            throw new InvalidDataException("换肤事件与量化透明度的锁存顺序错误。");

        double Get(string name,double t) => name switch
        {
            "starspd_multiplier" or "starspd_low" or "starspd_high" => 1,
            "active_startrans" => t <= .5 || t > 1.5 ? 1 : 0,
            "startrans_alpha" => 6,
            "starspawner_timer" => 1000,
            _ => 0
        };
        var stars = new CustomStarTimeline(Get, message=>throw new InvalidDataException(message), 2, true);
        var first = stars.At(.5,true).Single();
        if (stars.At(1,true).Single() != first || stars.At(1.5,true).Single() != first
            || stars.At(1.5+1d/60,true).Single().Y - first.Y != 1
            || stars.At(1.5+1d/60,true).Single().Alpha >= first.Alpha
            || stars.At(.5,true).Single() != first)
            throw new InvalidDataException("关闭遮罩期间累计了星体行程，或回退结果有变化。");
        Console.WriteLine("PASS Custom stars and skin latch");
    }

    static void CheckLegacyPresentation()
    {
        var chart = new Chart();
        VsmReader.ReplaceModsText(chart, """
            !obj:obj_custom_gimmick
            0,0,linear,_,0.5,chorus_greenleft_overlay,-1
            1,99,inQuad,0,0.5,uimode,-1
            2,99,outQuad,3.6,_,changeskin,-1
            3,99,linear,0,1,bgparticles200,-1
            3,0,linear,_,5,changeskin,-1
            4,0,linear,_,1,uimode,-1
            4,1,linear,0.49,_,uimode,-1
            5,0,linear,_,0,changeskin,-1
            6,0,linear,_,0,bgparticles200,-1
            """, "memory");
        bool Config(string name, bool fallback) => name == "ENABLE_SKIN_CHANGE" || fallback;
        var timeline = new GimmickTimeline(chart, new() { BaseBpm = 60, Config = Config });
        var custom = new CustomTimeline(chart.Mods, timeline.Bpm, 0, 3, 0, Config, chart.Diagnostics.Add);
        foreach (var (time, ui, skin, particles) in new[] {
            (0d, false, 0, false), (1, true, 0, false), (2, true, 4, false), (3, true, 4, true),
            (4, false, 4, true), (5, false, 0, true), (6, false, 0, false), (2, true, 4, false) })
        {
            if ((timeline.LegacyUiAt(time), timeline.CustomSkinAt(time), timeline.LegacyParticlesAt(time)) != (ui, skin, particles) ||
                (custom.LegacyUiAt(time), custom.CustomSkinAt(time), custom.LegacyParticlesAt(time)) != (ui, skin, particles))
                throw new InvalidDataException($"Legacy200 callback state at {time}s");
        }
        if (timeline.End != 6 || chart.Diagnostics.Any(d => d.Error || d.Message.StartsWith("Unsupported mod")) ||
            PartialSkinBlendState.At(timeline, 3) is not { Time: 2, Active: true, Alpha: .5 } ||
            CustomScope.SkinName(timeline.CustomSkinAt(3)) != "legacy200")
            throw new InvalidDataException("Legacy200 callback lifetime, registration or Allison skin refresh");
        var disabled = new GimmickTimeline(chart, new() { BaseBpm = 60 });
        if (!disabled.LegacyUiAt(3) || !disabled.LegacyParticlesAt(3) || disabled.CustomSkinAt(3) != 0)
            throw new InvalidDataException("Only changeskin should be gated");
        var plain = chart.CopyForSession();
        plain.ObjectName = "obj_base_gimmick";
        var ordinary = new GimmickTimeline(plain, new() { BaseBpm = 60, Config = Config });
        if (ordinary.LegacyUiAt(3) || ordinary.LegacyParticlesAt(3) || ordinary.CustomSkinAt(3) != 0)
            throw new InvalidDataException("Legacy200 state leaked into stock timeline");

        var fade = new Chart { ObjectName = "obj_custom_gimmick" };
        foreach (var (beat, enabled) in new[] { (.05, 1), (.08, 1), (.15, 0) })
            fade.Mods.Add(new(beat, 0, "linear", 0, enabled, "uimode", -1, fade.Mods.Count));
        var feedback = new GimmickTimeline(fade, new() { BaseBpm = 60 });
        double expected = Math.Pow(1 - .02 / .25, 3) * Math.Pow(1 - .05 / .25, 3);
        if (Math.Abs(feedback.HitIndicatorAge(0, .2) - .3) > 1e-9 ||
            Math.Abs(feedback.PressBeamAt(0, .03, .1).Width - expected) > 1e-6 ||
            Math.Abs(feedback.HitIndicatorAge(.06, .1) - .08) > 1e-9)
            throw new InvalidDataException("UI flips must preserve age; repeated modes do not restart the beam");
    }
}
