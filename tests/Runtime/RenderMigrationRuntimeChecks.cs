using KenomaGMK.Core;
using KenomaGMK.Graphics;
using KenomaGMK.Graphics.Scene;
using KenomaGMK.Runtime.Definitions;
using KenomaGMK.Runtime.Effects;
using KenomaGMK.Runtime.Particles;
using KenomaGMK.Runtime.Sequence;
using KenomaGMK.Runtime.Timeline;

internal static class RenderMigrationRuntimeChecks
{
    public static void Run()
    {
        NoteFrameChecks.Run();
        CheckJudgmentEffects();
        CheckLaneBeamSampler();
        CheckPlayfieldAndProxyPolicies();
        Console.WriteLine("PASS RenderMigrationRuntimeChecks: JudgmentEffectEmitter, LaneBeamSampler, PlayfieldOverlayPlan & FrameBinding.EvaluateProxyPass");
    }

    static void Check(bool ok, string msg)
    {
        if (!ok) throw new InvalidOperationException("RenderMigrationRuntimeChecks: " + msg);
    }

    static GimmickTimeline MakeTimeline(string objectName = "obj_custom_gimmick", params ModEvent[] mods)
    {
        var chart = new Chart { ObjectName = objectName };
        foreach (var m in mods) chart.Mods.Add(m);
        return new GimmickTimeline(chart, new GimmickTimeline.Options { Duration = 10, BaseBpm = 120, ScrollSpeed = 3 });
    }

    static void CheckJudgmentEffects()
    {
        var timeline = MakeTimeline("obj_custom_gimmick",
            new ModEvent(0, 0, "linear", 0, 0, "hide_combo", -1, 0),
            new ModEvent(4, 0, "linear", 1, 1, "hide_combo", -1, 1));
        var cmds = new List<JudgmentDrawCommand>();
        var sink = new JudgmentCommandListSink(cmds);

        // 1. Mine is always filtered out
        var mine = new ScoreState.Hit(1.0, 1, ScoreState.HitKind.Mine, 0);
        JudgmentEffectEmitter.EmitHit(timeline, mine, 0, 1.05, 0, true, false, false, false, ref sink);
        Check(cmds.Count == 0, "Mine must not emit judgment effects");

        // 2. HoldTick respects includeHoldTicks and emits only 2 dust clusters (8 sprites, no indicator/note particles)
        var holdTick = new ScoreState.Hit(1.0, 2, ScoreState.HitKind.HoldTick, -500);
        JudgmentEffectEmitter.EmitHit(timeline, holdTick, 0, 1.05, 0, includeHoldTicks: false, false, false, false, ref sink);
        Check(cmds.Count == 0, "HoldTick suppressed when includeHoldTicks=false");
        JudgmentEffectEmitter.EmitHit(timeline, holdTick, 2, 1.05, 0, includeHoldTicks: true, false, false, false, ref sink);
        Check(cmds.Count == 8 && cmds.All(c => !c.IsFill && c.SpriteKind == JudgmentSpriteKind.DiamondDust && c.Color.G == 1f && c.Color.R == 0f),
            "HoldTick emits 2x4 tinted diamond dust with no indicator");

        // 3. Normal note at initial (age=0), mid (age=0.05), late (age=0.25), expired (age=0.5)
        var normal = new ScoreState.Hit(1.0, 0, ScoreState.HitKind.Note, 0);
        cmds.Clear();
        JudgmentEffectEmitter.EmitHit(timeline, normal, 0, 1.0, 0, true, false, false, false, ref sink);
        // At age=0, y2==y1 so only 2 horizontal indicator bars + 2*7 note particles + 2*4 dust = 24
        Check(cmds.Count(c => c.IsFill) == 2 && cmds.Count(c => !c.IsFill && c.SpriteKind == JudgmentSpriteKind.NoteParticle) == 14
            && cmds.Count(c => !c.IsFill && c.SpriteKind == JudgmentSpriteKind.DiamondDust) == 8, "Normal hit age=0 counts");

        cmds.Clear();
        JudgmentEffectEmitter.EmitHit(timeline, normal, 1, 1.05, 0, true, false, false, false, ref sink);
        Check(cmds.Count(c => c.IsFill) == 4 && cmds.Count(c => !c.IsFill && c.SpriteKind == JudgmentSpriteKind.NoteParticle) == 14
            && cmds.Count(c => !c.IsFill && c.SpriteKind == JudgmentSpriteKind.DiamondDust) == 8, "Normal hit age=0.05 counts");

        cmds.Clear();
        JudgmentEffectEmitter.EmitHit(timeline, normal, 3, 1.30, 0, true, false, false, false, ref sink);
        // At age=0.30 (72 frames): note particles expired (>50), dust expired (0.8 - 72/75 < 0), indicator still alive (<0.5)
        Check(cmds.Count == 4 && cmds.All(c => c.IsFill && c.Color.G == 1f && c.Color.B == 1f && c.Color.A > 0f && c.Color.A < 1f),
            "Normal hit age=0.30 only fading indicator remains");

        cmds.Clear();
        JudgmentEffectEmitter.EmitHit(timeline, normal, 4, 1.50, 0, true, false, false, false, ref sink);
        Check(cmds.Count == 0, "Normal hit age=0.50 fully expired");

        // 4. Wide note (3 note particle clusters = 21 + 2 dust bursts = 8 + 4 indicator fills = 33) across lanes 4, 5, 6
        foreach (int wideLane in new[] { 4, 5, 6 })
        {
            cmds.Clear();
            var wide = new ScoreState.Hit(1.0, wideLane, ScoreState.HitKind.Wide, 0);
            JudgmentEffectEmitter.EmitHit(timeline, wide, 0, 1.05, 0, true, false, false, false, ref sink);
            Check(cmds.Count(c => c.IsFill) == 4
                && cmds.Count(c => !c.IsFill && c.SpriteKind == JudgmentSpriteKind.NoteParticle) == 21
                && cmds.Count(c => !c.IsFill && c.SpriteKind == JudgmentSpriteKind.DiamondDust) == 8,
                $"Wide hit lane {wideLane} counts");
        }

        // 5. Legacy two-pass split & tier-2 magenta indicator + 2-particle white dust at 120Hz
        cmds.Clear();
        JudgmentEffectEmitter.EmitHit(timeline, normal, 2, 1.05, 0, true, legacy: true, particlesOnly: false, useLegacyTransitions: false, ref sink);
        Check(cmds.Count == 4 && cmds.All(c => c.IsFill && c.Color.R == 1f && c.Color.G == 0f && c.Color.B == 1f),
            "Legacy pass 1 emits only magenta GREAT indicator");

        cmds.Clear();
        JudgmentEffectEmitter.EmitHit(timeline, normal, 2, 1.05, 0, true, legacy: true, particlesOnly: true, useLegacyTransitions: false, ref sink);
        Check(cmds.Count(c => c.IsFill) == 0
            && cmds.Count(c => !c.IsFill && c.SpriteKind == JudgmentSpriteKind.NoteParticle && c.Legacy) == 14
            && cmds.Count(c => !c.IsFill && c.SpriteKind == JudgmentSpriteKind.DiamondDust && c.Legacy && c.Color.R == 1f && c.Color.G == 1f && c.Color.B == 1f) == 4,
            "Legacy pass 2 emits 14 note particles + 4 white legacy dust");

        // 6. Combo dust respects hide_combo at hitTime (not current time)
        cmds.Clear();
        JudgmentEffectEmitter.EmitComboDustHit(timeline, hitTime: 1.95, time: 2.02, offset: 18f, ref sink); // hide_combo=0 at 1.95, 1 at 2.0
        Check(cmds.Count == 8 && cmds.All(c => !c.IsFill && c.SpriteKind == JudgmentSpriteKind.DiamondDust && c.Color.R == 1f),
            "Combo dust emitted when hide_combo=0 at birth");
        cmds.Clear();
        JudgmentEffectEmitter.EmitComboDustHit(timeline, hitTime: 2.05, time: 2.08, offset: 18f, ref sink); // hide_combo=1 at 2.05
        Check(cmds.Count == 0, "Combo dust suppressed when hide_combo=1 at birth");
    }

