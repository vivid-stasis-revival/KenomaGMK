using KenomaGMK.Graphics.Scene;
using KenomaGMK.Core;
using KenomaGMK.Graphics.Notes;
using KenomaGMK.Native;
using KenomaGMK.Runtime.Definitions;
using KenomaGMK.Runtime.Notes;
using KenomaGMK.Runtime.Skins;
using KenomaGMK.Runtime.Timeline;
using static KenomaGMK.Runtime.Notes.NoteFrameEvaluator;

internal static class NoteFrameChecks
{
    static void Check(bool ok, string message)
    {
        if (!ok) throw new InvalidOperationException("NoteFrame: " + message);
    }

    struct ArtProbe : INoteArtSink
    {
        public int Sprites, Strips, Fills;
        public int Partial;
        public void Sprite(NoteArtFrame frame,float x,float y,double alpha,float angle)
        {
            Check(frame.Base != null, "sprite frame absent");
            Sprites++;
            Partial = frame.PartialSlot;
        }
        public void Strip(NoteArtFrame frame,float x,float y,float height,float top,float fraction,double alpha)
        {
            Check(Sprites == 0 && frame.Base != null && top > 0 && fraction is > 0 and < 1,
                "clipped hold strip precedes both caps and preserves partial UV");
            Strips++;
        }
        public void Fill(KenomaGMK.Graphics.Rect rect, KenomaGMK.Graphics.Color color) => Fills++;
    }

    static void CheckArt()
    {
        var dir = Directory.CreateTempSubdirectory("kenoma-note-art-");
        try
        {
            foreach (string name in new[]{"chip","chip_mine","hold_head","hold_body_L","hold_body_R",
                "bumper_L","bumper_M","bumper_R","bumper_mine","judge_bumper_L","judge_bumper_M","judge_bumper_R"})
                File.WriteAllBytes(Path.Combine(dir.FullName,name+".png"),[1]);
            File.WriteAllText(Path.Combine(dir.FullName,"manifest.json"), """
                {"format":"legacy-vsnotes","logical_chip_size":[22,7],"logical_bumper_size":[45,7]}
                """);
            var art = new NoteArtwork(NoteSkinProfile.LoadDirectory(dir.FullName));
            var hold = new NoteDrawCommand(2,0,126,121,-100,1,0,true,false);
            var probe = new ArtProbe();
            art.Draw(hold,0,false,false,0,1,ref probe);
            Check(probe is {Sprites:2, Strips:1, Fills:0}, "hold head, body and tail");
            probe = default;
            art.Draw(hold with {HoldPressed=true},CustomScope.Legacy200Skin,false,false,0,1,ref probe);
            Check(probe is {Sprites:1, Strips:0, Fills:3}, "legacy stripes and tail");
            probe = default;
            art.Draw(hold with {Type=6,IsHold=false},0,true,false,0,1,ref probe);
            Check(probe.Sprites==0, "partial left mine hidden");
            art.Draw(hold with {Type=8,IsHold=false},0,true,false,0,1,ref probe);
            Check(probe is {Sprites:1,Partial:3}, "partial timing bumper");
            Check(NoteArtwork.ReplayLane(8,0,true)==6 && NoteArtwork.ReplayLane(0,0,true)==3, "mirrored lanes");
        }
        finally { dir.Delete(true); }
    }

    struct BatchProbe : INoteBatchSink
    {
        public int Count;
        public NoteDrawCommand Last;
        public void Draw(in NoteDrawCommand command, int skin) { Count++; Last = command; }
        public void Line(DrivenJudgmentLine line) { }
    }

