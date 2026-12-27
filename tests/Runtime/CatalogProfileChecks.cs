using KenomaGMK.Core;
using KenomaGMK.Runtime.Behaviors;
using KenomaGMK.Runtime.Definitions;
using KenomaGMK.Runtime.Effects;
using KenomaGMK.Runtime.Profiles;
using KenomaGMK.Runtime.Timeline;

/// <summary>覆盖 GimmickDefinitionReader/Validation、GimmickCatalog、GameFxProfile、NativeGimmickProfile、Checkerboard 与 JacketAssets 的合成测试。</summary>
internal static class CatalogProfileChecks
{
    static void Check(bool condition, string label)
    {
        if (!condition) throw new InvalidDataException(label);
    }

    sealed class TestAssetResolver : INativeAssetResolver
    {
        public bool TryResolveSprite(string name, GimmickSprite sprite, out GimmickSprite resolved)
        {
            resolved = new GimmickSprite
            {
                Lazy = sprite.Lazy,
                Width = sprite.Width > 0 ? sprite.Width : 32,
                Height = sprite.Height > 0 ? sprite.Height : 32,
                FrameCount = sprite.EffectiveFrameCount,
                Frames = ["virtual://" + name]
            };
            return true;
        }
    }

    internal static void Run()
    {
        var dir = Directory.CreateTempSubdirectory("kenoma-rt-catalog-");
        try
        {
            // Supply only the fixture fields needed for these tests. Never embed the private pack in Runtime.
            HostCatalogSource.Register(name => name switch
            {
                "room-associations.json" => """{"presets":{"acta est fabula, plaudite":"plaudite"}}""",
                "song-ids.json" => """{"sample":31}""",
                "legacy-per-frame-bindings.json" => """{"aberControl":{"abx":{"constant":2}}}""",
                _ => null
            });
            CheckCompactRequiredSpritesAndCycles();
            CheckSongIdentity(dir.FullName);
            CheckCatalogPriority(dir.FullName);
            CheckGameFxCatalogAndAssociations(dir.FullName);
            CheckNativeProfileAndResolver(dir.FullName);
            CheckNativeNoisePage(dir.FullName);
            CheckPlayModes(dir.FullName);
            CheckHudCounter(dir.FullName);
            CheckDrawEndAndCaptions(dir.FullName);
            CheckCheckerboardAndJackets(dir.FullName);
            Console.WriteLine("PASS Catalog, definitions, validation & profile checks");
        }
        finally
        {
            HostCatalogSource.Register(null);
            GimmickCatalog.RegisterBuiltInCatalogJson("[]");
            GameFxProfile.RegisterBuiltInCatalogJson("[]");
            dir.Delete(true);
        }
    }

    static void CheckNativeModTiming(string assetsRoot, string songDir)
    {
        // 6222 Runner: exactly 1e-5 beats is a tie, but subtracting 64 from
        // (64 + 1e-5) gives a slightly larger difference. Do not shift the query.
        static double At(double beat, double anchor) =>
            BpmMap.FromChanges([], 60, 0, nativePoints: [new(0, 60), new(anchor, 120)])
                .NativeGimmickAtBeat(beat).Bpm;
        Check(At(0, 1e-5) == 120 && At(0, Math.BitIncrement(1e-5)) == 60 &&
              At(64, 64 + 1e-5) == 60 && At(64, 64 + 9e-6) == 120,
            "Native BPM boundary must compare the actual beat difference");

        const double change = 20.534759765625, offset = .125;
        double nativeStart = change + (64 - change * 187 / 60) * 60 / 210 + offset;
        var chart = new Chart { ObjectName = "obj_demo" };
        chart.Notes.Add(new(change, 3, 0, change, new Dictionary<int, object> { [1] = 210d }));
        chart.Mods.Add(new(64, 855, "linear", 100, 0, "velocity", -1, 0));
        var shared = new NativeGimmickProfile.LoadOptions { AssetsRoot = assetsRoot };
        foreach (var (config, original) in new[] {
            (shared, true), (new NativeGimmickProfile.LoadOptions(), true),
            (shared with { SongRoot = songDir }, false),
            (shared with { ExplicitDefinitionPath = Path.Combine(songDir, "gimmick-object.json") }, false) })
        {
            var profile = NativeGimmickProfile.Load(chart, config);
            var timeline = new GimmickTimeline(chart, new() { Native = profile, BaseBpm = 187, OffsetMs = offset * 1000 });
            var segment = timeline.Tracks[("velocity", -1)].Single();
            double start = original ? nativeStart : 64 * 60d / 187 + offset;
            double duration = 855 * 60d / (original ? 210 : 187);
            Check(profile.Data != null && timeline.Bpm.BpmAtBeat(64) == 187 &&
                  Math.Abs(segment.Time - start) < 1e-11 && Math.Abs(segment.Duration - duration) < 1e-11,
                $"Mod BPM selection and unrounded start with offset ({profile.DefinitionSource})");

            var block = new VsbBlock(0, 0, chart.ObjectName,
                [new(0, 0, 64, 855, 1, 100, 0, (byte)ModCatalog.TryEncode("velocity")!, -1)], []);
            var ms = timeline.Bpm.Segments.Select(s => new BpmMap.Segment(s.Time * 1000, s.Beat, s.Bpm)).ToArray();
            var live = new GimmickSteppedEngine(block, ms, offset * 1000, 1, "ENCORE", profile.Data);
            live.Advance((start + duration / 2) * 1000, false, null, "scene_gameplay");
            Check(live.TimeAtBeat(64).Bpm == 187 && Math.Abs(live.TriggerTime("velocity") - start * 1000) < 1e-8 &&
                  Math.Abs(live.Value("velocity") - 50) < 1e-6, "Stepped mod timing must agree without changing the clock");
        }
    }

