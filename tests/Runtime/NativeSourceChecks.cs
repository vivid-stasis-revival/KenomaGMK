using KenomaGMK.Core;
using KenomaGMK.Graphics.Scene;
using KenomaGMK.Runtime.Behaviors;
using KenomaGMK.Runtime.Definitions;
using KenomaGMK.Runtime.Timeline;

internal static class NativeSourceChecks
{
    static void Check(bool ok, string message)
    {
        if (!ok) throw new InvalidDataException(message);
    }

    internal static void Run()
    {
        var def = new GimmickDefinition
        {
            Sprites = { ["sp_pixel"] = new() { Width=1, Height=1, FrameCount=1 } },
            RoomLayers = [
                new() { Name="plane", Depth=-100, ColorBgr=0x123456, AlphaMod="fade" },
                new() { Name="background", Depth=700 },
                new() { Name="hidden", Depth=-120, Visible=false }
            ]
        };
        var timeline = new GimmickTimeline(new Chart(), new() { Duration=1 });
        var scheduler = new GimmickDrawScheduler(def);
        var fill = scheduler.At(timeline, 0, GimmickStages.BeforeNotes, false).Single().Drawing;
        Check(fill.Depth == -100 && fill.AlphaMod == "fade" &&
              scheduler.At(timeline, 0, GimmickStages.BeforePost, true).Count == 0, "Incorrect field fill stage");
        List<NativeSpriteCommand> sprites = [];
        List<NativeRoomLayerFrame> rooms = [];
        GimmickStageEmitter.AppendOverlaysAndMaskLayers(def, [], 0, _ => .75, _ => 0, null, sprites);
        GimmickStageEmitter.AppendRoomLayers(def, [], 0, _ => .75, _ => 0, _ => 0, rooms);
        Check(sprites.Single() is { Stage:GimmickStages.BeforeNotes, Alpha:.75f, ColorBgr:0x123456 }
            && !rooms.Any(r => r.Name == "plane") && rooms.Any(r => r.Name == "background"),
            "Live fill missing or drawn twice");
        Check(def.RoomLayers.Count == 3 && def.Overlays.Count == 0, "Scheduling changed the source layer list");

        var stop = new GimmickDefinition { ExtraMods = ["stopmotionnoteskin"] };
        NativeNoteSkinState.BindGameplay(stop, "scene_gameplay_stopmotion");
        Check(NativeNoteSkinState.At(stop, 0, _ => 1) is {Skin:"stopmotion", HideTimingBumpers:true}
            && NativeNoteSkinState.Name(stop, 0, _ => 0) == "normal", "Stop-motion skin toggle");
        var self = new GimmickDefinition { ExtraMods = ["stopmotionnoteskin"] };
        NativeNoteSkinState.BindGameplay(self, "scene_gameplay_self");
        Check(NativeNoteSkinState.Name(self, 0, _ => 1) == null, "SELF inherited a foreign room's lane switch");
        var sg = new GimmickDefinition { ObjectName="obj_stargazers_gimmick" };
        NativeNoteSkinState.BindGameplay(sg, "scene_gameplay");
        foreach (double t in new[] {76.127,76.128,96.758,96.759,84})
            Check(NativeNoteSkinState.Name(sg, t, _ => 0) == (t is >=76.128 and <=96.758 ? "stargazers":"normal"),
                  "Stargazers boundary or reverse seek");
        Check(sg.SkinRules.Count == 0, "Runtime defaults must not become manifest overrides");
        var liveSkin = new GimmickDefinition { ObjectName="obj_stargazers_gimmick" };
        Check(NativeNoteSkinState.Name(liveSkin, 84, _ => 0) == "stargazers", "Direct live catalog skin missing");
        NativeNoteSkinState.BindGameplay(liveSkin, null, native: false);
        Check(NativeNoteSkinState.Name(liveSkin, 84, _ => 0) == null, "Explicit empty profile was ignored");
        var explicitSkin = new GimmickDefinition { ObjectName="obj_stargazers_gimmick", SkinRules=[new() { Skin="mine" }] };
        NativeNoteSkinState.BindGameplay(explicitSkin, null);
        Check(NativeNoteSkinState.Name(explicitSkin, 84, _ => 0) == "mine", "Supplied skin lost");
        foreach (var name in new[] {"obj_extendnova_gimmick", "obj_sekaisen_gimmick"})
        {
            var item = new GimmickDefinition { ObjectName=name };
            NativeNoteSkinState.BindGameplay(item, null);
            Check(NativeNoteSkinState.Name(item, 0, mod => mod == "en_whiteoverlay" ? 1 : 0) == "extendnova",
                  "White overlay did not switch lanes");
        }

        var checker = new GimmickDefinition { Checkerboard=true, ExtraMods=["angelstar_checker_set"] };
        var block = new VsbBlock(0, 1, "obj_test", [new VsbMod(0,0,1,0,1,0,1,129,-1)], []);
        var engine = new GimmickSteppedEngine(block, [new BpmMap.Segment(0,0,120)], 0, 1, "ENCORE", checker);
        var live = new NativeSteppedBehaviors();
        live.Reset(engine);
        engine.Set("curcolor", 125);
        engine.Advance(500, false, null, "scene_gameplay",
            onAfterStep: (time,dt) => live.Step(checker, engine, time, dt, 1, []));
        Check(live.CheckerFrame(checker,engine) is {Mode:1, Generation:1, ColorBgr:255},
              "Untinted checker needs the native stage and a red fallback");
        checker.CheckerMode = 0;
        checker.Behaviors.Add(new() { Type="checker-tint" });
        Check(live.CheckerFrame(checker,engine) is {Mode:0, Generation:1, ColorBgr:not 255},
              "Explicit checker mode or color ignored");
        Check(engine.Value("noteoverlayalp") == 1, "Live note overlay must default to visible");
        Console.WriteLine("PASS raw room fill, lane switches, checker state and native opacity defaults");
    }
}