    static void CheckBatch()
    {
        var map = new GimmickTimeline(new Chart(), new() { Duration = 5, BaseBpm = 120, ScrollSpeed = 3 });
        var batch = new NoteBatch();
        string[] skins = ["normal"];
        var note = new Note(1, 0, 0, 1, Note.EmptyExtra);
        var list = Enumerable.Repeat(note, 4097).ToArray();
        var preview = new NoteIndex(list);
        var replay = new ReplayNoteIndex(list, false);
        var probe = new BatchProbe();
        batch.Prepare(map, null, .99, .99, 0, 0, false, skins);
        batch.DrawPass(preview, false, false, false, 1, null, ref probe, ChartEngineMode.Managed);
        Check(probe.Count == list.Length, "full preview across chunk boundary");
        var expected = probe.Last;
        probe = default;
        batch.DrawPass(replay, 990, false, false, ref probe);
        Check(probe.Count == list.Length && probe.Last == expected, "replay and preview motion parity");
        var holds = new ReplayNoteIndex([note with { Type = 2, End = .8 }], true);
        holds.Observe(3, 0, 0);
        holds.Observe(3, 0, 2);
        holds.Observe(3, 0, 1);
        probe = default;
        batch.DrawPass(holds, 999, true, false, ref probe);
        Check(probe.Count == 1 && probe.Last.Lane == 3 && probe.Last.HoldPressed, "mirrored negative hold");
        batch.DrawPass(holds, 1000, true, false, ref probe);
        Check(probe.Count == 1, "late tick cannot revive released negative hold");
        holds.Reset();
        batch.Prepare(map, null, .98, .99, 10, 0, false, skins);
        batch.DrawPass(holds, 980, false, false, ref probe);
        Check(probe.Count == 2 && !probe.Last.HoldPressed, "seek reset independent of calibration");
    }