    static void CheckSongIdentity(string root)
    {
        var folder = Directory.CreateDirectory(Path.Combine(root, "Charts", "sample")).FullName;
        var chart = Path.Combine(folder, "ENCORE.vsb");
        var info = Path.Combine(folder, "info.json");
        NativeSongContext Resolve(int? id = null) => NativeSongContext.Resolve(folder,
            explicitSongId: id, chartOrGimmickPath: chart);

        // Detached metadata: use the chart key, not the folder, title or encore override.
        File.WriteAllText(info, """{"chart_id":"205","name":"sample","enc_data":{"song_id":31}}""");
        Check(Resolve().SongId == null, "An unknown chart key became a song ID");
        File.WriteAllText(info, """{"chart_id":"sample"}""");
        Check(Resolve().SongId == 31, "Host chart index not applied");

        File.WriteAllText(Path.Combine(root, "Charts", "conversion-report.json"),
            """{"tool":"vs_custom_packager","songs":[{"status":"ready","chart_id":"sample","song_id":42}]}""");
        Check(Resolve().SongId == 42, "Converter lost original identity");
        File.WriteAllText(info, """{"chart_id":"sample","song_id":51,"enc_data":{"song_id":42}}""");
        Check(Resolve().SongId == 51 && Resolve(17).SongId == 17, "Source or project ID precedence changed");
        File.Delete(info);

        byte[] table = [
            .. "VSD\x01\0"u8, 0xa0, 0xa2,0xb2,0, 7,0,0,0, 0xa2,0xb8,4, .. "samplePlus\0"u8,
            0xa2,0xb7,7,1, 0xc0, .. "1\0"u8, 0,0,128,63, .. "designer\0"u8, 0xa1,
            0xa0, 0xa2,0xb2,0, 53,0,0,0, 0xa2,0xb8,1, .. "Original\0"u8, 0xa2,0xb8,4, .. "sample\0"u8, 0xa1
        ];
        File.WriteAllBytes(Path.Combine(root, "song_information.bin"), table);
        Check(Resolve() is { SongId: 53, SongName: "Original" }, "VSB folder should match the exact VSD chart key");
        Check(NativeSongContext.Resolve(folder, "Host").SongName == "Host", "VSD title overrode the host");
        const string shared = "obj_distortedfate_gimmick";
        Check(NativePlayMode.Route(new(192, "test"), shared, "story").ObscureInfo &&
             !NativePlayMode.Route(new(192, "test"), shared, "rhythm").ObscureInfo &&
             !NativePlayMode.Route(new(119, "test"), shared, "story").ObscureInfo, "Shared song's story flags leaked");
        for (int i = 0; i < table.Length; i++)
            Check(NativeSongIndex.FindVsd(table.AsSpan(0, i), "sample") == null, "Accepted a truncated song record");
    }

