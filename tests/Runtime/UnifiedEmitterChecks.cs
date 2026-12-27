using KenomaGMK.Core;
using KenomaGMK.Graphics;
using KenomaGMK.Graphics.Scene;
using KenomaGMK.Runtime.Behaviors;
using KenomaGMK.Runtime.Definitions;
using KenomaGMK.Runtime.Effects;
using KenomaGMK.Runtime.Interludes;
using KenomaGMK.Runtime.Profiles;
using KenomaGMK.Runtime.Sequence;
using KenomaGMK.Runtime.Skins;
using KenomaGMK.Runtime.Timeline;

internal static class UnifiedEmitterChecks
{
    public static void Run()
    {
        var legacyProxy = FrameBinding.PlaceProxy("obj_custom_gimmick", 1, true, null);
        var independentProxy = FrameBinding.PlaceProxy("obj_custom_gimmick", 1, true, null, draw74Proxy:false);
        if (legacyProxy != RenderPipeline.ProxyBoundary.Draw74 ||
            !RenderPipeline.UsesApplicationProxy(legacyProxy) || !RenderPipeline.UsesCustomSurfaceProxy(true, legacyProxy) ||
            independentProxy != RenderPipeline.ProxyBoundary.BeforeRoom ||
            FrameBinding.PlaceProxy("obj_custom_gimmick", 0, false, null) != RenderPipeline.ProxyBoundary.None ||
            FrameBinding.PlaceProxy("obj_base_gimmick", 1, true, null) != RenderPipeline.ProxyBoundary.BeforeRoom)
            throw new Exception("CGMK Draw_74 default or independent opt-in mismatch");
        var legacyFrame = RenderPipeline.BuildComposition(legacyProxy, roomFilters:true, objectShader:true, unfilteredProxy:true);
        if (!legacyFrame.LateProxy || legacyFrame.EarlyProxy || !legacyFrame.PostAfterProxy || legacyFrame.UnfilteredProxy)
            throw new Exception("Draw_74 requires filtered input before the object shader");
        // 1. Color / BGR / HSV / HSV lerp parity
        if (Color.RgbToBgr(0x112233) != 0x332211u)
            throw new Exception("RgbToBgr mismatch");
        if (Color.FromBgr(0xFF0000).ToBgr() != 0xFF0000u || Color.HsvToBgr(0, 1) != 0x0000FFu)
            throw new Exception("HSV/BGR roundtrip mismatch");

        // 2. PartialSkinBlendState stepped latch parity with prebaked state
        var steppedFrame = new NativeSkinBlendFrame(0, false, false);
        int cachedAlpha = 0;
        PartialSkinBlendState.StepNativeLatch(0.5, ref cachedAlpha, ref steppedFrame);
        if (!steppedFrame.Active || steppedFrame.Direct || Math.Abs(steppedFrame.Alpha - 0.5) > 1e-6)
            throw new Exception("StepNativeLatch mid mismatch");
        PartialSkinBlendState.StepNativeLatch(0.0, ref cachedAlpha, ref steppedFrame);
        if (!steppedFrame.Active) // 源行为在零值不复位 active
            throw new Exception("StepNativeLatch zero reset violated source latch");
        PartialSkinBlendState.StepNativeLatch(1.0, ref cachedAlpha, ref steppedFrame);
        if (!steppedFrame.Direct || steppedFrame.Alpha != 1)
            throw new Exception("StepNativeLatch direct mismatch");

        // 3. GimmickStageEmitter drawings + integer random + outlineColor + sideCallbacks
        var def = new GimmickDefinition
        {
            ObjectName = "obj_test",
            SideCallbacks = new() { ["sides"] = "unravel" },
            PositiveSideCallbacks = ["sides"],
            TextOverlays =
            [
                new GimmickTextOverlay { Frames = ["HELLO"], X = 10, Y = 20, Scale = 2, Outline = true, OutlineColorBgr = 0x123456u }
            ],
            Callbacks = new()
            {
                ["cb"] =
                [
                    new GimmickDrawing
                    {
                        Sprite = "sp_x", Stage = GimmickStages.Gui, Alpha = 1, Lifetime = 1,
                        Random = new() { Width = 100, Height = 50, IntegerCoordinates = true, RandomHue = true }
                    }
                ]
            }
        };
        var sprites = new List<NativeSpriteCommand>();
        var texts = new List<NativeTextCommand>();
        var longSeek = new GimmickDrawing { Sprite = "strip", FrameMod = "frame", AlphaMod = "fade",
            Bindings = new() { ["alpha"] = new() } };
        var sampled = GimmickStageEmitter.EvaluateDrawing(longSeek, 0, 0, 0,
            key => key == "frame" ? 4294967297 : .5, _ => .8, frameCount: 3, resolvedAlpha: .8 * .5);
        if (sampled?.Frame != 2 || sampled.Alpha != .4f)
            throw new Exception("Long seek must wrap physical frames before narrowing; retain resolved timeline alpha");
        GimmickStageEmitter.AppendTextOverlays(def, _ => 0, texts);
        if (texts.Count != 1 || texts[0].OutlineColorBgr != 0x123456u)
            throw new Exception("TextOverlay OutlineColorBgr mismatch");
        var overlay = new GimmickTextOverlay { Frames = ["zero", "one"], IndexMod = "slot", AlphaMod = "fade",
            Alpha = .5, BottomColorBgr = 123, Center = true, Depth = 4, SortOrder = 2 };
        foreach (double invalidSlot in new[] { -.5, 2.0, double.NaN, double.PositiveInfinity })
            if (GimmickStageEmitter.EvaluateTextOverlay(overlay, _ => invalidSlot) != null)
                throw new Exception("Out-of-range text overlay selector emitted a frame");
        var entry = GimmickStageEmitter.EvaluateTextOverlay(overlay, name => name == "slot" ? 1.9 : .5);
        if (entry is not { Text: "one", Alpha: .25f, Align: 1, BottomColorBgr: 123, DrawOrder: -3998 })
            throw new Exception("Single overlay lost selection, opacity, gradient or order");
        GimmickStageEmitter.AppendCallbacks(def, [new("cb", 0, 0, 0, 1, 1, 7), new("sides", 0, 0, 0, 1, 1, 8)],
            200, _ => 0, _ => 0, sprites);
        if (!sprites.Any(s => s.Sprite == "sp_x") || !sprites.Any(s => s.Sprite == "sp_sidebar3"))
            throw new Exception("StageEmitter callback/sideCallback missing");

        def.Sprites["sp_pictured_1_speech"] = new() { FrameCount = 3 };
        foreach (var (value, expectedFrame) in new[] { (-.25, 2), (4294967297d, 2), (double.NaN, -1) })
        {
            sprites.Clear();
            int order = 0;
            NativeBehaviorEmitter.EmitSpriteDialogue(def, key => key == "1_speech" ? value : 0,
                false, 0, [], [], sprites, ref order);
            if ((sprites.SingleOrDefault(s => s.Sprite == "sp_pictured_1_speech")?.Frame ?? -1) != expectedFrame)
                throw new Exception($"Pictured speech frame mismatch at {value}");
        }

        var room = new GimmickRoomLayer { Sprite = "strip", Visible = true, OffsetX = -4, FrameMod = "frame", TileHorizontal = true };
        var sampledRoom = GimmickStageEmitter.EvaluateRoomLayer(def, room, [], 0, _ => 4294967297, _ => 0, _ => 0, 3)!;
        var tiles = RoomLayerGeometry.Tiles(sampledRoom, 16, 16).ToArray();
        if (sampledRoom.Frame != 2 || tiles.Length != 21 || tiles[0].X != -4 || tiles[^1].X != 316)
            throw new Exception("Negative tiled offset or long room animation frame lost");
        if (RoomLayerGeometry.Tiles(sampledRoom with { Offset = new(400, 0), TileHorizontal = false }, 16, 16).Any())
            throw new Exception("Fully clipped room sprite was emitted");

        var redLayer = new GameFxProfile.Layer { Name="FX_red", Filter="_filter_colourise" };
        redLayer.Parameters["g_Intensity"] = System.Text.Json.JsonSerializer.SerializeToElement(.8);
        double RedTrack(string name) => name switch { "fx_red_intensity" => .2, _ => 0 };
        var nativeRed=RoomEffectEvaluator.EvaluateLayer(redLayer,1,false,true,true,true,RedTrack);
        var customRed=RoomEffectEvaluator.EvaluateLayer(redLayer,1,true,true,false,false,RedTrack);
        if(nativeRed.Uniforms["g_Intensity"][0]!=.8 || customRed.Uniforms["g_Intensity"][0]!=.2 ||
            nativeRed.Uniforms["g_TintCol"][0]!=255 || customRed.Uniforms["g_TintCol"][0]!=255)
            throw new Exception("Source tint units or native room intensity overridden by custom controls");
        // 4. Stepped engine + NativeSteppedBehaviors smoke checks across key behaviors
        var stepped = new GimmickSteppedEngine(null, [new TestBpm(0, 0, 120)], 0, 2, "OPENING", def);
        stepped.Events.Add(new("lwtext", 100, 0, 0, 2, 1, 0));
        var pose = PersistentSpriteTextState.SampleEvents(stepped.Events, 0.2);
        if (pose == null || pose.Frame != 1)
            throw new Exception("PersistentSpriteTextState.SampleEvents failed");

        // 5. NativeSequenceEmitter + HP shake + StoryBox
        var seq = new NativeSequenceDefinition
        {
            Sprites = new() { ["hpBar"] = "sp_bar", ["hpFill"] = "sp_fill" },
            Mods = new() { ["hpAlpha"] = "a", ["hpAmount"] = "amt", ["hpShake"] = "shk" },
            StoryWindows = [new("t", 0)],
            Story = [new(0, "t", "Saturday", "Hi there")]
        };
        var rects = new List<NativeRectCommand>();
        var lines = new List<NativeLineCommand>();
        var seqSprites = new List<NativeSpriteCommand>();
        var seqTexts = new List<NativeTextCommand>();
        NativeSequenceEmitter.AppendSequence(seq, [], 500, 1,
            k => k == "a" ? 1 : k == "amt" ? 50 : k == "shk" ? 1 : 0,
            _ => 0, _ => 0, (s, _) => s * 1000, _ => 5, new("Bennett"),
            seqSprites, rects, lines, seqTexts,
            _ => (2.5, -1.5));
        var fill = seqSprites.First(s => s.Sprite == "sp_fill");
        if (Math.Abs(fill.Position.X - 58.5f) > 1e-4 || Math.Abs(fill.Position.Y - 167.5f) > 1e-4)
            throw new Exception("NativeSequenceEmitter HP shake offset missing");
        if (!seqTexts.Any(t => t.Text == "Saturday") || !seqTexts.Any(t => t.Text == "Hi there"))
            throw new Exception("NativeSequenceEmitter StoryBox output missing");

        var slashSequence = new NativeSequenceDefinition { Mods = new() { ["slash"]="test_slash",["gun"]="test_gun" } };
        var slashDef = new GimmickDefinition { ExtraMods=["test_slash","test_gun"],CallbackMods=["test_slash","test_gun"],Sequence=slashSequence };
        var slashBlock = new VsbBlock(0,0,"object",
            [new(19,0,0,.25f,1,3,777,129,-1),new(22,0,0,5,1,3,888,130,-1)],[]);
        var slashEngine = new GimmickSteppedEngine(slashBlock,[new TestBpm(0,0,120)],0,2,"ENCORE",slashDef);
        slashEngine.Advance(0,false,null,"scene_gameplay");
        var slashOutput = new List<NativeLineCommand>();
        NativeSequenceEmitter.AppendSlashes(slashSequence,slashEngine.Events,100,slashOutput);
        // 0.25 beat at 120 BPM = 125 ms: repeat(1 + 125/10) plus one gun.
        if(slashOutput.Count!=15 || slashEngine.Events[0].Value!=14 || slashEngine.Events[1].Value!=1
            || slashEngine.Events[0].VisualSeed!=0 || slashEngine.Events[1].VisualSeed!=1 || slashEngine.Events[0].SourceOrder!=19)
            throw new Exception("Sequence callback ordinal, duration arguments or trigger source identity changed");

        // 6. NativeInterludeController + Emitter
        var interlude = new NativeInterludeController();
        var interludeDef = new GimmickDefinition
        {
            Interludes = [new NativeInterludeDefinition
            {
                Trigger = "go",
                Steps = [new NativeInterludeStep { Speaker = "Allison", Text = "Long interlude text waiting for confirm" }]
            }]
        };
        interlude.TryStart(interludeDef, [new("go", 0, 0, 0, 1, 1, 0)], 10, replayingHistory: false);
        if (!interlude.Active || interlude.CurrentFrame is not { WaitingForConfirm: true })
            throw new Exception("NativeInterludeController start failed");
        interlude.Advance(50, confirm: true);
        if (!interlude.Active) // 50ms 只揭示 5 个字符，第一次确认应先完整揭示文本
            throw new Exception("NativeInterludeController first confirm should reveal text before advancing");
        interlude.Advance(50, confirm: true);
        if (interlude.Active || !interlude.Finished)
            throw new Exception("NativeInterludeController second confirm should finish");

        // 7. NativeBehaviorEmitter & SteppedBehaviors smoke checks
        var steppedBehaviors = new NativeSteppedBehaviors();
        var maskDef = new GimmickDefinition
        {
            ObjectName = "obj_starcrashers_gimmick",
            Behaviors = [new GimmickBehaviorDefinition { Type = "masked-starfield" }]
        };
        var maskEngine = new GimmickSteppedEngine(null, [new TestBpm(0, 0, 120)], 0, 2, "OPENING", maskDef);
        steppedBehaviors.Reset(maskEngine);
        maskEngine.Events.Add(new("chorus_firework", 0, 0, 0, 1, 1, 0));
        steppedBehaviors.Step(maskDef, maskEngine, 350, 0.016, 1, []);
        var bSprites = new List<NativeSpriteCommand>();
        var bRects = new List<NativeRectCommand>();
        var bLines = new List<NativeLineCommand>();
        var bTexts = new List<NativeTextCommand>();
        var bSurfaces = new List<NativeSurfaceCommand>();
        steppedBehaviors.AppendCommands(maskDef, maskEngine, 350, 0.7, 0, 0, "keyboard", ["S", "D", "J", "K"], [0, 1, 2, 3], 10,
            bSprites, bRects, bLines, bTexts, bSurfaces);
        if (bSprites.Count(s => s.Sprite == "sp_sc_firework_particle" && s.Stage == GimmickStages.MaskInvert) != 30)
            throw new Exception("NativeSteppedBehaviors firework burst fragment count mismatch");

        // 8. CustomGimmickEmitter fireworks + decorations + text + slashes
        var launch = CustomGimmickEmitter.EvaluateFireworkGroups(0.1,
            [new CustomTimeline.Firework(0.1, 0.4, 0.4, 100, 60, 123)], (_, _) => 0).Single().Rockets.Single();
        if (launch.X != 100 || launch.Y != 190 || launch.Size != 28 || launch.Angle != 0)
            throw new Exception($"Custom firework launch geometry: {launch}");
        var fwGroups = CustomGimmickEmitter.EvaluateFireworkGroups(0.5,
            [new CustomTimeline.Firework(0.1, 0.4, 0.4, 100, 60, 123)], (_, _) => 0xFF0000);
        if (fwGroups.Count != 1 || fwGroups[0].Fragments.Count != 30)
            throw new Exception("CustomGimmickEmitter firework burst count mismatch");

        // 9. Shared playfield rails / judgment overlay / fixed-judgment proxy boundary policy
        var evaIntro = NativeSequenceEmitter.EvaluatePlayfieldOverlays(
            new GimmickDefinition { ObjectName = "obj_scarletdeath_gimmick" },
            RenderPipeline.ProxyBoundary.None,
            drawNotes: true,
            legacyUi: false,
            hasFixedJudgmentStage: false,
            mod => mod switch { "bgalph" => 0.0, "holdoverlayalpha" => 1.0, _ => 0.0 });
        if (evaIntro.DrawRails || evaIntro.RailsAlpha != 0f || !evaIntro.DrawHoldOverlay ||
            evaIntro.HoldOverlaySprite != PlayfieldLayerBands.DefaultHoldOverlaySprite ||
            evaIntro.HoldOverlayFrame != 0 || evaIntro.HoldOverlayAlpha != 1f || evaIntro.SplitFieldForFixedJudgment)
            throw new Exception($"eva intro playfield policy mismatch: {evaIntro}");

        var legacyField = NativeSequenceEmitter.EvaluatePlayfieldOverlays(
            null,
            RenderPipeline.ProxyBoundary.BeforeRoom,
            drawNotes: true,
            legacyUi: true,
            hasFixedJudgmentStage: false,
            mod => mod switch { "bgalph" => 0.75, "holdoverlayalpha" => 0.4, _ => 0.0 });
        if (!legacyField.DrawRails || !legacyField.LegacyRails ||
            legacyField.RailsSprite != PlayfieldLayerBands.LegacyRailsFrameSprite ||
            Math.Abs(legacyField.RailsAlpha - 0.75f) > 1e-6 ||
            !legacyField.DrawHoldOverlay ||
            legacyField.HoldOverlaySprite != PlayfieldLayerBands.LegacyHoldOverlaySprite ||
            Math.Abs(legacyField.HoldOverlayAlpha - 0.4f) > 1e-6)
            throw new Exception($"Legacy200 playfield policy mismatch: {legacyField}");

        var astellionAppProxy = NativeSequenceEmitter.EvaluatePlayfieldOverlays(
            new GimmickDefinition { ObjectName = "obj_astellion_gimmick", ReplaceJudgmentOverlay = true, ApplicationProxy = true },
            RenderPipeline.ProxyBoundary.AfterRoom,
            drawNotes: true,
            legacyUi: false,
            hasFixedJudgmentStage: true,
            mod => mod switch { "bgalph" => 1.0, "holdoverlayalpha" => 1.0, _ => 0.0 });
        if (!astellionAppProxy.DrawRails || astellionAppProxy.DrawHoldOverlay || astellionAppProxy.SplitFieldForFixedJudgment)
            throw new Exception($"ReplaceJudgmentOverlay + ApplicationProxy policy mismatch: {astellionAppProxy}");

        var fieldSplitFixed = NativeSequenceEmitter.EvaluatePlayfieldOverlays(
            new GimmickDefinition { ObjectName = "obj_field_fixed", ReplaceJudgmentOverlay = false, ApplicationProxy = false },
            RenderPipeline.ProxyBoundary.Field,
            drawNotes: true,
            legacyUi: false,
            hasFixedJudgmentStage: true,
            mod => mod switch { "bgalph" => 1.0, "holdoverlayalpha" => 1.0, _ => 0.0 });
        if (!fieldSplitFixed.SplitFieldForFixedJudgment)
            throw new Exception("Field proxy must split before FixedJudgment stage");

        var consoleDef = new GimmickDefinition { ObjectName = "obj_stopmotion_gimmick", Console = new() };
        var consoleField = NativeSequenceEmitter.EvaluatePlayfieldOverlays(
            consoleDef, RenderPipeline.ProxyBoundary.None, true, false, false, _ => 1.0);
        if (consoleField.DrawHoldOverlay || !consoleField.DrawRails)
            throw new Exception("Console object must suppress default hold overlay while keeping rails");

        var seqHoldDef = new GimmickDefinition
        {
            ObjectName = "obj_extendnova_gimmick",
            Sequence = new NativeSequenceDefinition
            {
                Sprites = new() { ["holdOverlay"] = "sp_holdnote_overlay" },
                Mods = new() { ["whiteOverlay"] = "en_whiteoverlay" }
            }
        };
        var seqHold = NativeSequenceEmitter.EvaluatePlayfieldOverlays(
            seqHoldDef, RenderPipeline.ProxyBoundary.None, true, false, false,
            mod => mod switch { "bgalph" => 1.0, "holdoverlayalpha" => 0.35, "en_whiteoverlay" => 1.0, _ => 0.0 });
        if (!seqHold.DrawHoldOverlay || !seqHold.HoldOverlayFromSequence ||
            seqHold.HoldOverlayFrame != 3 || Math.Abs(seqHold.HoldOverlayAlpha - 0.35f) > 1e-6)
            throw new Exception($"Sequence whiteOverlay hold replacement failed to preserve frame 3 or holdoverlayalpha: {seqHold}");

        var hiddenNotes = NativeSequenceEmitter.EvaluatePlayfieldOverlays(
            null, RenderPipeline.ProxyBoundary.None, drawNotes: false, legacyUi: false, hasFixedJudgmentStage: false, _ => 1.0);
        if (hiddenNotes.DrawRails || hiddenNotes.DrawHoldOverlay)
            throw new Exception("drawNotes=false must hide rails and hold overlay");

        // 10. Shared Shader execution policy: nearest noise sampling, background/backdrop/foreground room passes
        var customMainPass = RoomEffectEvaluator.ToShaderPass(FrameBinding.EvaluateCustomMain(2.5,
            mod => mod == "vig" ? 0.8 : 0.0));
        if (customMainPass.Shader != CustomMaterial.Shader ||
            customMainPass.LinearSamplers.Count != 0 ||
            customMainPass.Samplers[CustomMaterial.NoiseSampler] != CustomMaterial.NoiseSprite ||
            Math.Abs(customMainPass.Uniforms["uVigAmp"][0] - 0.8) > 1e-6)
            throw new Exception("CustomMain pass lost nearest sp_noise2 sampling or uVigAmp uniform");

        var fxChart = new Chart { ObjectName = "obj_custom_gimmick" };
        var emptyFx = GameFxProfile.Load(fxChart, new() { RoomPreset = "none" });
        var bgPasses = new List<NativeShaderPass>();
        RoomEffectEvaluator.EvaluateBackgroundPasses(emptyFx, 1.0, true, true, false, false, distortBgEnabled: true,
            mod => mod == "BG_blurRadius" ? 4.0 : 0.0, bgPasses);
        if (bgPasses.Count != 1 || bgPasses[0].Shader != BuiltinMaterial.LargeBlur ||
            !bgPasses[0].LinearSamplers.SequenceEqual(["g_NoiseTexture"]) || bgPasses[0].Uniforms["g_NoiseTextureDimensions"][0] != 32)
            throw new Exception("LargeBlur background pass must use linear 32x32 noise metadata");

        var glowLayer = new GameFxProfile.Layer { Name = "glow", Filter = "_effect_glow", Depth = 500, Visible = true, Enabled = true };
        glowLayer.Parameters["g_GlowRadius"] = System.Text.Json.JsonSerializer.SerializeToElement(141.0);
        glowLayer.Parameters["g_GlowQuality"] = System.Text.Json.JsonSerializer.SerializeToElement(5.0);
        glowLayer.Parameters["g_GlowIntensity"] = System.Text.Json.JsonSerializer.SerializeToElement(0.5);
        glowLayer.Parameters["g_GlowGamma"] = System.Text.Json.JsonSerializer.SerializeToElement(0.0);
        if (RoomEffectEvaluator.EvaluateBackdropPass(glowLayer, 0, false, true, true, false, jacketGlow: false, _ => 0.5) != null ||
            RoomEffectEvaluator.EvaluateBackdropPass(glowLayer, 0, false, true, true, false, jacketGlow: true, _ => 0.0) != null ||
            RoomEffectEvaluator.EvaluateBackdropPass(glowLayer, 0, false, true, true, false, jacketGlow: true, _ => 0.5) == null)
            throw new Exception("Backdrop glow toggle or zero-intensity culling mismatch");
        glowLayer.Parameters["g_GlowRadius"] = System.Text.Json.JsonSerializer.SerializeToElement(256.0);
        if (RoomEffectEvaluator.BuildLayerPass(glowLayer, 0, true, true, false, false, _ => .5).Shader != BuiltinMaterial.OptimizedGlow)
            throw new Exception("6222 particle glow did not select optimized kernel");
        var backing = RoomFilterOrder.GameplayBackgroundImages;
        var visible = new List<double>();
        void Collect(double low, double high)
        {
            var range = new LayerRange(low, high);
            foreach (double p in new double[] { -2000, -1001, -1000, -900, -801, -799, -480 })
                if (range.Includes(p)) visible.Add(p);
        }
        Collect(backing.Minimum, backing.Maximum);
        visible.Add(801); // white backing
        RoomFilterOrder.DrawBackdrop<int>([500,600], _ => RoomFilterBand.BackdropAfterJacket, d => d,
            _ => {}, Collect, () => {}, () => {}, gameplayBackground:true);
        if (!visible.SequenceEqual(new double[] { -1000, -900, 801, -801, -799, -480 }))
            throw new Exception("Opaque room Background or depth-801 VSP split");
        foreach (bool early in new[] { false, true })
        {
            var order = new List<int>();
            double cursor = double.NegativeInfinity;
            void Jacket() => order.Add(early ? 700 : 490);
            RoomFilterOrder.DrawBackdrop<int>([500, 600], _ => RoomFilterBand.BackdropAfterJacket, d => d,
                order.Add, (a,b) => { if (cursor != a || b < a) throw new Exception("VSP depth overlap"); cursor = b; },
                () => {}, () => {}, early ? null : Jacket, () => order.Add(698), early ? Jacket : null);
            if (!order.SequenceEqual(early ? new[] { 700,698,600,500 } : new[] { 698,600,500,490 }))
                throw new Exception("Jacket / blur / contrast / glow order");
        }
        if (SurfaceBlend.FromVsp("custom","bm_dest_color","zero") != SurfaceBlend.FromVsp("multiply") ||
            SurfaceBlend.FromVsp("min").Equation != BlendEquation.Minimum ||
            SurfaceBlend.FromVsp("subtract").Equation != BlendEquation.DestinationMinusSource ||
            SurfaceBlend.FromVsp("custom","invalid","one") != SurfaceBlend.FromVsp("normal"))
            throw new Exception("VSP blend factor/preset mismatch");

        var chromaLayer = new GameFxProfile.Layer { Name = "FX_chroma", Filter = "_filter_heathaze", Depth = -1400, Visible = true, Enabled = true };
        chromaLayer.Parameters["g_Distort1Speed"] = System.Text.Json.JsonSerializer.SerializeToElement(0.0);
        chromaLayer.Parameters["g_Distort2Speed"] = System.Text.Json.JsonSerializer.SerializeToElement(0.063);
        chromaLayer.Parameters["g_Distort1Scale"] = System.Text.Json.JsonSerializer.SerializeToElement(new[] { 35.0, 35.0 });
        chromaLayer.Parameters["g_Distort2Scale"] = System.Text.Json.JsonSerializer.SerializeToElement(new[] { 66.0, 66.0 });
        chromaLayer.Parameters["g_Distort1Amount"] = System.Text.Json.JsonSerializer.SerializeToElement(0.0);
        chromaLayer.Parameters["g_Distort2Amount"] = System.Text.Json.JsonSerializer.SerializeToElement(0.0);
        chromaLayer.Parameters["g_ChromaSpreadAmount"] = System.Text.Json.JsonSerializer.SerializeToElement(5.75);
        chromaLayer.Parameters["g_CamOffsetScale"] = System.Text.Json.JsonSerializer.SerializeToElement(1.0);
        chromaLayer.Parameters["g_DistortTexture"] = System.Text.Json.JsonSerializer.SerializeToElement("_filter_heathaze_noise_sprite");

        var deepEdge = new GameFxProfile.Layer { Name = "FX_edge", Filter = "_filter_edgedetect", Depth = -2500, Visible = true, Enabled = true };
        deepEdge.Parameters["g_Threshold"] = System.Text.Json.JsonSerializer.SerializeToElement(0.2);

        var authoredHeat = new GameFxProfile.Layer { Name = "LBG", Filter = "_filter_heathaze", Parameters = new(chromaLayer.Parameters) };
        var authored = RoomEffectEvaluator.BuildLayerPass(authoredHeat, 2, true, true, false, false, _ => 3);
        var dynamicHeat = RoomEffectEvaluator.BuildLayerPass(authoredHeat, 2, true, true, false, false, _ => 3, scalarHeatScale:true);
        if (authored.Uniforms["g_Distort1Scale"][0] != 3 || authored.Uniforms["g_Distort2Speed"][0] != .126 ||
            !dynamicHeat.Uniforms["g_DistortTextureTexelSize"].SequenceEqual([0d,0d]) ||
            dynamicHeat.Uniforms["g_Distort2Speed"][0] != 0 || dynamicHeat.Uniforms["g_Distort1Scale"][0] <= 0)
            throw new Exception("CGMK scalar seam emulation must leave authored LBG controls intact");
        emptyFx.Layers.Add(chromaLayer);
        emptyFx.Layers.Add(deepEdge);
        var fgPasses = new List<NativeShaderPass>();
        var fgPlacement = RoomEffectEvaluator.PlanForegroundRoom(emptyFx, 1.5, customObject: true, nonBaseEffects: true,
            nativeColors: false, useRecolorTint: false, useCommonPostProcessing: true,
            mod => mod switch
            {
                "fx_underwater" => 0.25,
                "fx_colorise_intensity" => 0.5,
                "fx_colorise_col_rgb" => 0xFF0000,
                "fx_colorise_col_alpha" => 1.0,
                "fx_edge" => 1.0,
                "fx_red" => 1.0,
                "fx_red_intensity" => 0.4,
                "fx_hue_hue" => 0.2,
                "fx_hue_saturation" => 1.0,
                "fx_posterize_vis" => 1.0,
                "fx_posterize" => 8.0,
                _ => 0.0
            }, fgPasses, out var terminalQuantize);
        // Expected order: standalone underwater (premultiplied=1) -> FX_chroma (-1400) -> colorise tint (before -2500) -> FX_edge (-2500) -> fallback FX_red -> fallback FX_hue; plus AfterShaderFallback quantize!
        string[] expectedShaders =
        [
            "_filter_underwater_shader",
            "_filter_heathaze_shader",
            "_filter_colourise_shader",
            "_filter_edgedetect_shader",
            "_filter_colourise_shader",
            "_filter_hue_shader"
        ];
        if (!fgPasses.Select(p => p.Shader).SequenceEqual(expectedShaders) ||
            fgPasses[0].Uniforms["gm_pPreMultiplyAlpha"][0] != 1.0 ||
            !fgPasses[0].LinearSamplers.Contains("g_DistortTexture") ||
            fgPlacement != CommonPostOrder.PosterizePass.AfterShaderFallback ||
            terminalQuantize?.Shader != BuiltinMaterial.Posterize)
            throw new Exception("Foreground room pass order, premultiplied underwater, or terminal fallback posterize mismatch");

        RoomEffectEvaluator.PlanForegroundRoom(emptyFx, 1.5, true, true, false, false, useCommonPostProcessing: false,
            _ => 1.0, fgPasses, out var disabledQuantize);
        if (fgPasses.Count != 0 || disabledQuantize != null)
            throw new Exception("useCommonPostProcessing=false must suppress foreground room filters and terminal posterize");

        Console.WriteLine("PASS Unified Step 6 emitters + playfield overlay, shader execution & room filter order checks");
    }

    sealed record TestBpm(double Time, double Beat, double Bpm) : ITempoSegment;
}