    public static void Run()
    {
        CheckArt();
        CheckBatch();
        Check(InReplayPass(2, NoteHoldPhase.Held, true, 90, 100) &&
              !InReplayPass(2, NoteHoldPhase.Held, false, 90, 100) &&
              InReplayPass(2, NoteHoldPhase.Released, true, 99, 100) &&
              !InReplayPass(2, NoteHoldPhase.Released, true, 100, 100) &&
              !InReplayPass(0, NoteHoldPhase.Held, true, 0, 0), "replay hold channel ownership");
        var passes = new List<string>();
        PlayfieldLayerBands.Execute(new(true,true,"rails",1,false,true,"hold",0,false,1)
            { DrawPressedHolds=true, DrawLegacyLaneBeams=true, DrawLegacyHitParticles=true },
            _ => {}, (_,_) => {}, held => passes.Add(held ? "held" : "notes"),
            legacy => passes.Add(legacy ? "legacy" : "modern"),
            (legacy, particles) => passes.Add(particles ? "particles" : "feedback"));
        Check(passes.SequenceEqual(["held","notes","feedback","legacy","particles"]), "legacy playfield pass order");
        passes.Clear();
        var ops = new PlayfieldLayerBands.Operations
        {
            Images = (_, _) => {},
            Notes = held => passes.Add(held ? "held" : "notes"),
            Beams = _ => passes.Add("beam"),
            Feedback = (_, _) => passes.Add("feedback"),
            Rails = _ => passes.Add("rails"),
            AfterRails = () => passes.Add("after"),
            RoomLayers = depth => passes.Add($"depth{depth}"),
            Stars = () => passes.Add("stars"),
            Composite = proxy => passes.Add(proxy ? "proxy" : "copy"),
            FixedJudgment = () => passes.Add("fixed"),
            RestartField = () => passes.Add("restart"),
            Flashes = () => passes.Add("flash"),
            BeforeHoldOverlay = () => passes.Add("before-hold"),
            HoldOverlay = _ => passes.Add("overlay"),
            BeforeNotes = () => passes.Add("before-notes"),
            ConsoleHold = () => passes.Add("console"),
            Subtitles = () => passes.Add("subtitles"),
            Checker = () => passes.Add("checker"),
            StoryBackdrop = () => passes.Add("story"),
            Covers = direct => passes.Add(direct ? "direct" : "covers")
        };
        PlayfieldLayerBands.Execute(new(true,false,"rails",1,true,true,"hold",0,false,1)
        {
            DrawPressedHolds=true, DrawModernLaneBeams=true, SplitFixedJudgmentUsesProxy=true,
            AfterRailsRoomLayerMaxDepth=497, DrawCustomDfFlashes=true, DrawOperationConsoleHoldOverlay=true,
            DrawPlayfieldSubtitles=true
        },true,true, key => key == "cover3" ? 1 : 0, ops);
        Check(passes.SequenceEqual(["rails","after","depth497","held","stars","proxy","fixed","restart",
            "flash","before-hold","overlay","before-notes","console","subtitles","checker","notes","beam",
            "feedback","story","copy","direct","restart"]), "bound playfield order");
        passes.Clear();
        PlayfieldLayerBands.Execute(default,false,false,_ => throw new Exception("unexpected cover lookup"),ops);
        Check(passes.SequenceEqual(["after","before-hold","before-notes","checker","story"]), "disabled field gates");
        var chart = new Chart { ObjectName = "obj_custom_gimmick" };
        void Set(string name, double value, double beat = 0) =>
            chart.Mods.Add(new ModEvent(beat, 0, "linear", value, value, name, -1, chart.Mods.Count));
        Set("freeze", 1, 2);
        Set("freeze", 0, 4);
        Set("driven", .35);
        Set("notealpind1", .8);
        Set("xoffsetind0", 8);
        Set("wave", 12);
        Set("beat", 40);
        Set("boost_time", 300);
        Set("boost_distance", 25);
        Set("changeskin", 4);
        var map = new GimmickTimeline(chart, new GimmickTimeline.Options
        {
            Duration = 10, BaseBpm = 120, ScrollSpeed = 3,
            Config = (key, fallback) => key == "ENABLE_SKIN_CHANGE" || fallback
        });
        var lanes = new MotionInput[8];
        var alpha = new double[8];
        var definition = new GimmickDefinition
        {
            SkinRules = [new() { Skin = "test", Start = 1, End = 2, HideTimingBumpers = true }]
        };
        NoteFrameState Frame(double time, double delay = 0) =>
            EvaluateFrame(map, definition, time, delay, 0, true, lanes, alpha);
        foreach (double delay in new[] { -50d, 0, 50 })
        foreach (double t in new[] { .9, 1, 1.5, 1.5, 2, 2.1, 1.1, .5 })
        {
            var f = Frame(t, delay);
            Check(f.VisualTime == t - delay / 1000 &&
                f.ScrollTime == (t >= 1 && t < 2 ? (1000 - delay) / 1000 : f.VisualTime), $"freeze {t}/{delay}");
            Check((f.NativeSkinName == "test") == (t >= 1 && t <= 2), "skin seek");
        }
        var independent = EvaluateFrame(map, definition, .5, 40, 0, true, lanes, alpha, .6);
        Check(independent.Time == .5 && independent.ScrollTime == .6 - .04, "separate song and control clocks");
        var frozen = EvaluateFrame(map, definition, 1.5, 40, 0, true, lanes, alpha, 1.6);
        Check(frozen.ScrollTime == .96 && frozen.VisualTime == 1.6 - .04, "independent freeze clock");
        var warpedChart = new Chart { ObjectName = "obj_custom_gimmick" };
        warpedChart.Mods.Add(new(0,0,"linear",50,50,"yoffsetb",-1,0));
        var warped = new GimmickTimeline(warpedChart, new() { Duration=3, ScrollWarp=VsvScroll.Parse(["addVelo(0,2)"]) });
        var warpLanes = new MotionInput[8];
        var warpedState = EvaluateFrame(warped, null, .5, 0, 0, true, warpLanes, new double[8]);
        var warpInput = BuildMotionInput(warped, warpedState, warpLanes, new Note(1,2,0,1.5,new Dictionary<int,object>()));
        Check(warpInput.Distance-warpInput.YOffset == 900 && warpInput.EndDistance-warpInput.YOffset == 1900,
            "VSV must warp head, tail, and shifted clock independently");
        var state = Frame(1) with { DrawUntilMs = 1000 };
        Check(state.CustomSkinIndex == 4 && ResolveCustomSkinIndex(map, 1, false) == 0, "legacy fallback");
        string[] names = ["normal", "test"];
        Check(ResolveSkinIndex(state.NativeSkinName, 4, names, true) == 1 &&
            ResolveSkinIndex(null, 4, names, true) == 4 && ResolveSkinIndex("missing", 4, names, true) == 0 &&
            ResolveSkinIndex("legacy200", 1, names, false) == 0, "skin priority");
        Check(alpha[1] == .8 && alpha[0] == 1 && lanes[0].XOffset == 8 && lanes[1].XOffset == 0, "lane overrides");
        Check(state.Wave == 12 && state.BeatMotion == 40 && lanes[0].BoostDistance == 25 && lanes[0].BoostTime == 600, $"motion {state.Wave} {state.BeatMotion} {lanes[0]}");
        Check(TryBuildDrivenLine(state, false, out var line) && line.Bounds.Y == (float)(144 - .35 * 120 / 60 * 3 * 22)
            && !TryBuildDrivenLine(state, true, out _), "driven");
        Check(ShouldHideTimingBumper(state, 8, 0, false) && !ShouldHideTimingBumper(state, 8, 0, true)
            && ShouldHideTimingBumper(state, 8, 1, true) && !ShouldHideTimingBumper(state, 1, 1, false), "bumper");
        Check(PartialSkinBlendState.NoteSlot(true, 7, 0) == -2 && PartialSkinBlendState.NoteSlot(true, 8, 0) == 3
            && !PartialSkinBlendState.UseLegacyBody(true, true, true, 1), "partial skin");
        var baseFrame = state with { Custom = false };
        Check(ComputeLatestStart(baseFrame, lanes) == Math.BitIncrement(1d), "base inclusive scan bound");
        var limitInput = lanes[0] with { Distance = 1050, YOffset = 100, EndDistance = 1300 };
        var output = new MotionOutput(0, 20, 10);
        Check(ApplyDistanceLimits(state, limitInput, false, ref output) && output.Y == 20 && output.EndY < -10000,
            "custom relative drawuntil clips only the tail");
        var stopped = state with { DrawStopMs = 951 };
        Check(!ApplyDistanceLimits(stopped, limitInput, false, ref output) &&
            ApplyDistanceLimits(stopped, limitInput, true, ref output), "custom drawstop excludes pressed holds");
        var auto = ComputeCandidateWindow(state, lanes, true, true);
        Check(!auto.UsePreviewSpans && auto.FromSeconds == .8 && auto.ToSeconds == Math.BitIncrement(1.15), "auto window");
        foreach (double scroll in new[] { 3d, 0, -3 })
        {
            var input = lanes[0] with { Scroll = scroll };
            double limit = ComputeFutureDistance(state, [input]);
            Check(scroll == 0 ? double.IsPositiveInfinity(limit) : double.IsFinite(limit) && limit > 0, "scroll window");
        }
        var hold = new Note(1, 2, 1, 2, new Dictionary<int, object>());
        foreach (double start in new[] { Math.BitDecrement(1), 1, Math.BitIncrement(1) })
            Check(FilterCandidate(hold with { Time = start }, start, 2, 2, start <= 1, false, baseFrame, out _) ==
                (start > 1 ? NoteCandidateDecision.StopScan : NoteCandidateDecision.Include), "drawuntil");
        foreach (var phase in new[] { NoteHoldPhase.Incoming, NoteHoldPhase.Held, NoteHoldPhase.Released })
        {
            bool pressed = phase != NoteHoldPhase.Incoming;
            Check(FilterCandidate(hold, pressed ? 1 : 1.1, 2, phase == NoteHoldPhase.Released ? 1 : 2,
                pressed, true, state, out var actual) == NoteCandidateDecision.Include && actual == phase, "phase");
            Check(TryBuildDrawCommand(map, state, alpha, hold, new MotionOutput(2, 250, -40), phase, pressed,
                false, out var visible, out var cmd) && visible && cmd.X == 151 && cmd.HoldPressed == pressed &&
                cmd.Alpha == (phase == NoteHoldPhase.Released ? .4 : .8), "hold command");
        }
        var bumper = hold with { Type = 8, Lane = 0 };
        Check(!TryBuildDrawCommand(map, state, alpha, bumper, new MotionOutput(0, 100, 100),
            NoteHoldPhase.Incoming, false, false, out var counted, out _) && counted, "hidden count");
        Check(TryBuildDrawCommand(map, state, alpha, bumper, new MotionOutput(0, 100, 100),
            NoteHoldPhase.Incoming, false, true, out _, out var wide) && wide.X == 137, "partial bumper");
        var motion = new MotionOutput(0, 100, 100);
        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 8192; i++)
        {
            var input = BuildMotionInput(map, state, lanes, hold);
            Check(input.Distance == 0 && TryBuildDrawCommand(map, state, alpha, hold, motion, NoteHoldPhase.Held,
                true, false, out _, out _), "dense hold");
        }
        Console.WriteLine($"PASS NoteFrameChecks; 8192 input/command pairs: {GC.GetAllocatedBytesForCurrentThread() - before} bytes");

    }
}