    static void CheckCompactRequiredSpritesAndCycles()
    {
        // NVS 紧凑型 string[] requiredSprites + frameCount + legacy perFrameFunctions 展开
        string nvsStyleJson = """
            {
              "version": 1,
              "objectName": "obj_nvs_demo",
              "extraMods": ["alpha", "beta"],
              "sprites": {
                "sp_demo": { "width": 16, "height": 16, "frameCount": 4 }
              },
              "requiredSprites": ["sp_demo"],
              "perFrameFunctions": ["aberControl"]
            }
            """;
        var migrations = new List<string>();
        var def = GimmickDefinitionReader.Read(nvsStyleJson, migrations);
        GimmickValidation.Validate(def);
        Check(def.RequiredSprites.TryGetValue("sp_demo", out var req) && req.IsNameOnly
            && def.Sprites["sp_demo"].EffectiveFrameCount == 4
            && migrations.Contains("perFrameFunctions/aberControl -> perFrameBindings")
            && def.PerFrameBindings.ContainsKey("aberControl"),
            "NVS compact requiredSprites, frameCount and legacy template expansion");

        // 环形依赖检测：modAliases A -> B 且 B -> A
        string cyclicJson = """
            {
              "version": 2,
              "objectName": "obj_cyclic",
              "modAliases": { "mod_a": "mod_b", "mod_b": "mod_a" }
            }
            """;
        bool rejected = false;
        try { GimmickValidation.Validate(GimmickDefinitionReader.Read(cyclicJson)); }
        catch (InvalidDataException ex) when (ex.Message.Contains("Cyclic", StringComparison.Ordinal)) { rejected = true; }
        Check(rejected, "GimmickValidation rejects cyclic modAliases");
    }

    static void CheckPlayModes(string root)
    {
        string folder = Directory.CreateDirectory(Path.Combine(root, "play-modes")).FullName;
        string normal = Path.Combine(folder, "FINALE.vsb");
        string story = Path.Combine(folder, "finale_story.vsb");
        File.WriteAllText(normal, "");
        Check(NativePlayMode.ResolveChart(normal, "story", out bool pair) == normal && !pair,
            "Missing sibling must keep the requested chart");
        File.WriteAllText(story, "");
        Check(NativePlayMode.ResolveChart(normal, "rhythm", out pair) == normal && pair,
            "Free play should expose the story sibling before switching");
        Check(NativePlayMode.ResolveChart(normal, "STORY").Equals(story, StringComparison.OrdinalIgnoreCase) &&
              NativePlayMode.ResolveChart(story, "rhythm").Equals(normal, StringComparison.OrdinalIgnoreCase),
              "Switch VSB variants in both directions");
        Check(NativePlayMode.ResolveChart("FINALE.vsc", "story") == "FINALE.vsc", "VSC must not switch");

        var chart = new Chart { ObjectName = "obj_astellion_gimmick" };
        chart.Mods.Add(new(0, 0, "linear", 1, 0, "uialpha", -1, 0));
        string file = Path.Combine(folder, "mode.json");
        File.WriteAllText(file, """{"version":2,"objectName":"obj_astellion_gimmick"}""");
        var config = new NativeGimmickProfile.LoadOptions { ExplicitDefinitionPath = file, PlayMode = "rhythm" };
        var rhythm = NativeGimmickProfile.Load(chart, config);
        var silent = new GimmickTimeline(chart, new() { Native = rhythm, Duration = 1 });
        Check(rhythm.ModsSuppressed && rhythm.ForkForRender(chart).ModsSuppressed && chart.Mods.Count == 1 &&
              silent.Get("uialpha", .5) == 1, "ASTELLION free play suppressed only at runtime");
        var full = NativeGimmickProfile.Load(chart, config with { PlayMode = "story" });
        Check(full.ResourceRoom == "scene_gameplay_fl_astellion" && !full.ModsSuppressed &&
              new GimmickTimeline(chart, new() { Native = full, Duration = 1 }).Get("uialpha", .5) == 0,
              "ASTELLION story reloads the same source");

        var ctx = NativeSongContext.FromOptional();
        Check(NativePlayMode.Route(ctx, "obj_plaudite_gimmick", "story").KnownPlauditeTrueEnding == true &&
              NativePlayMode.Route(ctx, "obj_plaudite_gimmick", "rhythm").KnownPlauditeTrueEnding == false,
              "Plaudite ending selection");
        foreach (var name in new[] { "obj_unraveling_gimmick", "obj_starcrashers_gimmick" })
        {
            chart.ObjectName = name;
            File.WriteAllText(file, $$"""{"version":2,"objectName":"{{name}}"}""");
            bool hasVariant = name == "obj_unraveling_gimmick";
            foreach (string mode in new[] { "rhythm", "story", "rhythm" })
            {
                var profile = NativeGimmickProfile.Load(chart, config with { PlayMode = mode });
                bool suppress = hasVariant && mode == "rhythm";
                Check(profile.HasPlayModeVariant == hasVariant && profile.ModsSuppressed == suppress,
                    $"{name} {mode} exposed incorrect mode controls");
                var timeline = new GimmickTimeline(chart, new() { Native = profile, Duration = 1 });
                Check(timeline.Get("uialpha", .5) == (suppress ? 1 : 0) && chart.Mods.Count == 1,
                    $"{name} {mode} lost source events or used the wrong playback branch");
            }
        }
    }

