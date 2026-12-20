using KenomaGMK.Core;
using KenomaGMK.Runtime.Behaviors;
using KenomaGMK.Runtime.Definitions;
using KenomaGMK.Runtime.Interludes;
using KenomaGMK.Runtime.Particles;
using KenomaGMK.Runtime.Profiles;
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
                {"version":2,"objectName":"obj_self_gimmick","extraMods":["storycheck2"],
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
            Near(story.FeedbackOpacity(1), 1, "SELF rewind before interlude");
        }
        finally { Directory.Delete(defDir, true); }
        var timeline = new GimmickTimeline(chart, new GimmickTimeline.Options
        {
            Duration = 4,
            BaseBpm = 60,
            ScrollSpeed = 3,
            Native = native
        });
        Near(timeline.Get("scrollspeed", 1), 4.5, "scrollspeed initial midpoint");
        timeline.SetScrollSpeed(5);
        Near(timeline.Get("scrollspeed", 1), 5.5, "SetScrollSpeed re-evaluates 573613 from new default");
        Near(timeline.Get("alias_x", 1), 10, "ModAliases resolved");
        var forked = timeline.ForkForRender(chart, native);
        Near(forked.Get("alias_x", 1), 10, "ForkForRender preserves evaluation");
        Check(timeline.Particles.Any(static p => p.Burst && p.FollowPower && p.Saturation > 0.99f),
            "side burst preserves rainbow saturation (e34cef6)");
        Near(timeline.Callbacks.Single(c => c.Name == "seq_slash").Value, 51, "sequence slash callback records duration-derived instance count");
        Near(timeline.Callbacks.Single(c => c.Name == "seq_gun").Value, 1, "sequence gun callback records single instance count");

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
        Check(NativeNoteSkinState.Name(def, 0, _ => 0) == null, "NativeNoteSkinState empty rules");
        var price = new PriceDialogueState(timeline, chart, 2);
        Check(PriceDialogueState.Format(price.Banana).Length >= 4, "PriceDialogueState format");

        var interludeDef = new NativeInterludeDefinition
        {
            Trigger = "go",
            Steps = [new() { Speaker = "A", Text = "Hello", Duration = 2 }]
        };
        var route = new NativeInterludeRoute(new Chart { Mods = { new(1, 0, "linear", 0, 1, "go", -1, 0) } },
            new BpmMap(chart, 60, 0), [interludeDef]);
        Check(route.HasChanges && route.At(1.5)?.Resumed == false, "NativeInterludeRoute presentation hold");

        Console.WriteLine("PASS GimmickRuntime unified timeline, behaviors & particles checks");
    }
}