    static void CheckLaneBeamSampler()
    {
        var chart = new Chart { ObjectName = "obj_custom_gimmick" };
        chart.Notes.Add(new(1.0, 2, 2, 2.0, Note.EmptyExtra)); // hold lane 2
        chart.Notes.Add(new(3.0, 1, 0, 3.0, Note.EmptyExtra)); // wide lane 0 -> lanes 0 & 1
        chart.Notes.Add(new(0.4, 6, 2, 0.4, Note.EmptyExtra)); // mine -> ignored
        chart.Notes.Add(new(5.0, 2, 1, 4.0, Note.EmptyExtra)); // reversed hold -> tap at 5.0
        var bpm = new BpmMap(chart, 120, 0);
        var index = new NoteIndex(chart.Notes, bpm);

        Span<(float Width, float Height)> beams = stackalloc (float, float)[4];
        LaneBeamSampler.SampleFromNotes(index, 1.03125, beams);
        Check(beams[2] == (1f, .875f), "Sampler cubic rise");
        LaneBeamSampler.SampleFromNotes(index, 1.9, beams);
        Check(beams[2] == (1f, 1f), "Sampler hold sustain");
        LaneBeamSampler.SampleFromNotes(index, 2.125, beams);
        Check(beams[2] == (.125f, 1f), "Sampler release decay");
        LaneBeamSampler.SampleFromNotes(index, 3.0625, beams);
        Check(beams[0].Width == 1f && beams[1].Width == 1f && beams[2].Width == 0f, "Sampler wide mapping");
        LaneBeamSampler.SampleFromNotes(index, 0.5, beams);
        Check(beams[2].Width == 0f, "Sampler ignores mine");
        LaneBeamSampler.SampleFromNotes(index, 4.05, beams);
        Check(beams[1].Width == 0f, "Sampler reversed hold ignores early end");
        LaneBeamSampler.SampleFromNotes(index, 5.02, beams);
        Check(beams[1].Width == 1f && beams[1].Height > 0f, "Sampler reversed hold taps at head");

        // End-to-end EvaluateQuads with intervals & chorus_greenleft_overlay
        var timeline = MakeTimeline("obj_custom_gimmick",
            new ModEvent(0, 0, "linear", 1, 1, "chorus_greenleft_overlay", -1, 0));
        Span<LanePressInterval> keys = stackalloc LanePressInterval[4];
        keys[0] = new(1.0, 2.0);
        keys[1] = new(double.NegativeInfinity, double.NegativeInfinity);
        keys[2] = new(1.0, 2.0);
        keys[3] = new(double.NegativeInfinity, double.NegativeInfinity);
        Span<LaneBeamQuad> quads = stackalloc LaneBeamQuad[4];
        int count = LaneBeamSampler.EvaluateQuads(timeline, index, 1.5, 1.0, 1.0, legacy: false, legacyAssetsAvailable: true, keys, quads);
        Check(count == 2 && quads[0].Lane == 0 && quads[0].Color.G == 1f && quads[1].Lane == 2 && quads[1].Color.R == 1f,
            "EvaluateQuads interval + greenleft");
    }