    static void CheckDrawEndAndCaptions(string root)
    {
        var def = new GimmickDefinition { HudBeforePost = true, HudAfterPostWhenPositive = "blackfade_alpha" };
        Check(RoomEffectEvaluator.FeedbackBeforePost(def, _ => 0) &&
            !RoomEffectEvaluator.FeedbackBeforePost(def, _ => .01) &&
            !RoomEffectEvaluator.FeedbackBeforePost(null, _ => 0), "Dynamic feedback gate");
        var baseChart = new Chart();
        var profile = NativeGimmickProfile.Load(baseChart, new() { SongRoot = Path.Combine(root, "safestate") });
        var designer = profile.ForkForRender(baseChart).ChartCaption;
        Check(designer == NativeChartCaption.Designer &&
            NativeChartCaptions.At(designer, .5)?.Header.Alpha == .5f &&
            NativeChartCaptions.At(designer, 40.51)?.Body.Text == "Tari" &&
            NativeChartCaptions.At(designer, 40.5)?.Body.Text == "Timid" &&
            NativeChartCaptions.At(designer, 136.6)?.Body.Text == "AriaL", "Designer fade, boundary and rewind");
        var samples = NativeChartCaptions.Resolve("DeSPAROLA", "safestate");
        Check(NativeChartCaptions.Resolve("Other", "desparola") == NativeChartCaption.None &&
            samples == NativeChartCaption.Samples && NativeChartCaptions.At(samples, .1) == null &&
            NativeChartCaptions.At(samples, .536)?.Header.Text == "Cu" &&
            NativeChartCaptions.At(samples, 17)?.Header.Text == "Current Samples" &&
            NativeChartCaptions.At(samples, 19.286)?.Body is { Text: "Darklove", WordWrap: true, WrapWidth: 100 } &&
            NativeChartCaptions.At(samples, 19.287)?.Body.Text == "Darklove / execution_program" &&
            NativeChartCaptions.At(samples, 190)?.Body.Text == "" &&
            NativeChartCaptions.At(samples, 193)?.Body.Text == "Last Wish", "Sample windows, title priority and wrap");
    }

