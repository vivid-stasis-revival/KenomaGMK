using KenomaGMK.Core;
using KenomaGMK.Runtime.Behaviors;
using KenomaGMK.Runtime.Definitions;
using KenomaGMK.Runtime.Effects;
using Pipeline = KenomaGMK.Graphics.Scene.RenderPipeline;
using KenomaGMK.Runtime.Interludes;
using KenomaGMK.Runtime.Particles;
using KenomaGMK.Runtime.Profiles;
using KenomaGMK.Runtime.Sequence;
using KenomaGMK.Runtime.Timeline;

internal static class GimmickRuntimeChecks
{
    sealed class TestAssetResolver : INativeAssetResolver
    {
        public bool TryResolveSprite(string name, GimmickSprite declaration, out GimmickSprite resolved)
        {
            resolved = declaration;
            return true;
        }
    }

    internal static void Run()
    {
        void Check(bool ok, string msg) { if (!ok) throw new InvalidDataException("GimmickRuntime check failed: " + msg); }
        void Near(double a, double b, string msg) => Check(Math.Abs(a - b) < 1e-6, $"{msg} ({a} != {b})");
        NativeSourceChecks.Run();

        // The rendering pass and the chart identity do not decide which alpha to use.
        var globals = new Dictionary<string, double> { ["uialpha"] = .25 };
        var frame = new KenomaGMK.Graphics.Scene.SceneFrame(0, 0, false, false, [], globals, [], []);
        foreach (var defn in new GimmickDefinition?[] { null, new(), new() { HudBeforePost = true } })
        {
            var policy = RoomEffectEvaluator.BuildPolicy(defn, "renamed", "room", Pipeline.ProxyBoundary.Field, true, _ => 0);
            var sample = frame with { Policy = policy };
            Check(policy.FadeFixedHudWithUiAlpha && !policy.FadeFeedbackWithUiAlpha, "Ordinary HUD policy");
            foreach (double alpha in new[] { 0d, .25, 1d })
            {
                globals["uialpha"] = alpha;
                Near(sample.FixedHudAlpha, alpha, "Fixed HUD tracks uialpha");
                Near(sample.FeedbackAlpha, 1, "Judgement and combo stay visible");
            }
        }
        globals["uialpha"] = .25;
        globals["fade_in_track"] = 1;
        Near(frame.FeedbackAlpha, .25, "Live fade_in_track");
        globals.Remove("fade_in_track");
        var introFade = new GimmickCallbackFade { Callback = "begin", Duration = 9,
            RequireResourceRoom = "intro", RestartUntilInitialCompletion = true };
        var introDef = new GimmickDefinition { CallbackFades = { ["bgalph"] = introFade, ["uialpha"] = introFade } };
        var intro = frame with {
            Policy = RoomEffectEvaluator.BuildPolicy(introDef, "renamed", "intro", Pipeline.ProxyBoundary.None, true, _ => 0),
            Events = [new("begin", 1000, 0, 0, 0, 0, 0), new("begin", 3000, 0, 0, 0, 0, 1)] };
        Near((intro with { TimeMs = 10000 }).FeedbackAlpha, 1, "Intro ends at first callback plus duration");
        Near((intro with { TimeMs = 9999 }).FeedbackAlpha, .25, "Intro rewind");
        Near((intro with { TimeMs = 10000 }).FixedHudAlpha, .25, "HUD still fades after intro");
        Check(!RoomEffectEvaluator.BuildPolicy(introDef, "renamed", "other", Pipeline.ProxyBoundary.None, true, _ => 0)
            .FadeFeedbackWithUiAlpha, "Room guard");

        var app = Pipeline.LogicalExtent;
        var drawable = Pipeline.SourceGrid(1280);
        var filter = new GimmickDefinition
        {
            SceneComposite = "filter-chain", CompositeAfterGui = true, CompositeSource = "application",
            CompositeLifecycle = new() { Initial = true, Create = ["start"], Destroy = ["stop"] }
        };
        CustomTimeline.Callback[] lifecycle = [new(2, "stop", 1, 0), new(4, "start", 1, 1)];
        (Pipeline.Extent Application, string? Composite) Surfaces(double time, bool effects = true) =>
            FrameBinding.ResolveSurfaces(app, drawable, filter, lifecycle, time, Pipeline.ProxyBoundary.None, effects);
        Check(Surfaces(0) == (drawable, "filter-chain") && Surfaces(2) == (app, null) &&
              Surfaces(4) == (drawable, "filter-chain") && Surfaces(3) == (app, null) &&
              Surfaces(1, false) == (app, null), "GUI End filter setup, cleanup and reverse seek");
        Check(FrameBinding.ResolveSurfaces(drawable, app, filter, lifecycle, 0, Pipeline.ProxyBoundary.None, true)
            .Application == drawable, "Filter setup reduced the configured source resolution");
        filter.CompositeSource = "final";
        Check(Surfaces(0) == (app, "filter-chain"), "Final-only filter resized the application");

        // 1. GimmickTimeline: compilation, SetScrollSpeed, ForkForRender, side-burst rainbow saturation (e34cef6), NativeFunctions.
        var def = new GimmickDefinition
        {
            ObjectName = "obj_test_native",
            CompleteObject = true,
            Defaults = new() { ["uialpha"] = 1 },
            ModAliases = new() { ["alias_x"] = "prx" },
            Sprites = new() { ["sp_flash"] = new() { Frames = ["flash.png"] } },
            FunctionPrograms = new()
            {
                ["orbit"] = new() { Kernel = "orbit-primary" }
            },
            Callbacks = new()
            {
                ["flash"] = [new() { Sprite = "sp_flash", Stage = GimmickStages.BeforePost, Depth = 0, Lifetime = 1, LatestOnly = true }]
            },
            Sequence = new()
            {
                Mods = new() { ["slash"] = "seq_slash", ["gun"] = "seq_gun" }
            }
        };
        string defDir = Path.Combine(Path.GetTempPath(), "kenoma-gmk-rt-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(defDir);
        NativeGimmickProfile native;
        var chart = new Chart { ObjectName = "obj_test_native", Proxies = 2 };
        chart.Mods.Add(new(0, 2, "linear", 573613, 6, "scrollspeed", -1, 0));
        chart.Mods.Add(new(1, 0, "linear", 0, 10, "prx", -1, 1));
        chart.Mods.Add(new(0, 0, "linear", 1, 1, "rainbow", -1, 2));
        chart.Mods.Add(new(1, 0, "linear", 0, 2, "pburstleft", -1, 3));
        chart.Mods.Add(new(0.5, 0, "linear", 0, 1, "flash", -1, 4));
        chart.Mods.Add(new(0.75, 0, "linear", 0, 1, "flash", -1, 5));
        chart.Mods.Add(new(1.5, 0.05, "linear", 0, 0, "seq_slash", -1, 6));
        chart.Mods.Add(new(1.6, 0, "linear", 0, 0, "seq_gun", -1, 7));
        chart.PerFrame.Add(new(0, 2, "orbit"));
        try
        {
            string defPath = Path.Combine(defDir, "manifest.json");
            File.WriteAllText(defPath, KenomaJson.SerializeToNode(def)!.ToJsonString());
            native = NativeGimmickProfile.Load(chart, new NativeGimmickProfile.LoadOptions
            {
                ExplicitDefinitionPath = defPath,
                Profile = "obj_test_native",
                AssetResolver = new TestAssetResolver()
            });

            var self = new Chart { ObjectName = "obj_self_gimmick" };
            self.Mods.Add(new(0, 0, "linear", 0, 0, "uialpha", -1, 0));
            self.Mods.Add(new(2, 0, "linear", 0, 1, "storycheck2", -1, 1));
            self.Mods.Add(new(4, 3, "linear", 0, 1, "uialpha", -1, 2));
            File.WriteAllText(defPath, """
                {"version":2,"objectName":"obj_self_gimmick","fadeInTrack":true,"extraMods":["storycheck2"],
                 "signals":{"storycheck2":{"signal":"storycheck2"}},
                 "interludes":[{"trigger":"storycheck2","steps":[{"text":"test"}]}]}
                """);
            var selfProfile = NativeGimmickProfile.Load(self, new NativeGimmickProfile.LoadOptions
            {
                ExplicitDefinitionPath = defPath, AssetResolver = new TestAssetResolver()
            });
            var story = new GimmickTimeline(self, new GimmickTimeline.Options
                { BaseBpm = 60, Duration = 10, Native = selfProfile });
            Near(story.FeedbackOpacity(2), 0, "SELF frozen dialogue");
            Near(story.FeedbackOpacity(4), 0, "SELF before fade");
            Near(story.FeedbackOpacity(5.5), .5, "SELF feedback follows uialpha");
            Near(story.FeedbackOpacity(7), 1, "SELF feedback restored");
            Near(story.FeedbackOpacity(1), 0, "Source enables fade_in_track in Create, not at dialogue start");
        }
        finally { Directory.Delete(defDir, true); }
        var timeline = new GimmickTimeline(chart, new GimmickTimeline.Options
        {
            Duration = 4,
            BaseBpm = 60,
            ScrollSpeed = 3,
            Native = native
        });
        // Exercise every declared offline dispatch path. A new capability must have an
        // implementation, not just a manifest entry accepted by the validator.
        var previousBehaviors = native.Data!.Behaviors;
        var previousConsole = native.Data.Console;
        try
        {
            foreach (var type in NativeGimmickCapabilities.Types)
            {
                native.Data.Behaviors = [new() { Type = type }];
                var offline = new NativeOfflineBehaviorState(timeline, chart, 4);
                offline.Append(1, 1, _ => 0, 0, 0, false, false, [], [], [], [], [], clockText: "12:00");
            }
            native.Data.Behaviors = [new() { Type = "future-component" }];
            var unknown = new NativeOfflineBehaviorState(timeline, chart, 4);
            Check(unknown.HasComponents, "new behavior defaults to shared stage dispatch");
            bool rejected = false;
            try { new NativeOfflineBehaviorState.ComponentBatch().Evaluate(unknown, 1, _ => 0, 0, 0, false); }
            catch (NotSupportedException e) when (e.Message.Contains("future-component")) { rejected = true; }
            Check(rejected, "unimplemented behavior may not silently disappear");

            native.Data.Behaviors = [new() { Type = "lyric-sprite" }];
            var lyrics = new NativeOfflineBehaviorState(timeline, chart, 4);
            Check(lyrics.HasComponents, "lyrics use the same shared stage path as ordinary behaviors");
            var lyricEvents = lyrics.Events;
            Check(lyricEvents.Length > 0, "lyric fixture requires an event slot");
            lyricEvents[0] = new("lwtext", 0, 0, 0, 2, 1, 0);
            var lyricBatch = new NativeOfflineBehaviorState.ComponentBatch();
            var lyricFrame = lyricBatch.Evaluate(lyrics, 1, _ => 1, 0, 0, false);
            Check(lyricFrame.Sprites is [{ Sprite: "sp_lastwish_text", Frame: 1, Stage: GimmickStages.Gui }],
                "one GUI lyric in shared batch");
            var remainingSprites = new List<KenomaGMK.Graphics.Scene.NativeSpriteCommand>();
            lyrics.Append(1, 1, _ => 1, 0, 0, false, true, remainingSprites, [], [], [], [],
                batch: NativeOfflineBehaviorState.Batch.SceneBindings);
            Check(remainingSprites.Count == 0, "scene bindings must not duplicate GUI lyrics");

            native.Data.Behaviors = [new() { Type = "target-track" }, new() { Type = "room-fx" },
                new() { Type = "instruction-panel" }];
            foreach (bool stagesOnly in new[] { false, true })
            {
                var offline = new NativeOfflineBehaviorState(timeline, chart, 4);
                var labels = new List<KenomaGMK.Graphics.Scene.NativeTextCommand>();
                var fills = new List<KenomaGMK.Graphics.Scene.NativeRectCommand>();
                var images = new List<KenomaGMK.Graphics.Scene.NativeSpriteCommand>();
                offline.Append(1, 1, _ => 1, 0, 0, false, true, images, fills, [], labels, [],
                    batch: stagesOnly ? NativeOfflineBehaviorState.Batch.Components : NativeOfflineBehaviorState.Batch.All);
                Check(labels[0].Text == "YOU" && labels[1].Text == "TARGET" &&
                    images[0].Sprite == "sp_cg_train" && images[0].DrawOrder > labels[1].DrawOrder,
                    "target-track ordering across command buffers");
                Check(offline.Instructions != null && (fills.Count == 0) == stagesOnly,
                    "stage-only sampling must include input without duplicating room effects");
                if (!stagesOnly)
                {
                    Check(fills[0].DrawOrder > images[0].DrawOrder, "native manifest order");
                    var scratch = new NativeOfflineBehaviorState.ComponentBatch();
                    var staged = scratch.Evaluate(offline, 1, _ => 1, 0, 0, false);
                    Check(staged.Text.Count == labels.Count && staged.Rectangles.Count == 0, "shared component selection");
                    labels.Clear(); fills.Clear(); images.Clear();
                    offline.Append(1, 1, _ => 1, 0, 0, false, true, images, fills, [], labels, [],
                        batch: NativeOfflineBehaviorState.Batch.SceneBindings);
                    Check(fills.Count == 1 && labels.Count == 0 && images.Count == 0, "components must execute once");
                }
            }
            native.Data.Behaviors = [new() { Type = "crt-console" }, new() { Type = "instruction-panel" }];
            native.Data.Console = new() { BarColors = [0xabcdef], BarTexts = ["status"] };
            foreach (bool stagesOnly in new[] { false, true })
            {
                var batch = new NativeOfflineBehaviorState(timeline, chart, 4);
                var labels = new List<KenomaGMK.Graphics.Scene.NativeTextCommand>();
                var images = new List<KenomaGMK.Graphics.Scene.NativeSpriteCommand>();
                batch.Append(1, 1, _ => 1, 0, 0, false, true, images, [], [], labels, [],
                    inputLabels: ["q", "w", "e", "r"], tutorialCover: false,
                    batch: stagesOnly ? NativeOfflineBehaviorState.Batch.Components : NativeOfflineBehaviorState.Batch.All);
                Check(labels.Any(c => c.Text == "status" && c.Stage == GimmickStages.BeforePlayfield) &&
                    images.Any(c => c.Sprite == "sp_stopmotion_opbar" && c.Stage == GimmickStages.BeforePlayfield) &&
                    images.Any(c => c.Sprite == "sp_holdnote_overlay_stopmotion" && c.Stage == GimmickStages.BeforeNotes),
                    "console scene and hold overlay must not collapse into one pass");
                Check(labels.Where(c => c.Stage == GimmickStages.Gui).Select(c => c.Text).SequenceEqual(["Q","W","E","R"])
                    && images.All(c => c.Stage != GimmickStages.Cover), "tutorial key mapping and cover option");
            }
        }
        finally
        {
            native.Data.Behaviors = previousBehaviors;
            native.Data.Console = previousConsole;
        }
        Near(timeline.Get("scrollspeed", 1), 4.5, "scrollspeed initial midpoint");
        timeline.SetScrollSpeed(5);
        Near(timeline.Get("scrollspeed", 1), 5.5, "SetScrollSpeed re-evaluates 573613 from new default");
        Near(timeline.Get("alias_x", 1), 10, "ModAliases resolved");
        var forked = timeline.ForkForRender(chart, native);
        Near(forked.Get("alias_x", 1), 10, "ForkForRender preserves evaluation");
        Check(timeline.Particles.Any(static p => p.Burst && p.FollowPower && p.Saturation > 0.99f),
            "side burst preserves rainbow saturation (e34cef6)");
        Near(timeline.Callbacks.Single(c => c.Name == "seq_slash").Value, 6, "50 ms slash callback repeats once plus five");
        Near(timeline.Callbacks.Single(c => c.Name == "seq_gun").Value, 1, "sequence gun callback records single instance count");
        Check(NativeSequenceEmitter.SlashCount(def.Sequence, "seq_slash", 0) == 1 &&
              NativeSequenceEmitter.SlashCount(def.Sequence, "seq_slash", 5) == 2 &&
              NativeSequenceEmitter.SlashCount(def.Sequence, "seq_slash", 15) == 2 &&
              NativeSequenceEmitter.SlashCount(def.Sequence, "seq_slash", 96.77) == 11 &&
              NativeSequenceEmitter.SlashCount(def.Sequence, "lr_slash", 100) == null,
            "Sequence slash repeat uses milliseconds and midpoint-to-even without claiming unrelated events");

        var liveDef = new GimmickDefinition
        {
            FixedBpm = 150, Sequence = def.Sequence, ExtraMods = ["seq_slash", "seq_gun"]
        };
        var liveBlock = new VsbBlock(0, 0, "obj_test_native", [
            new(0, 0, 0, .25f, 1, 1, 1, 129, -1),
            new(1, 0, 0, .25f, 1, 1, 9, 130, -1)], []);
        var live = new GimmickSteppedEngine(liveBlock, [], 0, 3, "OPENING_STORY", liveDef);
        live.Advance(0, false, null, "scene_gameplay");
        Check(live.Events.Count == 2 && live.Events[0].Value == 11 && live.Events[1].Value == 1,
            "Raw sequence roles must fire without redundant callback declarations");

        var glitch = new GimmickScalar { Constant = .1, DifficultyScale = new() { ["OPENING"] = .2, ["ENCORE"] = .333 } };
        Near(glitch.Evaluate(0, 0, _ => 0, "OTHER"), .1, "Unknown custom difficulty retains unit scale");
        glitch.DifficultyScale["MIDDLE"] = .25;
        glitch.DifficultyScale["FINALE"] = .333;
        Near(live.Scalar(glitch, 0, 0), .0333, "OPENING_STORY must not match the literal OPENING branch");
        Near(glitch.Evaluate(0, 0, _ => 0, "OPENING"), .02, "Ordinary OPENING keeps its scale");
        Near(glitch.Evaluate(0, 0, _ => 0, "ENCORE_STORY"), .0333, "Story shader uses ENCORE scale");
        Near(glitch.Evaluate(0, 0, _ => 0, "PRELUDE"), .0333, "PRELUDE uses the unmodified shader values");
        glitch.DifficultyScale!["ENCORE_STORY"] = .5;
        Near(glitch.Evaluate(0, 0, _ => 0, "ENCORE_STORY"), .05, "Explicit story override wins");

        var scheduler = new GimmickDrawScheduler(def);
        var cmds = scheduler.At(timeline, 0.8, GimmickStages.BeforePost, notes: true);
        Check(cmds.Count == 1 && cmds[0].EventIndex == 1, "GimmickDrawScheduler LatestOnly keeps latest callback");

        // 2. RoomLayer timeline helpers.
        var layer = new GimmickRoomLayer { Visible = true, Alpha = 0.5, AlphaMod = "uialpha", OffsetX = 10, ScrollX = 5 };
        Near(GimmickRoomLayerTimeline.Alpha(layer, timeline, 1), 0.5, "RoomLayer Alpha");
        Near(GimmickRoomLayerTimeline.X(layer, 2), 20, "RoomLayer X");
        Near(GimmickRoomLayerTimeline.Wrap(-3, 10), 7, "RoomLayer Wrap");

        // 3. Particle systems + Behavior controllers + Interlude route.
        var ddChart = new Chart();
        ddChart.Mods.Add(new(0.5, 0, "linear", 0, 2, "chorus_satalli_alli_particles", -1, 0));
        var dd = new DirectionalDustTimeline(timeline, ddChart, 3);
        Check(dd.Diamonds.Count == 4, "DirectionalDustTimeline count=2 * 2 duplicates");

        var maskedChart = new Chart();
        maskedChart.Mods.Add(new(0.1, 0, "linear", 0, 1, "spawn_centerrect_red", -1, 0));
        var masked = new MaskedStarFieldState(timeline, maskedChart, 2);
        Check(masked.CenterRects.Count == 1 && masked.CheckerAt(1) != null, "MaskedStarFieldState");
        var outlines = new GimmickDefinition();
        outlines.Sprites["sp_pixel"] = new() { Width = 1, Height = 1, FrameCount = 1 };
        foreach (bool red in new[] { true, false })
        {
            string name = red ? "sp_sc_centerrect_red" : "sp_sc_centerrect_black";
            outlines.Sprites[name] = new() { Width = 16, Height = 16, FrameCount = 6 };
            masked.CenterRects.Clear();
            masked.CenterRects.Add(new(0, red));
            var edges = new List<KenomaGMK.Graphics.Scene.NativeSpriteCommand>();
            int order = 0;
            NativeOfflineBehaviorEmitter.EmitCenterRects(masked, outlines, .1, edges, ref order);
            Check(edges.Count == 4 && edges.All(e => e.Stage == GimmickStages.BehindMask &&
                e.Sprite == "sp_pixel" && e.ColorBgr == (red ? 255u : 0u)), "centerrect mask and tint");
            Check(edges[0].Scale == new System.Numerics.Vector2(161, 3) &&
                edges[2].Scale == new System.Numerics.Vector2(3, 85), "centerrect frame 3 fixed margins");
            edges.Clear();
            NativeOfflineBehaviorEmitter.EmitCenterRects(masked, outlines, .5, edges, ref order);
            Check(edges.Count == 4 && edges[0].Scale.Y == 1 && edges[2].Scale.X == 1,
                "centerrect frame 1 stays one pixel");
            edges.Clear();
            NativeOfflineBehaviorEmitter.EmitCenterRects(masked, outlines, 1, edges, ref order);
            Check(edges.Count == 0, "centerrect expires");
        }

        var sideStars = new SideStarFieldState(timeline, chart, 2);
        Check(sideStars.Stars.Count == 0, "SideStarFieldState initializes cleanly");

        var layered = new LayeredParticlesState(timeline);
        Check(double.IsPositiveInfinity(layered.EndingTime), "LayeredParticlesState default EndingTime");

        Check(LoreleiSides.At("lr_sides_blue", 0.1).Count() == 2, "LoreleiSides pair");
        var lifeDef = new GimmickLifecycleDefinition { Initial = false, Create = ["flash"] };
        Check(!GimmickLifecycle.At(lifeDef, timeline.Callbacks, 0.1) && GimmickLifecycle.At(lifeDef, timeline.Callbacks, 0.8),
            "GimmickLifecycle create gate");
        var sw = PersistentSpriteTextState.Sample([new(0.5, "lwtext", 2, 0), new(1.0, "lwtext", 6, 1)], 1.5);
        Check(sw != null && sw.Frame == 1 && Math.Abs(sw.Alpha - 0.5) < 1e-6, "PersistentSpriteTextState fade");

        var dialogue = new SpriteDialogueState(timeline);
        Check(!dialogue.PictureAt(0).Visible, "SpriteDialogueState default hidden");
        var sel = new SpriteSelectionState(timeline, "sel", 3);
        Check(sel.At(0) == 0, "SpriteSelectionState default 0");
        Check(ExtendnovaHudState.Shake(timeline, new ScoreState(chart, timeline.Bpm), 0.5, "uialpha") == (0, 0), "ExtendnovaHudState no hits");
        Check(new InputInstructionState(timeline, 1).CoverDestroyedAt == double.PositiveInfinity, "InputInstructionState empty");
        Check(NativeDesktopState.Windows(timeline, 0.5).Count == 1, "NativeDesktopState center window");
        var desktop = new GimmickDefinition { Desktop = new() };
        desktop.Sprites["sp_disboard"] = new() { Width = 180, Height = 55, FrameCount = 1 };
        float? Notice(double beat)
        {
            List<KenomaGMK.Graphics.Scene.NativeSpriteCommand> sprites = [];
            int order = 0;
            NativeBehaviorEmitter.EmitDesktop(desktop, beat, "ENCORE", 8, _ => 0, "", sprites, [], [], [], ref order);
            return sprites.SingleOrDefault(sprite => sprite.Sprite == "sp_disboard")?.Position.X;
        }
        Check(Notice(283.74) == null && Notice(283.75) == 320 && Notice(285.5) == 230 &&
              Notice(287.5) == null && Notice(283.75 + .25 * 145 / 60) == 241.25f, "Desktop notification timing and rewind");
        Check(NativeNoteSkinState.Name(def, 0, _ => 0) == null, "NativeNoteSkinState empty rules");
        var price = new PriceDialogueState(timeline, chart, 2);
        Check(PriceDialogueState.Format(price.Banana).Length >= 4, "PriceDialogueState format");

        var interludeDef = new NativeInterludeDefinition
        {
            Trigger = "go",
            Steps = [new() { Speaker = "A", Text = "Hello", Duration = 2 },
                new() { Actions = [new() { Kind = "maximize-resolution" }, new() { Kind = "resume" }] }]
        };
        var route = new NativeInterludeRoute(new Chart { Mods = { new(1, 0, "linear", 0, 1, "go", -1, 0) } },
            new BpmMap(chart, 60, 0), [interludeDef]);
        Check(route.HasChanges && route.At(1.5)?.Resumed == false, "NativeInterludeRoute presentation hold");
        double resume = route.Entries.Single().End;
        Check(!route.MaximizeApplicationAt(resume - .01) && route.MaximizeApplicationAt(resume) &&
              route.MaximizeApplicationAt(resume + 5) && !route.MaximizeApplicationAt(0), "Interlude surface state persisted or rewound incorrectly");

        Console.WriteLine("PASS GimmickRuntime unified timeline, behaviors & particles checks");
    }
}
