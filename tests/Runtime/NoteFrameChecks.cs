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

    public static void Run()
    {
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
