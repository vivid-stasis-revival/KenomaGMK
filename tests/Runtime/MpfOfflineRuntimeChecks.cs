using KenomaGMK.Core;
using KenomaGMK.Runtime.Mpf;
using KenomaGMK.Runtime.Timeline;

/// <summary>验证 KenomaGMK.Runtime.Mpf 的公共函数注册表、IMpfSessionHost 统一分派、离线游戏状态、原生优先级及项目文件发现。</summary>
internal static class MpfOfflineRuntimeChecks
{
    internal static void Run()
    {
        int checks = 0;
        void Check(bool ok, string name)
        {
            if (!ok) throw new InvalidDataException("MPF offline runtime failed: " + name);
            checks++;
        }
        void Near(double a, double b, string name) =>
            Check(Math.Abs(a - b) < 1e-6, $"{name} (actual {a}, expected {b})");

        // 1. Function catalog completeness & capability enforcement.
        Check(MpfFunctionCatalog.All.Count == 55, "55 registered builtins");
        Check(MpfFunctionCatalog.SyntaxViolation("register_mod", "::Main::", "SAFE") != null, "register_mod Init-only violation");
        Check(MpfFunctionCatalog.SyntaxViolation("register_mod", "::Init::", "SAFE") == null, "register_mod allowed in Init");
        Check(MpfFunctionCatalog.SyntaxViolation("add_judge_cnt", "::Main::", "RISK") != null, "judgment mutation needs HIGH_RISK");
        Check(MpfFunctionCatalog.SyntaxViolation("add_judge_cnt", "::Main::", "HIGH_RISK") == null, "HIGH_RISK grants judgment mutation");
        Check(MpfFunctionCatalog.SyntaxViolation("get_game_var_global", "::Main::", "SAFE") != null, "SAFE blocks game vars");
        Check(MpfFunctionCatalog.GlobalVariables.Count == 23 && MpfFunctionCatalog.CcVariables.Count == 9, "global/cc variable tables");

        // 2. Offline game state arithmetic.
        var state = new MpfOfflineGameState(100);
        state.Add(0, 2, false);
        state.Add(1, 3, true);
        state.Add(3, 1, false);
        Check(state.Combo == 5 && state.MaxCombo == 5, "good keeps combo");
        Near(state.Score, 552, "score formula");
        Near(state.MinusScore, 1009946, "minus score formula");
        state.Add(4, 1, true);
        state.Add(4, -2, false);
        Check(state.Combo == 2 && state.Judge(4) == -1, "signed miss adjustment");

        // 3. Offline timeline, FindProjectFiles, IMpfSessionHost dispatch, priority & fork.
        string root = Path.Combine(Path.GetTempPath(), "kenoma-mpf-offline-" + Guid.NewGuid().ToString("N"));
        try
        {
            string cmpf = Directory.CreateDirectory(Path.Combine(root, "cmpf")).FullName;
            File.WriteAllText(Path.Combine(cmpf, "GLOBAL.wave.vsmpf"), "::Main::\nset_mod_val(\"cover1\", 0.2);\n");
            File.WriteAllText(Path.Combine(cmpf, "GLOBAL.common.vsmpf"), "::Main::\nset_mod_val(\"cover2\", 0.3);\n");
            File.WriteAllText(Path.Combine(cmpf, "encore.wave.vsmpf"), """
                #RISK_LEVEL=HIGH_RISK
                ::Init::
                add_judge_cnt(0, 2);
                add_judge_cnt(1, 1, 1);
                var c = get_game_var_instance("cc", "cpos", 0);
                set_mod_val("init_cpos", c);
                ::Main::
                set_mod_val("cover1", get_score(0) / 1000000);
                set_mod_val("spd", get_game_var_instance("cc", "song_speed", 0));
                set_mod_val("prx", 0.5, 0);
                """);

            string[] projectFiles = MpfSourceCatalog.FindProjectFiles(root, "ENCORE").ToArray();
            Check(projectFiles.Length == 3
                && Path.GetFileName(projectFiles[0]) == "GLOBAL.common.vsmpf"
                && Path.GetFileName(projectFiles[1]) == "GLOBAL.wave.vsmpf"
                && Path.GetFileName(projectFiles[2]).Equals("encore.wave.vsmpf", StringComparison.OrdinalIgnoreCase),
                "FindProjectFiles keeps active overrides and shadowed GLOBAL sources sorted");

            File.WriteAllText(Path.Combine(cmpf, "GLOBAL.bad.vsmpf"), "::Main::\nset_mod_val(\"cover1\", );");
            var chart = new Chart { Proxies = 2 };
            chart.PerFrame.Add(new(0, 1, "bad"));
            chart.PerFrame.Add(new(2, 3, "bad"));
            chart.PerFrame.Add(new(0, 3, "wave"));
            chart.PerFrame.Add(new(0, 2, "native_bound"));
            var bpm = new BpmMap(chart, 60, 0);
            var runtime = MpfOfflineTimeline.Load(new MpfOfflineTimeline.Environment
            {
                Chart = chart,
                Bpm = bpm,
                TimelineEnd = 4,
                NoteValue = 100000,
                Sources = MpfSourceCatalog.FindFiles(root, "ENCORE"),
                IsNativeBound = static name => name == "native_bound",
                NativeRawValue = static (_, _, _) => 0,
                NativeTrackWriteTime = static (name, _, t) => name == "cover1" && t >= 3.5 ? 3.5 : double.NegativeInfinity,
                NativeTrackStartTime = static (name, _, t) => name == "cover1" && t >= 3.5 ? 3.5 : double.NegativeInfinity,
                SongSpeedAt = static t => t >= 1 ? 1.5 : 1.0
            })!;

            Check(runtime != null && runtime.HasProxyWrites && runtime.Supports("wave") && !runtime.Supports("native_bound"),
                "loads script ranges, respects native-bound skip, and tracks proxy writes");
            Check(chart.Diagnostics.Count(d => d.Error && d.Message.Contains("Invalid MPF bad", StringComparison.Ordinal)) == 1,
                "one broken script referenced twice reports once without disabling the valid script");
            Near(runtime!.End, 4, "timeline End respected");
            Near(runtime.TryValue("cover1", 1, -1, out double v1) ? v1 : -1, 0.302, "MPF score computation via IMpfSessionHost");
            Check(!runtime.TryValue("cover1", 3.6, -1, out _), "native write at t=3.5 shadows earlier direct MPF write");
            Near(runtime.TryValue("spd", 0.5, -1, out double s0) ? s0 : -1, 1.0, "cc song_speed initial");
            Near(runtime.TryValue("spd", 1 + 1.0 / 60, -1, out double s1) ? s1 : -1, 1.5, "cc song_speed reads previous tick");
            Near(runtime.TryValue("prx", 1, 0, out double p0) ? p0 : -1, 0.5, "proxy mod write recorded");
            Check(chart.Diagnostics.Count(d => d.Message.Contains("zeroed offline preview counters", StringComparison.Ordinal)) == 1,
                "offline counter warning emitted once per script");

            var forked = runtime.Fork(static (_, _, _) => double.NegativeInfinity, static (_, _, _) => double.NegativeInfinity);
            Check(forked.TryValue("cover1", 3.6, -1, out double fv) && Math.Abs(fv - 0.302) < 1e-6,
                "Fork shares immutable write history with independent native precedence lookup");

            File.WriteAllText(Path.Combine(cmpf, "GLOBAL.presentation.vsmpf"), """
                ::Init::
                set_mod_val("uimode", 1);
                set_mod_val("bgparticles200", 0.49);
                set_mod_val("changeskin", 4);
                call_callback_mod_at("changeskin", 1, 10, 0, 4);
                call_callback_mod_at("bgparticles200", 2, 5, 1, 573613);
                ::Main::
                ::Finish::
                call_callback_mod("changeskin", 0, 0, 0);
                call_callback_mod("bgparticles200", 0, 0, 0);
                """);
            var custom = new Chart { ObjectName = "obj_custom_gimmick" };
            custom.PerFrame.Add(new(0, 4, "presentation"));
            custom.Mods.Add(new(1.005, 0, "linear", 0, 0, "uimode", -1, 0));
            custom.Mods.Add(new(3, 0, "linear", 0, 2, "changeskin", -1, 1));
            var presentation = new GimmickTimeline(custom, new()
            {
                BaseBpm = 60, Config = (name, fallback) => name == "ENABLE_SKIN_CHANGE" || fallback,
                MpfSources = MpfSourceCatalog.FindFiles(root, "ENCORE")
            });
            Check(!custom.Diagnostics.Any(d => d.Error) && presentation.LegacyUiAt(.5) &&
                !presentation.LegacyParticlesAt(.5) && presentation.CustomSkinAt(.5) == 0,
                "Direct MPF writes change HUD and particle variables but do not replace lane sprites");
            Check(presentation.CustomSkinAt(1) == 4 && !presentation.LegacyUiAt(1.005)
                && presentation.LegacyParticlesAt(2), "Legacy callback schedule and VSM override");
            Check(presentation.CustomSkinAt(3) == 2 && presentation.CustomSkinAt(4) == 0 &&
                !presentation.LegacyParticlesAt(4), "Later skin selection and MPF finish");
            var copy = presentation.ForkForRender(custom.CopyForSession(), null);
            Check(copy.LegacyUiAt(.5) && copy.CustomSkinAt(2) == 4 && copy.LegacyParticlesAt(2),
                "Presentation callbacks survive fork and reverse seek");
        }
        finally
        {
            if (Directory.Exists(root)) Directory.Delete(root, true);
        }
        Console.WriteLine($"PASS MPF offline runtime & catalog: {checks} checks");
    }
}
