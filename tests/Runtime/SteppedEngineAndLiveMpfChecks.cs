using KenomaGMK.Core;
using KenomaGMK.Runtime.Definitions;
using KenomaGMK.Runtime.Mpf;
using KenomaGMK.Runtime.Timeline;

/// <summary>验证 GimmickSteppedEngine、NativeFunctionKernels 与 MpfLiveRuntime 的公共逻辑。</summary>
internal static class SteppedEngineAndLiveMpfChecks
{
    static void Check(bool cond, string msg)
    {
        if (!cond) throw new InvalidDataException(msg);
    }

    internal static void Run()
    {
        // 1. Stepped engine CURRENT_FROM resolution + note motion
        var bpm = new BpmMap(new Chart(), 120, 0);
        var block = new VsbBlock(0, 1, "obj_base_gimmick",
        [
            new VsbMod(0, 0, 0f, 2f, 1, 1f, 3f, (byte)ModCatalog.TryEncode("velocity")!, -1),
            new VsbMod(1, 0, 1f, 2f, 1, 573613f, 5f, (byte)ModCatalog.TryEncode("velocity")!, -1),
            new VsbMod(2, 0, 0f, 0f, 1, 2f, 2f, (byte)ModCatalog.TryEncode("scrollind0")!, -1),
            new VsbMod(3, 0, 0f, 2f, 1, 11f, 19f, (byte)ModCatalog.TryEncode("pburstleft")!, -1)
        ], []);
        var engine = new GimmickSteppedEngine(block, bpm.Segments.Select(s => (ITempoSegment)new TempoSegmentMs(s.Time * 1000, s.Beat, s.Bpm)).ToArray(), 0, 2, "ENCORE", null);
        engine.Advance(0, seek: false, frameDeltaMs: null, resolvedRoom: "scene_gameplay");
        Check(Math.Abs(engine.Value("velocity") - 1) < 1e-6, "Stepped engine initial velocity");
        Check(engine.Bursts.Single().Left == 11, "Stepped engine initial left burst");
        engine.Advance(500, seek: false, frameDeltaMs: 16, resolvedRoom: "scene_gameplay");
        Check(Math.Abs(engine.Value("velocity") - 2) < 1e-6, "Stepped engine velocity midpoint at 500ms");
        Check(engine.Bursts.Single().Left == 15, "Stepped engine left burst interpolation at 500ms");
        Check(Math.Abs(engine.Value("pburstleft")) < 1e-9, "Stepped engine resets burst channel");
        engine.Advance(1000, seek: false, frameDeltaMs: 16, resolvedRoom: "scene_gameplay");
        Check(Math.Abs(engine.Value("velocity") - 3.5) < 1e-6, "Stepped engine CURRENT_FROM at activation after older active tween");

        var resetDef = new GimmickDefinition { ExtraMods = ["reset_scrollspeed"], CallbackMods = ["reset_scrollspeed"] };
        var resetBlock = new VsbBlock(0, 0, "obj_custom_gimmick", [
            new(0,0,0,0,1,9,9,(byte)ModCatalog.TryEncode("scrollspeed")!,-1),
            new(1,0,1,4,1,100,99,129,-1)], []);
        var resetEngine = new GimmickSteppedEngine(resetBlock,
            [new TempoSegmentMs(0,0,120)], 0, 2.6, "FINALE", resetDef);
        resetEngine.Advance(0,false,null,"scene_gameplay");
        Check(resetEngine.Value("scrollspeed")==9, "pre-reset stepped scroll");
        resetEngine.Advance(500,false,null,"scene_gameplay");
        Check(resetEngine.Value("scrollspeed")==2.6, "global start callback resets to player scroll");
        resetEngine.Advance(0,true,null,"scene_gameplay");
        Check(resetEngine.Value("scrollspeed")==9, "backward seek before reset");

        // 2. NativeFunctionKernels parity between stateless and stepped execution
        var program = new GimmickFunctionProgram
        {
            Kernel = "orbit-quad",
            Parameters = new Dictionary<string, double>()
        };
        double toggle = 1;
        var globals = new Dictionary<string, double> { ["spinradius"] = 2, ["spiny"] = 0.5 };
        var pState = Enumerable.Range(0, 4).Select(_ => new Dictionary<string, double>()).ToArray();
        NativeKernelEvaluator.ExecuteStepped(program, 2.5, 4,
            (n, p) => p >= 0 ? pState[p].GetValueOrDefault(n) : globals.GetValueOrDefault(n),
            (p, n, v) => pState[p][n] = v,
            (n, v) => globals[n] = v,
            ref toggle);
        Check(NativeKernelEvaluator.TryEvaluateStatelessChannel(program, "prx", 2, 2.5, (n, p) => globals.GetValueOrDefault(n), out double statPrx)
            && Math.Abs(statPrx - pState[2]["prx"]) < 1e-9, "NativeFunctionKernels orbit-quad parity");

        // 3. MpfLiveRuntime activation write + side burst + seek replay
        var dir = Directory.CreateTempSubdirectory("kenoma-mpf-live-");
        try
        {
            Directory.CreateDirectory(Path.Combine(dir.FullName, "cmpf"));
            string chartPath = Path.Combine(dir.FullName, "ENCORE.vsc");
            File.WriteAllText(Path.Combine(dir.FullName, "cmpf", "GLOBAL.livepulse.vsmpf"),
                "::Init::\nset_mod_val(\"pburstleft\", 3);\nset_mod_val(\"prx\", 42);\n::Main::\n");
            var adapter = new MpfOfflineGameState(1000);
            var dummyAdapter = new OfflineMpfAdapter(adapter);
            var live = new MpfLiveRuntime(chartPath, [new FrameEvent(0, 4, "livepulse")], bpm, 1, dummyAdapter,
                static (_, _, _) => default, static (_, _, _) => 0, static (_, _, _, _) => { });
            live.Advance(0.5, seek: false);
            Check(live.Get("prx", 0.5, -1) == 42 && live.SideBursts.Single().Count == 3, "MpfLiveRuntime live advance & burst");
            live.Advance(1.0, seek: false);
            Check(live.SideBursts.Count == 0, "MpfLiveRuntime side burst fires once");
            live.Advance(0.5, seek: true);
            Check(live.SideBursts.Count == 0 && live.Get("prx", 0.5, -1) == 42, "MpfLiveRuntime seek suppresses side bursts");
        }
        finally
        {
            Directory.Delete(dir.FullName, true);
        }
        Console.WriteLine("PASS SteppedEngine, NativeFunctionKernels & MpfLiveRuntime checks");
    }