    static void CheckHudCounter(string root)
    {
        var chart = new Chart { ObjectName = "obj_stopmotion_gimmick" };
        chart.Mods.Add(new(1, 0, "linear", 0, 8266, "sm_cyclecount", -1, 0));
        chart.Mods.Add(new(2, 2, "linear", 8266, 8269, "sm_cyclecount", -1, 1));
        chart.Mods.Add(new(5, 0, "linear", 8269, 0, "sm_cyclecount", -1, 2));
        string file = Path.Combine(root, "cycle.json");
        File.WriteAllText(file, """
            {"version":2,"objectName":"obj_stopmotion_gimmick","extraMods":["sm_cyclecount"],
             "behaviors":[{"type":"crt-console","mods":{"sm_cyclecount":"sm_cyclecount"}}]}
            """);
        GimmickTimeline Load(string mode) => new(chart, new()
        {
            Duration = 6, BaseBpm = 60,
            Native = NativeGimmickProfile.Load(chart, new() { PlayMode = mode, ExplicitDefinitionPath = file })
        });
        var story = Load("story");
        Check(new NativeHudCounter("", "COUNTDOWN", false).JudgementOffset == 10, "Countdown offset");
        Check(NativeHudCounter.At(story, 3) is { Text: "8268", Label: "CYCLE COUNT", HideJudgement: true, JudgementOffset: 0 },
            "Stopmotion should round the active counter and suppress judgement");
        Check(NativeHudCounter.At(story, 5) == null && NativeHudCounter.At(story, 1)?.Text == "8266" &&
            NativeHudCounter.At(story, 0) == null && NativeHudCounter.At(Load("rhythm"), 3) == null,
            "Cycle counter leaked past reset, reverse seek or gameplay room");

        NativeGimmickProfile ConsoleProfile(string room, string rules = "")
        {
            File.WriteAllText(file, $$"""
                {"version":2,"objectName":"obj_test_gimmick","sourceRoom":"{{room}}",
                 "extraMods":["stopmotionnoteskin"],"behaviors":[{"type":"crt-console"}]{{rules}}}
                """);
            return NativeGimmickProfile.Load(new Chart { ObjectName = "obj_test_gimmick" },
                new() { ExplicitDefinitionPath = file });
        }
        var stop = ConsoleProfile("scene_gameplay_stopmotion");
        var self = ConsoleProfile("scene_gameplay_self");
        var disabled = ConsoleProfile("scene_gameplay_stopmotion", ",\"skinRules\":[]");
        Check(stop.Data != null && self.Data != null && disabled.Data != null &&
              NativeNoteSkinState.Name(stop.Data, 0, _ => 1) == "stopmotion" &&
              NativeNoteSkinState.Name(self.Data, 0, _ => 1) == null &&
              self.Data.SourceNoOps.ContainsKey("stopmotionnoteskin") &&
              NativeNoteSkinState.Name(disabled.Data, 0, _ => 1) == null,
            "Moving a console manifest lost room defaults or overrode an explicit opt-out");
    }

    static void CheckCatalogPriority(string root)
    {
        string catalogJson = """
            [
              {
                "version": 2,
                "objectName": "obj_demo",
                "profileAliases": ["demo_alias"],
                "extraMods": ["from_builtin"]
              }
            ]
            """;
        GimmickCatalog.RegisterBuiltInCatalogJson(catalogJson);

        string assetsRoot = Directory.CreateDirectory(Path.Combine(root, "assets")).FullName;
        string sharedDir = Directory.CreateDirectory(Path.Combine(assetsRoot, "Gimmicks", "obj_demo")).FullName;
        string songDir = Directory.CreateDirectory(Path.Combine(root, "song")).FullName;

        // 1. 回退到宿主注册目录
        var fromBuiltin = GimmickCatalog.Resolve("obj_demo", songDir, assetsRoot: assetsRoot);
        Check(fromBuiltin?.Origin == "embedded"
            && GimmickCatalog.ReadExtraMods("obj_demo", songDir, assetsRoot: assetsRoot).SequenceEqual(["from_builtin"]),
            "Resolves registered catalog when disk overrides are absent");

        // 2. 磁盘 shared manifest 优先于内置注册表
        File.WriteAllText(Path.Combine(sharedDir, "manifest.json"),
            """{"version":2,"objectName":"obj_demo","extraMods":["from_shared"]}""");
        var fromShared = GimmickCatalog.Resolve("obj_demo", songDir, assetsRoot: assetsRoot);
        Check(fromShared?.Origin == "shared"
            && GimmickCatalog.ReadExtraMods("obj_demo", songDir, assetsRoot: assetsRoot).SequenceEqual(["from_shared"]),
            "Disk shared manifest overrides registered built-in");

        // 3. 曲包 gimmick-object.json 优先于 shared
        File.WriteAllText(Path.Combine(songDir, "gimmick-object.json"),
            """{"version":2,"objectName":"obj_demo","extraMods":["from_song"]}""");
        var fromSong = GimmickCatalog.Resolve("obj_demo", songDir, assetsRoot: assetsRoot);
        Check(fromSong?.Origin == "song"
            && GimmickCatalog.ReadExtraMods("obj_demo", songDir, assetsRoot: assetsRoot).SequenceEqual(["from_song"]),
            "Song-local gimmick-object.json overrides shared manifest");
        CheckNativeModTiming(assetsRoot, songDir);
    }