    static void CheckPlayfieldAndProxyPolicies()
    {
        // Custom gimmick
        var customPlan = NativeSequenceEmitter.EvaluatePlayfieldOverlays(
            "obj_custom_gimmick", null, RenderPipeline.ProxyBoundary.BeforeRoom, hasProxyEvents: true,
            drawNotes: true, legacyUi: false, hasFixedJudgmentStage: false, laneBeamOpacity: 0.5,
            mod: name => name is "bgalph" or "holdoverlayalpha" ? 1 : 0);
        Check(customPlan.DrawCustomDfFlashes && customPlan.DrawPlayfieldSubtitles && !customPlan.DrawWorldSubtitles
            && customPlan.DrawModernLaneBeams && !customPlan.DrawLegacyLaneBeams && !customPlan.DrawCommonWhiteFlash
            && customPlan.DrawPressedHolds && customPlan.DrawHitFeedback, "Custom playfield plan");

        // Native gimmick with ReplaceJudgmentOverlay, PlayfieldLayerDepth, and target-track
        var nativeDef = new GimmickDefinition
        {
            ObjectName = "obj_test_native",
            ReplaceJudgmentOverlay = true,
            ApplicationProxy = false,
            PlayfieldLayerDepth = 497,
            Behaviors = [new GimmickBehaviorDefinition { Type = "target-track" }]
        };
        var nativePlan = NativeSequenceEmitter.EvaluatePlayfieldOverlays(
            "obj_test_native", nativeDef, RenderPipeline.ProxyBoundary.Field, hasProxyEvents: true,
            drawNotes: true, legacyUi: false, hasFixedJudgmentStage: false, laneBeamOpacity: 0,
            mod: name => name == "bgalph" ? 1 : 0);
        Check(nativePlan.SplitFieldForFixedJudgment && nativePlan.DrawFixedJudgmentStage && nativePlan.SplitFixedJudgmentUsesProxy
            && !nativePlan.DrawHoldOverlay && nativePlan.AfterRailsRoomLayerMaxDepth == 497
            && nativePlan.WorldBackgroundRoomLayerMinDepth == 497
            && !nativePlan.DrawFixedJudgmentStars && nativePlan.DrawWorldBackgroundStars
            && !nativePlan.DrawCustomDfFlashes && !nativePlan.DrawPlayfieldSubtitles && nativePlan.DrawWorldSubtitles
            && !nativePlan.DrawModernLaneBeams && nativePlan.DrawCommonWhiteFlash, "Native FixedJudgment + PlayfieldLayerDepth + target-track plan");

        // ProxyPassPolicy
        var customProxy = FrameBinding.EvaluateProxyPass("obj_custom_gimmick", null);
        Check(customProxy.Custom && !customProxy.Mode00 && customProxy.ClearFooter, "Custom proxy policy");
        var baseProxy = FrameBinding.EvaluateProxyPass("obj_base_gimmick", null);
        Check(!baseProxy.Custom && !baseProxy.Mode00 && baseProxy.ClearFooter, "Base proxy policy");
        var fieldNative = FrameBinding.EvaluateProxyPass("obj_field_native", new GimmickDefinition { ApplicationProxy = false, ClearProxyFooter = true });
        Check(!fieldNative.Custom && !fieldNative.ClearFooter, "Non-application native proxy does not mask footer");
        var appNative = FrameBinding.EvaluateProxyPass("obj_app_native", new GimmickDefinition { ApplicationProxy = true, ClearProxyFooter = true, ProxyMode00 = true });
        Check(!appNative.Custom && appNative.Mode00 && appNative.ClearFooter, "Application native mode00 proxy policy");
    }
}