    readonly record struct TempoSegmentMs(double Time, double Beat, double Bpm) : ITempoSegment;

    sealed class OfflineMpfAdapter(MpfOfflineGameState game) : IMpfSessionAdapter
    {
        public double GetJudgmentCount(int kind) => game.Judge(kind);
        public double GetEarlyCount(int kind) => game.Early(kind);
        public double GetLateCount(int kind) => game.Late(kind);
        public double Combo => game.Combo;
        public double MaxCombo => game.MaxCombo;
        public double Score => game.Score;
        public double MinusScore => game.MinusScore;
        public double ExScore => game.ExScore;
        public double AccuracySum => game.AccuracySum;
        public double TotalJudgeCount => game.Count;
        public double NoteValue => game.NoteValue;
        public bool Autoplay => false;
        public double GameFps => 60;
        public IReadOnlyList<double> TimingWindows => game.Timings;
        public double SongSpeedAt(double seconds) => 1;
        public void AddJudgmentCount(int kind, double delta, bool extraFlag, bool allowExternalEffects) => game.Add(kind, delta, extraFlag);
        public void SetTimingWindow(int kind, double ms) => game.Timings[kind] = ms;
        public void ResetTimingWindows() => game.ResetTimings();
        public bool CheckLane(int lane, MpfInputState state) => false;
        public bool CheckKeyboardKey(int device, int key) => false;
        public bool CheckMouseButton(int device, int button) => false;
        public bool CheckMouseWheelUp() => false;
        public bool CheckMouseWheelDown() => false;
        public (double X, double Y) GetMousePosition() => (0, 0);
        public void WriteLog(string script, string function, string formattedMessage, bool allowExternalEffects) { }
    }
}