    static void CheckGameFxCatalogAndAssociations(string root)
    {
        string roomsJson = """
            [
              {
                "room": "scene_gameplay_plaudite",
                "layers": [
                  { "name": "FX_contrast", "filter": "_filter_colourise", "depth": 100, "visible": true, "enabled": true, "parameters": { "g_TintCol": [1, 1, 1, 1], "g_Intensity": 0.5 } }
                ]
              }
            ]
            """;
        CheckCsmGameplay();
        GameFxProfile.RegisterBuiltInCatalogJson(roomsJson);
        Check(RoomAssociations.PresetFor("acta est fabula, plaudite") == "plaudite", "Embedded room-associations resolves plaudite");

        string songDir = Directory.CreateDirectory(Path.Combine(root, "plaudite-song")).FullName;
        File.WriteAllText(Path.Combine(songDir, "info.json"), """{"name":"acta est fabula, plaudite"}""");
        var chart = new Chart { ObjectName = "obj_custom_gimmick" };
        var fx = GameFxProfile.Load(chart, new GameFxProfile.LoadOptions { SongRoot = songDir });
        Check(fx.Source == "bundled" && fx.Room == "scene_gameplay_plaudite" && fx.Find("FX_contrast") != null,
            "GameFxProfile resolves registered room catalog via RoomAssociations");
    }

    static void CheckCsmGameplay()
    {
        // The 6222 room has no CSM layers. Its stock contrast draws before underwater
        // even though layer_get_all reports them in the opposite order at equal depth.
        GameFxProfile.RegisterBuiltInCatalogJson("""
            [{"room":"scene_gameplay","layers":[
              {"name":"FX_contrast","filter":"_filter_colourise","depth":-1400,"parameters":{"g_Intensity":0,"g_TintCol":[1,1,1,1]}},
              {"name":"KG_extra","filter":"_filter_edgedetect","depth":-4150,"parameters":{"g_Threshold":0}}
            ]}]
            """);
        var chart = new Chart { ObjectName = "obj_custom_gimmick" };
        var fx = GameFxProfile.Load(chart, new());
        Check(fx.Find("FX_twirl") is { Depth: -3900 } tw && tw.Number("g_DistortRadius")==1 &&
            tw.Vector("g_DistortOffset",2).SequenceEqual([0d,0d]), "CSM twirl defaults");
        Check(fx.Find("FX_posterize") is { Depth: -3800, Visible: false } po && po.Number("g_ColourLevels")==4 &&
            fx.Find("FX_zoom") is { Depth:300, Visible:false } && fx.Find("KG_extra")?.Depth==-4150,
            "CSM creation defaults, unmoved zoom and host extension");
        static double M(string name) => name switch
        {
            "fx_twirl" => 120, "fx_posterize" => 5, "fx_posterize_vis" or "fx_red" or "fx_edge" => 1,
            "fx_colorise_col_rgb" => 0x123456, "fx_colorise_col_alpha" => .5, "fx_colorise_intensity" => .75,
            _ => ModDefaults.Default(name,-1)
        };
        var passes = new List<KenomaGMK.Graphics.Scene.NativeShaderPass>();
        RoomEffectEvaluator.PlanForegroundRoom(fx,0,true,true,false,false,true,M,passes,out var terminal);
        Check(terminal==null && passes.Count==9 && passes[0].Uniforms.ContainsKey("g_Intensity") &&
            passes[1].Uniforms["g_Distort2Scale"].SequenceEqual([100d,10d]) &&
            passes[4].Uniforms["g_ColourLevels"][0]==5 && passes[5].Uniforms["g_DistortAngle"][0]==120 &&
            passes[7].Uniforms["g_TintCol"].SequenceEqual([18d,52d,86d,.5]) && passes[7].Uniforms["g_Intensity"][0]==.75,
            "CGMK Step values and single ordered tint pass");
        var frames = new List<KenomaGMK.Graphics.Scene.NativeRoomLayerFrame>();
        RoomEffectEvaluator.AppendRoomEffects(frames,"gameplay",null,true,0,M,out terminal);
        Check(terminal==null && frames.Select(f => f.Name).SequenceEqual(
            ["FX_contrast","FX_underwater","FX_hue","FX_edge","FX_posterize","FX_twirl","FX_red","tintLayer","KG_extra"]),
            "Catalog and offline CSM draw order");
        Check(fx.HasOpaqueGameplayBackground && !GameFxProfile.Load(chart,new(){RoomPreset="none"}).HasOpaqueGameplayBackground,
            "Gameplay background occlusion must not leak into the no-room profile");
        var disabled = GameFxProfile.Load(chart,new() { EnableNonBaseFx=false });
        Check(disabled.Find("FX_twirl")==null && disabled.Find("tintLayer")==null && disabled.Find("KG_extra")!=null,
            "Disabling non-base FX leaves KG additions intact");
        var vanilla = GameFxProfile.Load(new Chart { ObjectName="obj_base_gimmick" },new());
        Check(vanilla.Find("FX_contrast")?.Depth==-1400 && vanilla.Find("FX_twirl")==null &&
            GameFxProfile.Load(chart,new(){RoomPreset="none"}).Find("FX_twirl")==null, "No catalog mutation or forced FX");
        Console.WriteLine("PASS 6222 CSM + CGMK 1.15 room, Step uniforms, layer order and KG extension isolation");
    }

