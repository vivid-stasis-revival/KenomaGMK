using KenomaGMK.Core;
using KenomaGMK.Graphics;
using KenomaGMK.Graphics.Scene;
using KenomaGMK.Runtime.Definitions;
using KenomaGMK.Runtime.Effects;
using KenomaGMK.Runtime.Notes;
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
        CheckOriginalVsCustomBoostAndZeroAlloc();
        CheckPressBeamGuardsAndStargazersTimingBumper();
        CheckSteppedEngineVscExtensionTracks();
        Console.WriteLine("PASS RenderMigrationRuntimeChecks: JudgmentEffectEmitter, LaneBeamSampler, PlayfieldOverlayPlan, FrameBinding, Original/Custom Boost, Stargazers & VSC SteppedEngine");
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

        Check(JudgmentPassSchedule.Passes(false, false, true).SequenceEqual(
            new[] { JudgmentPass.Indicators, JudgmentPass.Squares, JudgmentPass.Diamonds }) &&
            JudgmentPassSchedule.Index(JudgmentPass.Indicators, 0, 3) == 2 &&
            JudgmentPassSchedule.Index(JudgmentPass.Diamonds, 0, 3) == 0, "6222 pass order");
        void Replay(int density, bool reduced, bool legacy, bool particles)
        {
            cmds.Clear();
            foreach (var pass in JudgmentPassSchedule.Passes(legacy, particles, true))
                JudgmentPassSchedule.EmitRecorded(pass, 126, 144, 1, .05, 0, 0, 0, 0, true,
                    density, reduced, legacy, particles, ref sink);
        }
        Replay(0, false, false, false);
        Check(cmds.Count > 0 && cmds.All(c => c.IsFill), "density zero retains only indicators");
        Replay(1, true, false, false);
        Check(cmds.Count(c => !c.IsFill) == 8 && cmds.All(c => c.IsFill || c.SpriteKind == JudgmentSpriteKind.DiamondDust),
            "reduced effects retain only dust and indicators");
        Replay(1, false, true, false);
        Check(cmds.Count > 0 && cmds.All(c => c.IsFill), "legacy indicator pass");
        Replay(1, false, true, true);
        Check(cmds.Count > 0 && cmds.All(c => !c.IsFill && c.Legacy), "legacy particle pass");
        cmds.Clear();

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

        cmds.Clear();
        JudgmentEffectEmitter.EmitIndicator(252,144,.35,true,0,false,ref sink);
        Check(cmds.Count == 4 && cmds.All(c => Math.Abs(c.Color.A - 5d/255) < 1e-7),
            "6222 wide indicator fade packs alpha before blending");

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

        // 7. Real-time flag/coordinate EmitHit overload: timeout miss (indicator only), mine contact, early hold release Good, scaled particle density
        cmds.Clear();
        JudgmentEffectEmitter.EmitHit(126f, 144f, 0.05, 0.05, lane: 0, tier: 4, seed: 42u,
            showIndicator: true, showBurstParticles: false, showSparks: false, legacy: false, particlesOnly: false, ref sink);
        Check(cmds.Count == 4 && cmds.All(c => c.IsFill && c.Color.R == 1f && c.Color.G == 0f), "Timeout miss / early Good emits red indicator only");

        cmds.Clear();
        JudgmentEffectEmitter.EmitHit(137f, 144f, 0.05, 0.05, lane: 4, tier: 0, seed: 99u,
            showIndicator: true, showBurstParticles: true, showSparks: true, legacy: false, particlesOnly: false, ref sink,
            noteParticleCount: 4, dustCount: 2);
        Check(cmds.Count(c => c.IsFill) == 4
            && cmds.Count(c => !c.IsFill && c.SpriteKind == JudgmentSpriteKind.NoteParticle) == 12
            && cmds.Count(c => !c.IsFill && c.SpriteKind == JudgmentSpriteKind.DiamondDust) == 4,
            "Scaled density counts for wide note");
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

        // Timeline-free real-time EvaluateQuads overload
        int rtCount = LaneBeamSampler.EvaluateQuads(keys, 1.5, 1.0, 0.5, legacy: false, legacyAssetsAvailable: false, greenLeft: true, quads);
        Check(rtCount == 2 && MathF.Abs(quads[0].Color.A - 0.125f) < 1e-6f && quads[0].Color.G == 1f,
            "Timeline-free EvaluateQuads honors bgalph and greenLeft");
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
            && customPlan.DrawPressedHolds && customPlan.DrawHitFeedback && customPlan.HitFeedbackOnApplication, "Custom playfield plan");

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
            && !nativePlan.DrawHoldOverlay && !nativePlan.HitFeedbackOnApplication && nativePlan.AfterRailsRoomLayerMaxDepth == 497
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

        // RoomEffectEvaluator.BuildPolicy ClearProxyFooter parity & stepped NativeHudCounter
        var fieldPolicy = RoomEffectEvaluator.BuildPolicy(new GimmickDefinition { ObjectName = "obj_field_native", ApplicationProxy = false, ClearProxyFooter = true },
            "obj_field_native", "scene_gameplay", RenderPipeline.ProxyBoundary.Field, true, _ => 0);
        Check(!fieldPolicy.ClearProxyFooter, "BuildPolicy delegates ClearProxyFooter to EvaluateProxyPass");

        var counter = KenomaGMK.Runtime.Behaviors.NativeHudCounter.At(null, "scene_gameplay", name => name == "df_countdown" ? 3.5 : 0);
        Check(counter is { Text: " 3.50", Label: "COUNTDOWN", HideJudgement: false, JudgementOffset: 10 }, "Stepped NativeHudCounter countdown padding");
    }

    static void CheckOriginalVsCustomBoostAndZeroAlloc()
    {
        // Item 2: ModDefaults.InitializeNativeGlobals excludes boost_timeind*, while ModDefaults.Default keeps 300 for custom
        var nativeGlobals = new Dictionary<string, double>(StringComparer.Ordinal);
        ModDefaults.InitializeNativeGlobals(nativeGlobals, scrollSpeed: 3.0);
        Check(nativeGlobals["boost_time"] == 300 && !nativeGlobals.ContainsKey("boost_timeind0")
            && ModDefaults.Default("boost_timeind0", -1) == 300,
            "InitializeNativeGlobals omits boost_timeind* while ModDefaults.Default retains 300 for custom timelines");

        // Compare custom == false (original 6.2.2.2) vs custom == true (CGM 261218) with identical mod writes
        static Chart BuildBoostChart(string objectName, double boostTimeValue)
        {
            var c = new Chart { ObjectName = objectName };
            void Set(string name, double val) => c.Mods.Add(new ModEvent(0, 0, "linear", val, val, name, -1, c.Mods.Count));
            Set("boost_time", boostTimeValue);
            Set("boost_distance", 40);
            Set("boost_distanceind0", 15);
            Set("xoffset", 5);
            Set("xoffsetb", 7);
            Set("xoffsetind0", 11);
            Set("xoffsetindb0", 13);
            Set("yoffset", 10);
            Set("yoffsetb", 20);
            Set("yoffsetind0", 30);
            Set("yoffsetindb0", 40);
            Set("notealp", 0.8);
            Set("notealpind0", 0.5);
            return c;
        }

        var lanes = new KenomaGMK.Native.MotionInput[8];
        var alphas = new double[8];

        // 1) Original 6.2.2.2 (custom == false): default boost_time = 300 (NOT 600), boost_time = 0 step-boost -boost_distance, zero *offsetb/*ind
        var stockDefaultTimeline = new GimmickTimeline(new Chart { ObjectName = "obj_base_gimmick" }, new() { Duration = 4, BaseBpm = 120, ScrollSpeed = 2 });
        var stockDefaultFrame = NoteFrameEvaluator.EvaluateFrame(stockDefaultTimeline, null, 0.5, 0, 0, false, lanes, alphas);
        Check(!stockDefaultFrame.Custom && stockDefaultFrame.BoostTime == 300 && lanes[0].BoostTime == 300,
            "Original 6.2.2.2 default boostTime is 300 (not 600)");

        var stockStepChart = BuildBoostChart("obj_base_gimmick", boostTimeValue: 0);
        var stockStepTimeline = new GimmickTimeline(stockStepChart, new() { Duration = 4, BaseBpm = 120, ScrollSpeed = 2 });
        var stockStepFrame = NoteFrameEvaluator.EvaluateFrame(stockStepTimeline, null, 0.5, 0, 0, false, lanes, alphas);
        Check(lanes[0].BoostTime == 0 && lanes[0].BoostDistance == 40
            && lanes[0].XOffset == 5 && lanes[0].YOffset == 10 && Math.Abs(alphas[0] - 0.8) < 1e-12,
            "Original 6.2.2.2 ignores CGM *offsetb/*offsetind*/boost_*ind*/notealpind*");

        var stockEngine = new GimmickSteppedEngine(null, [new BpmMap.Segment(0, 0, 120)], 0, 2, "FINALE", null, sourceChart: stockStepChart);
        stockEngine.Advance(500, seek: false, frameDeltaMs: null, resolvedRoom: "scene_gameplay");
        var stockPos = stockEngine.NotePosition(noteMs: 600, lane: 0, lanePosition: 126, songTimeMs: 500, timingAndVisualOffsetMs: 0, currentBeat: 1, sourceBps: 2, custom: false);
        // distance = 100ms, yOffset = 10 => YFromScroll(100, 10, 0, 2, 2, 0) = 144 - 9 * 2 = 126; BaseBoost(100, 0, 40) = -40 => Y = 86; X = 126 + 5 = 131
        Check(MathF.Abs(stockPos.X - 131f) < 1e-5f && MathF.Abs(stockPos.Y - 86f) < 1e-5f,
            "Original 6.2.2.2 GimmickSteppedEngine.NotePosition applies boost_time=0 step-boost -40 and ignores *offsetb/*ind");

        // 2) CGM 261218 (custom == true): default boost_time = 600 (300 + 300), and all *offsetb/*offsetind*/*indb active
        var customChart = BuildBoostChart("obj_custom_gimmick", boostTimeValue: 300);
        var customTimeline = new GimmickTimeline(customChart, new() { Duration = 4, BaseBpm = 120, ScrollSpeed = 2 });
        var customFrame = NoteFrameEvaluator.EvaluateFrame(customTimeline, null, 0.5, 0, 0, false, lanes, alphas);
        Check(customFrame.Custom && lanes[0].BoostTime == 600 && lanes[0].BoostDistance == 55
            && lanes[0].XOffset == 5 + 7 + 11 + 13 && lanes[0].YOffset == 10 + 20 + 30 + 40
            && Math.Abs(alphas[0] - 0.4) < 1e-12,
            "CGM 261218 custom==true activates boostTime=600, boost_distanceind0, *offsetb/*offsetindb* and notealpind0");

        var customEngine = new GimmickSteppedEngine(null, [new BpmMap.Segment(0, 0, 120)], 0, 2, "FINALE",
            new GimmickDefinition { ObjectName = "obj_custom_gimmick" }, sourceChart: customChart);
        customEngine.Advance(500, seek: false, frameDeltaMs: null, resolvedRoom: "scene_gameplay");
        var customPos = customEngine.NotePosition(noteMs: 600, lane: 0, lanePosition: 126, songTimeMs: 500, timingAndVisualOffsetMs: 0, currentBeat: 1, sourceBps: 2, custom: true);
        double expectedCustomY = NoteMovement.YFromScroll(100, 100, 0, 2, 2, 0) + NoteMovement.CustomBoost(100, 600, 55);
        Check(MathF.Abs(customPos.X - (126f + 36f)) < 1e-4f && MathF.Abs(customPos.Y - (float)expectedCustomY) < 1e-4f,
            "CGM 261218 GimmickSteppedEngine.NotePosition custom==true matches csmNoteMods");

        // 3) Zero closure / heap allocation check on NoteFrameEvaluator.EvaluateFrame & NativeHudCounter.At
        var skinDef = new GimmickDefinition { ObjectName = "obj_stargazers_gimmick" };
        Func<string, double> staticReader = static name => name switch
        {
            "scrollspeed" => 2.0,
            "velocity" or "notealp" => 1.0,
            "boost_time" => 300.0,
            "drawuntil" => double.PositiveInfinity,
            _ => name.StartsWith("scrollind", StringComparison.Ordinal) ? 1.0 : 0.0
        };
        _ = NoteFrameEvaluator.EvaluateFrame(skinDef, staticReader, 0.5, 0, 0, 1.0, 120.0, false, 0, lanes, alphas);
        _ = KenomaGMK.Runtime.Behaviors.NativeHudCounter.At(skinDef, "scene_gameplay", staticReader);
        _ = NoteFrameEvaluator.EvaluateFrame(stockDefaultTimeline, skinDef, 0.5, 0, 0, false, lanes, alphas);
        _ = KenomaGMK.Runtime.Behaviors.NativeHudCounter.At(stockDefaultTimeline, 0.5);

        long g0 = GC.GetAllocatedBytesForCurrentThread();
        _ = stockDefaultTimeline.Get("freeze", 0.5);
        long oneTimelineGetBytes = GC.GetAllocatedBytesForCurrentThread() - g0;

        long steppedBefore = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 4096; i++)
        {
            _ = NoteFrameEvaluator.EvaluateFrame(skinDef, staticReader, 0.5, 0, 0, 1.0, 120.0, false, 0, lanes, alphas);
            if (KenomaGMK.Runtime.Behaviors.NativeHudCounter.At(skinDef, "scene_gameplay", staticReader) != null)
                throw new InvalidOperationException("Unexpected active counter");
        }
        long steppedAllocated = GC.GetAllocatedBytesForCurrentThread() - steppedBefore;
        Check(steppedAllocated == 0, $"Stepped EvaluateFrame + NativeHudCounter.At allocated {steppedAllocated} bytes (expected 0)");

        long tlBefore = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 4096; i++)
        {
            _ = NoteFrameEvaluator.EvaluateFrame(stockDefaultTimeline, skinDef, 0.5, 0, 0, false, lanes, alphas);
            if (KenomaGMK.Runtime.Behaviors.NativeHudCounter.At(stockDefaultTimeline, 0.5) != null)
                throw new InvalidOperationException("Unexpected active counter");
        }
        long tlAllocated = GC.GetAllocatedBytesForCurrentThread() - tlBefore;
        long closureOverhead = tlAllocated - 4096L * 22L * oneTimelineGetBytes;
        Check(closureOverhead == 0, $"Timeline EvaluateFrame + NativeHudCounter.At closure overhead was {closureOverhead} bytes (expected 0)");
    }

    static void CheckPressBeamGuardsAndStargazersTimingBumper()
    {
        // Item 3: GimmickTimeline.PressBeamAt with uiEdges.Length == 0 and uiEdges.Length > 0
        var noUiEdges = MakeTimeline("obj_custom_gimmick");
        var withUiEdges = MakeTimeline("obj_custom_gimmick",
            new ModEvent(1, 0, "linear", 0, 1, "uimode", -1, 0),
            new ModEvent(3, 0, "linear", 1, 0, "uimode", -1, 1));
        Check(!noUiEdges.HasUiTransitions && withUiEdges.HasUiTransitions, "UI transition presence");

        foreach (var tl in new[] { noUiEdges, withUiEdges })
        {
            Check(tl.PressBeamAt(double.NegativeInfinity, double.NegativeInfinity, 1.0) == (0f, 0f)
                && tl.PressBeamAt(double.NegativeInfinity, double.PositiveInfinity, 1.0) == (0f, 0f)
                && tl.PressBeamAt(2.0, 3.0, 1.0) == (0f, 0f)
                && tl.PressBeamAt(2.0, double.PositiveInfinity, 1.0) == (0f, 0f)
                && tl.PressBeamAt(1.0, double.NaN, 1.5) == (0f, 0f)
                && tl.PressBeamAt(double.NaN, 2.0, 1.5) == (0f, 0f)
                && tl.PressBeamAt(1.0, 2.0, double.NaN) == (0f, 0f)
                && tl.PressBeamAt(1.0, double.PositiveInfinity, 2.0) == (1f, 1f),
                "GimmickTimeline.PressBeamAt reverse-seek, non-finite and active hold (+Infinity) guards");
        }

        // Item 4: obj_stargazers_gimmick at 76.128..96.758s keeps timing bumpers visible while stopmotion hides them
        var stargazersDef = new GimmickDefinition { ObjectName = "obj_stargazers_gimmick" };
        KenomaGMK.Runtime.Behaviors.NativeNoteSkinState.BindGameplay(stargazersDef, "scene_gameplay");
        var sgRule = KenomaGMK.Runtime.Behaviors.NativeNoteSkinState.At(stargazersDef, 80.0, static _ => 0);
        Check(sgRule is { Skin: "stargazers", HideTimingBumpers: false }, "obj_stargazers_gimmick HideTimingBumpers must be false");
        var sgSkinFrame = new NativeSkinFrame(sgRule!.Skin, sgRule.HideTimingBumpers);
        Check(sgSkinFrame.TimingBumper == "sp_note_bumper_timing_stargazers", "Stargazers TimingBumper sprite");

        var baseTl = MakeTimeline("obj_base_gimmick");
        var lanes = new KenomaGMK.Native.MotionInput[8];
        var alphas = new double[8];
        var sgState = NoteFrameEvaluator.EvaluateFrame(baseTl, stargazersDef, 80.0, 0, 0, false, lanes, alphas);
        Check(sgState.NativeSkinName == "stargazers" && !sgState.HideTimingBumpers, "NoteFrameState stargazers keeps timing bumpers visible");

        var timingBumper = new Note(80.0, 8, 0, 80.0, Note.EmptyExtra);
        Check(NoteFrameEvaluator.TryBuildDrawCommand(baseTl, sgState, alphas, timingBumper, new(0, 120, 120),
            KenomaGMK.Graphics.Notes.NoteHoldPhase.Incoming, false, partialSkinActive: false, out bool sgVis, out var sgCmd)
            && sgVis && sgCmd.Type == 8,
            "Stargazers Type-8 timing bumper is NOT culled by TryBuildDrawCommand");

        var stopDef = new GimmickDefinition { ExtraMods = ["stopmotionnoteskin"] };
        KenomaGMK.Runtime.Behaviors.NativeNoteSkinState.BindGameplay(stopDef, "scene_gameplay_stopmotion");
        var stopTl = MakeTimeline("obj_base_gimmick", new ModEvent(0, 0, "linear", 1, 1, "stopmotionnoteskin", -1, 0));
        var stopState = NoteFrameEvaluator.EvaluateFrame(stopTl, stopDef, 1.0, 0, 0, false, lanes, alphas);
        bool smVis = false;
        Check(stopState.NativeSkinName == "stopmotion" && stopState.HideTimingBumpers
            && !NoteFrameEvaluator.TryBuildDrawCommand(stopTl, stopState, alphas, timingBumper, new(0, 120, 120),
                KenomaGMK.Graphics.Notes.NoteHoldPhase.Incoming, false, partialSkinActive: false, out smVis, out _)
            && smVis,
            "Stopmotion still hides Type-8 timing bumpers");
    }

    static void CheckSteppedEngineVscExtensionTracks()
    {
        // Item 7: End-to-end VscReader.LoadDocument + GimmickSteppedEngine(..., sourceChart) on obj_base_gimmick & obj_demo
        var dir = Directory.CreateTempSubdirectory("kenoma-vsc-stepped-");
        try
        {
            foreach (string objName in new[] { "obj_base_gimmick", "obj_demo" })
            {
                string sub = Directory.CreateDirectory(Path.Combine(dir.FullName, objName)).FullName;
                string vsc = Path.Combine(sub, "ENCORE.vsc");
                string vsm = Path.Combine(sub, "ENCORE.vsm");
                File.WriteAllText(vsc, "1000,0,0\n");
                File.WriteAllText(vsm, $"""
                    !obj:{objName}
                    !proxies:1
                    0,2,inOutBack,20,180,imgX_hero,-1
                    0,2,inOutBack,_,3,imgscalex_hero,-1
                    0,2,outBounce,0,1,textalp_sub,-1
                    0,2,EaseOutCubic,0,40,prx,0
                    mpf
                    0,4,pf_tick
                    """);

                var doc = VscReader.LoadDocument(vsc);
                var def = new GimmickDefinition
                {
                    ObjectName = objName,
                    PerFrameBindings =
                    {
                        ["pf_tick"] = new Dictionary<string, GimmickScalar>
                        {
                            ["uialpha"] = new GimmickScalar { Constant = 0.75 }
                        }
                    }
                };
                var warnings = new List<string>();
                // 120 BPM => 1 beat = 500 ms; duration 2 beats = 1000 ms; at 250 ms => progress = 0.25
                var engine = new GimmickSteppedEngine(
                    doc.ActiveBlock,
                    [new BpmMap.Segment(0, 0, 120)],
                    baseOffsetMs: 0,
                    scrollSpeed: 3.0,
                    difficulty: "ENCORE",
                    definition: def,
                    unresolvedWarning: warnings.Add,
                    sourceChart: doc.SourceChart);

                Check(warnings.Count == 0 && engine.HasProxyTracks, $"Zero unresolved warnings for {objName}");
                // Before stepping, imgscalex_hero defaults to 1.0 via ModDefaults.Initial
                Check(Math.Abs(engine.Value("imgscalex_hero") - 1.0) < 1e-12, $"Initial imgscalex_hero default 1.0 on {objName}");

                engine.Advance(250, seek: false, frameDeltaMs: 16, resolvedRoom: "scene_gameplay");
                double expectedImgX = 20 + (180 - 20) * Easings.Eval("inOutBack", 0.25);
                double expectedScaleX = 1 + (3 - 1) * Easings.Eval("inOutBack", 0.25);
                double expectedTextAlp = Easings.Eval("outBounce", 0.25);
                double expectedPrx = 40 * Easings.EvalBinary(10, 0.25);

                Check(Math.Abs(engine.Value("imgX_hero") - expectedImgX) < 1e-9
                    && Math.Abs(engine.Value("imgscalex_hero") - expectedScaleX) < 1e-9
                    && Math.Abs(engine.Value("textalp_sub") - expectedTextAlp) < 1e-9
                    && Math.Abs(engine.Value("prx", proxy: 0) - expectedPrx) < 1e-9
                    && Math.Abs(engine.Value("uialpha") - 0.75) < 1e-9,
                    $"Exact easing & extension track evaluation at 250ms on {objName}");

                engine.Advance(1000, seek: false, frameDeltaMs: 16, resolvedRoom: "scene_gameplay");
                Check(Math.Abs(engine.Value("imgX_hero") - 180) < 1e-9
                    && Math.Abs(engine.Value("imgscalex_hero") - 3) < 1e-9
                    && Math.Abs(engine.Value("textalp_sub") - 1) < 1e-9
                    && Math.Abs(engine.Value("prx", proxy: 0) - 40) < 1e-9,
                    $"Endpoint evaluation at 1000ms on {objName}");

                // Reverse seek back to 250ms must replay accurately without stale endpoints
                engine.Advance(250, seek: true, frameDeltaMs: null, resolvedRoom: "scene_gameplay");
                Check(Math.Abs(engine.Value("imgX_hero") - expectedImgX) < 1e-9
                    && Math.Abs(engine.Value("imgscalex_hero") - expectedScaleX) < 1e-9,
                    $"Reverse seek replay on {objName}");
            }
        }
        finally
        {
            dir.Delete(true);
        }
    }
}
