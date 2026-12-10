using KenomaGMK.Core;
using KenomaGMK.Runtime.Definitions;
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
                "legacy-per-frame-bindings.json" => """{"aberControl":{"abx":{"constant":2}}}""",
                _ => null
            });
            CheckCompactRequiredSpritesAndCycles();
            CheckCatalogPriority(dir.FullName);
            CheckGameFxCatalogAndAssociations(dir.FullName);
            CheckNativeProfileAndResolver(dir.FullName);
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
        GameFxProfile.RegisterBuiltInCatalogJson(roomsJson);
        Check(RoomAssociations.PresetFor("acta est fabula, plaudite") == "plaudite", "Embedded room-associations resolves plaudite");

        string songDir = Directory.CreateDirectory(Path.Combine(root, "plaudite-song")).FullName;
        File.WriteAllText(Path.Combine(songDir, "info.json"), """{"name":"acta est fabula, plaudite"}""");
        var chart = new Chart { ObjectName = "obj_custom_gimmick" };
        var fx = GameFxProfile.Load(chart, new GameFxProfile.LoadOptions { SongRoot = songDir });
        Check(fx.Source == "bundled" && fx.Room == "scene_gameplay_plaudite" && fx.Find("FX_contrast") != null,
            "GameFxProfile resolves registered room catalog via RoomAssociations");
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