    static void CheckNativeProfileAndResolver(string root)
    {
        GimmickCatalog.RegisterBuiltInCatalogJson("""
            [
              {
                "version": 2,
                "objectName": "obj_virtual_demo",
                "extraMods": ["m0"],
                "valueBindings": { "m0": { "constant": 1 } },
                "sprites": { "sp_virt": { "width": 32, "height": 32, "frameCount": 2 } },
                "requiredSprites": ["sp_virt"]
              }
            ]
            """);
        var chart = new Chart { ObjectName = "obj_virtual_demo" };
        var profile = NativeGimmickProfile.Load(chart, new NativeGimmickProfile.LoadOptions
        {
            AssetResolver = new TestAssetResolver(),
            StoryPlayerName = "Player"
        });
        Check(profile.Issues.Count == 0
            && profile.Sprites.TryGetValue("sp_virt", out var sp) && sp.Frames.SequenceEqual(["virtual://sp_virt"])
            && profile.Supports("m0"),
            "NativeGimmickProfile resolves virtual host sprites and capabilities");

        // NVS SkipUnknownVariables 模式验证
        var ctxDef = GimmickDefinitionReader.Read("""
            {
              "version": 2,
              "objectName": "obj_ctx_demo",
              "sourceRoom": "scene_custom",
              "behaviors": [{ "type": "checker-tint" }],
              "contextRules": [
                { "all": [{ "key": "disablePause", "value": true, "not": false }], "patch": { "defaults": { "x": 1 } } },
                { "all": [{ "key": "room", "value": "scene_custom", "not": true }], "patch": { "defaults": { "y": 2 } } }
              ]
            }
            """);
        var unknownKeys = new List<string>();
        var optCtx = NativeSongContext.FromOptional(); // room=null => defaults to sourceRoom "scene_custom"; disablePause unknown
        var applied = optCtx.ApplyDefinition(ctxDef, unknownKeys.Add);
        Check(unknownKeys.SequenceEqual(["disablePause"])
            && !applied.Defaults.ContainsKey("x") && !applied.Defaults.ContainsKey("y")
            && applied.CheckerMode == null,
            "NativeSongContext.FromOptional skips unknown variables and keeps null CheckerMode");
    }

    static void CheckNativeNoisePage(string root)
    {
        const string json = """
            {
              "version":2, "objectName":"obj_sampler_fixture",
              "sprites":{"sp_noise2":{"width":512,"height":512,"frames":["crop.png"]}},
              "postModes":{"0":{"shader":"shader_fixture","samplers":{"samplerRandom":"sp_noise2"}}}
            }
            """;
        string assets = Path.Combine(root, "sampler-assets");
        string folder = Directory.CreateDirectory(Path.Combine(assets, "Gimmicks", "obj_sampler_fixture")).FullName;
        string crop = Path.Combine(folder, "crop.png"), manifest = Path.Combine(folder, "manifest.json");
        string page = Path.Combine(Directory.CreateDirectory(Path.Combine(assets, "GameFX")).FullName, "sp_noise2.png");
        File.WriteAllBytes(crop, [0]);
        File.WriteAllBytes(page, [1]);
        var options = new NativeGimmickProfile.LoadOptions
        {
            AssetsRoot = assets,
            ReadImageSize = stream => stream.ReadByte() == 1 ? (4096, 4096) : (512, 512)
        };
        var chart = new Chart { ObjectName = "obj_sampler_fixture" };
        void Verify(NativeGimmickProfile profile, bool usePage, string? expectedCrop = null)
        {
            Check(profile.ResourcesReady && profile.Sprites[CustomMaterial.NoiseSprite] is { Width: 512, Height: 512 } sprite
                && sprite.Frames.Single() == (expectedCrop ?? crop), "Native sampler must not replace the sprite frame");
            var mode = profile.Data!.PostModes[0];
            string expected = usePage ? CustomMaterial.NoisePage : CustomMaterial.NoiseSprite;
            Check(profile.TextureFiles.GetValueOrDefault(CustomMaterial.NoisePage) == (usePage ? page : null)
                && mode.Samplers[CustomMaterial.NoiseSampler] == CustomMaterial.NoiseSprite
                && FrameBinding.EvaluateMaterial(mode, _ => 0).Samplers[CustomMaterial.NoiseSampler] == expected
                && RoomEffectEvaluator.ToShaderPass(mode, _ => 0).Samplers[CustomMaterial.NoiseSampler] == expected,
                $"Unexpected noise sampler binding: {profile.DefinitionSource}, usePage={usePage}");
        }

        GimmickCatalog.RegisterBuiltInCatalogJson("[" + json + "]");
        Verify(NativeGimmickProfile.Load(chart, options), true);
        File.WriteAllText(manifest, json);
        var shared = NativeGimmickProfile.Load(chart, options);
        Verify(shared, true);
        Verify(shared.ForkForRender(chart), true);
        Verify(NativeGimmickProfile.Load(chart, options with { ExplicitDefinitionPath = manifest }), true);
        string song = Directory.CreateDirectory(Path.Combine(root, "sampler-song")).FullName;
        string external = Path.Combine(song, "gimmick-object.json");
        File.WriteAllText(external, json);
        string songCrop = Path.Combine(song, "crop.png");
        File.WriteAllBytes(songCrop, [0]);
        Verify(NativeGimmickProfile.Load(chart, options with { ExplicitDefinitionPath = external }), false, songCrop);
        Verify(NativeGimmickProfile.Load(chart, options with { SongRoot = song }), false, songCrop);
        File.Delete(page);
        Verify(NativeGimmickProfile.Load(chart, options), false);
    }

    static void CheckCheckerboardAndJackets(string root)
    {
        var chart = new Chart { ObjectName = "obj_custom_gimmick" };
        chart.Mods.Add(new(1, 0, "linear", 1, 1, "angelstar_checker_set", -1, 0));
        var seg = ModSegment.Resolve("angelstar_checker_set", 1, 0, 1, 1, "linear", 0);
        string assetsRoot = Directory.CreateDirectory(Path.Combine(root, "checker-assets")).FullName;
        string extras = Directory.CreateDirectory(Path.Combine(assetsRoot, "GimmickExtras")).FullName;
        for (int i = 0; i < 3; i++) File.WriteAllBytes(Path.Combine(extras, $"sp_angelstar_checker_{i}.png"), [0]);
        var cb = Checkerboard.Load("obj_custom_gimmick", true, null, [seg], chart, assetsRoot, extras, _ => (10, 10));
        Check(cb.Ready && cb.Generation(0.5) == 0 && cb.Generation(1.5) == 1, "Checkerboard updates and 10x10 validation");

        string jacketSong = Directory.CreateDirectory(Path.Combine(root, "jacket-song")).FullName;
        File.WriteAllBytes(Path.Combine(jacketSong, "jacket.png"), [0]);
        File.WriteAllBytes(Path.Combine(jacketSong, "jacket[1].png"), [0]);
        chart.Mods.Add(new(0, 0, "linear", 0, 1, "custom_jacket", -1, 1));
        var jackets = JacketAssets.Load(chart, jacketSong, null, false, "custom", true, assetsRoot, _ => (64, 64));
        Check(jackets.Mode == "custom" && jackets.Count == 2 && jackets.At(0) != null && jackets.At(1) != null
            && jackets.Index(-1) == 1,
            "JacketAssets custom indexed loading & negative wrap");
    }
}
