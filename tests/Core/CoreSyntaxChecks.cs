using System.Buffers.Binary;
using System.Text;
using KenomaGMK.Core;

/// <summary>覆盖编码、VSM/VSP 语法、ModWeights、SongStats、SongInfo、NoteSkinProfile 与 VsbDocument 投影的单元测试。</summary>
internal static class CoreSyntaxChecks
{
    static void Check(bool condition, string label)
    {
        if (!condition) throw new InvalidDataException(label);
    }

    internal static void Run()
    {
        var dir = Directory.CreateTempSubdirectory("kenoma-core-syntax-");
        try
        {
            CheckEncoding(dir.FullName);
            CheckVsmSyntax();
            CheckVspSyntax();
            CheckModWeights(dir.FullName);
            CheckSongStats();
            CheckSongInfo(dir.FullName);
            CheckNoteSkinProfile(dir.FullName);
            CheckVsbProjection(dir.FullName);
            CheckNotePreviewAndDocumentHelpers(dir.FullName);
            CheckLegacy200ManifestAndVscExtensions(dir.FullName);
            Console.WriteLine("PASS Core syntax, encoding, metadata & projection checks");
        }
        finally
        {
            dir.Delete(true);
        }
    }

    static void CheckEncoding(string root)
    {
        (Encoding Encoding, byte[] Preamble, string Name)[] specs =
        [
            (new UTF8Encoding(false, true), [], "utf8-nobom"),
            (new UTF8Encoding(false, true), [0xEF, 0xBB, 0xBF], "utf8-bom"),
            (new UnicodeEncoding(false, false, true), [0xFF, 0xFE], "utf16-le"),
            (new UnicodeEncoding(true, false, true), [0xFE, 0xFF], "utf16-be"),
            (new UTF32Encoding(false, false, true), [0xFF, 0xFE, 0, 0], "utf32-le"),
            (new UTF32Encoding(true, false, true), [0, 0, 0xFE, 0xFF], "utf32-be"),
        ];
        const string sample = "// 测试文本 Test αβγ\r\n0,1,linear,0,1,prx,0\n";
        foreach (var (enc, bom, name) in specs)
        {
            string path = Path.Combine(root, name + ".vsm");
            byte[] encoded = SourceEncoding.EncodeWithPreamble(new(enc, bom), sample);
            File.WriteAllBytes(path, encoded);
            var (detected, text) = SourceEncoding.ReadAllText(path, ResourceLimits.VsmBytes);
            Check(detected.Preamble.SequenceEqual(bom) && text == sample, "BOM round-trip failed: " + name);
        }

        string invalidUtf8 = Path.Combine(root, "bad-utf8.vsm");
        File.WriteAllBytes(invalidUtf8, [0xFF, 0xFE & 0x00, 0x80]); // invalid sequence (not UTF-16 LE BOM because 0xFF,0x00)
        bool threw = false;
        try { SourceEncoding.ReadAllText(invalidUtf8, ResourceLimits.VsmBytes); }
        catch (DecoderFallbackException) { threw = true; }
        Check(threw, "Strict UTF-8 should reject invalid byte sequences");
    }

    static void CheckVsmSyntax()
    {
        Check(VsmSyntax.FormatNumber(-0.0) == "0", "FormatNumber normalizes negative zero");
        Check(VsmSyntax.FormatNumber(1.23456) == "1.2346", "FormatNumber rounds 4 decimals away from zero");
        Check(VsmSyntax.FormatValue(VsmSyntax.CurrentValueSentinel) == "_", "Sentinel formats as underscore");
        Check(VsmSyntax.FormatValue(573613) == "_", "573613 constant matches sentinel");
        Check(VsmSyntax.ParseEditorNumber("2+1/4") == 2.25, "ParseEditorNumber handles beat+fraction");
        Check(VsmSyntax.ParseEditorNumber("3/8") == 0.375, "ParseEditorNumber handles fraction");
        Check(!VsmSyntax.TryParseClip("!obj: obj_base_gimmick", out _), "Directive lines are not clips");
        Check(VsmSyntax.TryParseClip("1(:2:0.5),0.25,EaseOutQuad,_,100,prx,2 // trail", out var clip), "Parenthesized repeat clip");
        Check(clip.Beat == 1 && clip.RepeatEnd == 2 && clip.RepeatStep == 0.5 && clip.ParenthesizedRepeat, "Repeat fields");
        Check(clip.RepeatCount(false) == 3 && clip.LastBeat == 2, "Repeat count & LastBeat");
        Check(clip.From == "_", "From preserves underscore in clip");
        Check(VsmSyntax.CanonicalizeClip(clip, true).Ease == "EaseOutQuad", "CanonicalizeClip preserves known ease");
        string normalized = VsmSyntax.NormalizeClipLine("0,1,Linear,_,0,fx_underwater,-1 // note",
            new VsmClipRow(0, 1, "Linear", "_", "0", "fx_underwater", -1));
        Check(normalized == "0,1,Linear,_,0.01,fx_underwater,-1 // note", "NormalizeClipLine enforces 0.01 floor and keeps comment");
        Check(VsmSyntax.NormalizePerFrameLine(" 2.0000 , 8.5000 , fn ") == " 2 , 8.5 , fn ", "NormalizePerFrameLine");

        var chart = new Chart { ObjectName = "obj_demo", Proxies = 4, ProxyCountDeclared = true };
        chart.Mods.Add(new(0, 1, "linear", 573613, 100, "prx", -1, 0));
        chart.PerFrame.Add(new(0, 4, "loop_fn"));
        string serialized = VsmSyntax.SerializeChart(chart);
        Check(serialized.Contains("!obj:obj_demo", StringComparison.Ordinal)
            && serialized.Contains("!proxies:4", StringComparison.Ordinal)
            && serialized.Contains("0,1,linear,_,100,prx,-1", StringComparison.Ordinal)
            && serialized.Contains("mpf", StringComparison.Ordinal)
            && serialized.Contains("0,4,loop_fn", StringComparison.Ordinal), "SerializeChart structure");
    }

    static void CheckVspSyntax()
    {
        string vsp = "#Layer\nA,0\n#Image\nA:\nstatic, hero , img\\hero.png , 0\nanimated,hero_2,sheet.png,0,4\n";
        var ids = VspSyntax.EnumerateDeclaredIds(vsp).ToArray();
        Check(ids.SequenceEqual(["hero", "hero_2"]), "VspSyntax enumerates declared IDs");
        Check(VspSyntax.GenerateUniqueId("99-boss.png", ids) == "image_99_boss", "Digit-prefixed ID normalized");
        Check(VspSyntax.GenerateUniqueId("hero.png", ids) == "hero_3", "Collision skips existing hero & hero_2");
        Check(VspSyntax.ReplaceCell("  old.png  ", "new.png") == "  new.png  ", "ReplaceCell preserves padding");
        string rewritten = VspSyntax.RewritePaths(vsp, static (id, p) => "sub\\" + id + "_" + p);
        Check(rewritten.Contains("static, hero , sub/hero_img/hero.png , 0", StringComparison.Ordinal), "RewritePaths normalizes slashes and whitespace");
    }

    static void CheckModWeights(string root)
    {
        string custom = "!obj: obj_custom_gimmick\n0(:1:1),1,linear,0,1,lr_slash,0\n0,1,linear,0,1,prx,0\n0,1,linear,0,1,my_unknown,0\nmpf\n0,4,custom_fn\n";
        var (wCustom, cntCustom, unkCustom) = ModWeights.FromVsm(custom);
        // lr_slash on obj_custom_gimmick is 0, prx is 2, unknown is 1 => total 3, repeats: 2 + 1 + 1 = 4
        Check(wCustom == 3 && cntCustom == 4 && unkCustom.SequenceEqual(["my_unknown"]), "ModWeights custom vs unknown");

        string nonCustom = "0,1,linear,0,1,lr_slash,0\n";
        var (wNative, _, _) = ModWeights.FromVsm(nonCustom);
        Check(wNative == 1, "lr_slash non-custom weight is 1");

        string chartDir = Directory.CreateDirectory(Path.Combine(root, "weights-song")).FullName;
        string chartPath = Path.Combine(chartDir, "FINALE.vsc");
        File.WriteAllText(chartPath, "");
        File.WriteAllText(Path.Combine(chartDir, "GLOBAL.vsm"), "0,1,linear,0,10,prx,0\n");
        var fromGlobal = ModWeights.Resolve(chartPath, "FINALE");
        Check(fromGlobal.Source == "vsm-derived" && fromGlobal.Weight == 2, "Falls back to GLOBAL.vsm");
        File.WriteAllText(Path.Combine(chartDir, "FINALE.vmv"), "[mods]\nweight=42.5\n");
        var fromVmv = ModWeights.Resolve(chartPath, "FINALE");
        Check(fromVmv.Source == "vmv" && fromVmv.Weight == 42.5, ".vmv cached weight takes priority");
    }

    static void CheckSongStats()
    {
        Check(SongStats.Round(1.5) == 2 && SongStats.Round(-1.5) == -2, "Away-from-zero half rounding");
        var notes = new List<Note>
        {
            new(1.0, 3, 0, 1.0, new Dictionary<int, object> { [1] = 120.0 }),
            new(1.5, 0, 0, 1.5, Note.EmptyExtra),
            new(1.5, 0, 1, 1.5, Note.EmptyExtra),
            new(2.0, 2, 2, 3.0, Note.EmptyExtra),
            new(2.5, 1, 1, 2.5, Note.EmptyExtra),
        };
        var counts = SongStats.Measure(notes, 2.0);
        Check(counts.NormalNotes == 2 && counts.HoldNotes == 1 && counts.HoldPieces == 1 && counts.Bumpers == 1
            && counts.MultiNoteCount == 1 && counts.NoteCount == 6, "SongStats note counts");
        var stats = SongStats.Compute(counts, 2.0, "ENCORE", "demo", 10.0);
        Check(stats.Chip > 0 && stats.Gimmick > 0 && stats.Total > 0, "SongStats Compute");
    }

    static void CheckSongInfo(string root)
    {
        string dir = Directory.CreateDirectory(Path.Combine(root, "song-info")).FullName;
        File.WriteAllText(Path.Combine(dir, "info.json"), """
            {
              "chart_id": "test_chart",
              "name": "Base Title",
              "artist": "Composer",
              "difficulty_constant_3": 14.5,
              "difficulty_display_3": "14.0",
              "note_designer_3": "AuthorA",
              "enc_data": { "name": "Hidden Title", "hide_backstage": false, "audio_id": "enc_bgm" }
            }
            """);
        File.WriteAllText(Path.Combine(dir, "shatterinfo.json"), """
            { "difficulty_name": "SHATTER", "name": "Shatter Title", "difficulty_number": "15+", "note_designer": "AuthorS" }
            """);
        var info = SongInfo.Read(dir)!;
        var finale = info.Effective("FINALE");
        Check(finale.Name == "Base Title" && SongInfo.Level(finale) == "14", "Main slot resolution & .0 trimming");
        var encore = info.Effective("ENCORE");
        Check(encore.Backstage && encore.UsesEncore && encore.Name == "Hidden Title" && encore.AudioId == "enc_bgm", "ENCORE/BACKSTAGE override");
        var shatter = info.Effective("SHATTER");
        Check(shatter.Level == "15+" && shatter.Designer == "AuthorS", "SHATTER sidecar resolution");
        string side = Path.Combine(dir, "shatterinfo.json");
        File.WriteAllText(side, """{"difficulty_name":"Legacy","difficulty_number":42,"note_designer":"S"}""");
        info = SongInfo.Read(dir)!;
        Check(info.Effective("LEGACY") is { Level: "42", Designer: "S", DisplayDifficulty: "Legacy" }
            && info.Effective("SHATTER").Level == "42" && info.Effective("OTHER").Level == null,
            "Custom SHATTER alias and canonical name");
        File.WriteAllText(side, """{"difficulty_name":"FINALE","difficulty_number":"25+"}""");
        info = SongInfo.Read(dir)!;
        Check(!info.UsesShatter("FINALE") && SongInfo.Level(info.Effective("FINALE")) == "14",
            "Explicit main difficulty wins over matching alias");
        File.WriteAllText(side, """{"difficulty_name":"ENCORE","difficulty_number":"25+"}""");
        Check(SongInfo.Read(dir)!.Effective("ENCORE") is { Backstage: true, Level: null }, "Keep enc_data");
        File.Delete(Path.Combine(dir, "info.json"));
        Check(SongInfo.Read(dir)!.Effective("encore").Level == "25+", "Standalone ENCORE sidecar");
    }

    static void CheckNoteSkinProfile(string root)
    {
        string skinDir = Directory.CreateDirectory(Path.Combine(root, "skin", "Notes")).FullName;
        string[] requiredFiles =
        [
            "chip.png", "chip_mine.png", "hold_head.png", "hold_body_L.png", "hold_body_R.png",
            "bumper_L.png", "bumper_M.png", "bumper_R.png", "bumper_mine.png",
            "judge_bumper_L.png", "judge_bumper_M.png", "judge_bumper_R.png"
        ];
        foreach (string f in requiredFiles) File.WriteAllBytes(Path.Combine(skinDir, f), [1, 2, 3, 4]);
        File.WriteAllText(Path.Combine(skinDir, "manifest.json"), """
            { "format": "legacy-vsnotes", "logical_chip_size": [22, 7], "logical_bumper_size": [45, 7] }
            """);
        var profile = NoteSkinProfile.LoadDirectory(skinDir);
        Check(profile.Chip(0)!.Width == 22 && profile.HoldEnd(2) == profile.HoldHead(2), "NoteSkinProfile legacy load & HoldEnd fallback");
        Check(NoteSkinProfile.Scoped("chip_L", 2) == "2/chip_L", "Scoped note skin naming");
    }

    static void CheckVsbProjection(string root)
    {
        // Build VSB with negative zero time (-0.0f => 0x80000000), mod id 129 -> extra mod "custom_mod", and 2 trailing bytes
        var ms = new MemoryStream();
        ms.Write("VSC"u8);
        ms.WriteByte(1); // ver
        ms.WriteByte(0);
        ms.WriteByte(0xC0); // object header
        ms.WriteByte(0xA0); // note start: chip at lane 2, time = -0.0f
        ms.WriteByte(0xA4);
        Span<byte> negZero = stackalloc byte[4];
        BinaryPrimitives.WriteUInt32LittleEndian(negZero, 0x8000_0000u);
        ms.Write(negZero);
        ms.WriteByte(0xA2); ms.WriteByte(0); // chip
        ms.WriteByte(0xA3); ms.WriteByte(2); // lane 2
        ms.WriteByte(0xA1); // note end
        ms.WriteByte(0xC1); // end object header (blocks start)
        ms.WriteByte(0xE0); // block start
        ms.WriteByte(0xE4); ms.WriteByte(3); // 3 proxies
        ms.WriteByte(0xE5); ms.Write("obj_demo\0"u8); // object name
        ms.WriteByte(0xE2); // mod list start
        ms.WriteByte(0xE9); // compact mod record: beat, dur, ease, from, to, id, proxy
        Span<byte> f32 = stackalloc byte[4];
        BinaryPrimitives.WriteSingleLittleEndian(f32, 1f); ms.Write(f32);
        BinaryPrimitives.WriteSingleLittleEndian(f32, 2f); ms.Write(f32);
        ms.WriteByte(0); // ease 0 = linear
        BinaryPrimitives.WriteSingleLittleEndian(f32, 0f); ms.Write(f32);
        BinaryPrimitives.WriteSingleLittleEndian(f32, 10f); ms.Write(f32);
        ms.WriteByte(129); // extra mod id 129 -> extraMods[0]
        ms.WriteByte(0xFF); // proxy = -1
        ms.WriteByte(0xEC); // per-frame callback: start, end, name\0
        BinaryPrimitives.WriteSingleLittleEndian(f32, 0f); ms.Write(f32);
        BinaryPrimitives.WriteSingleLittleEndian(f32, 4f); ms.Write(f32);
        ms.Write("pf_demo\0"u8);
        ms.WriteByte(0xE3); // mod list end
        ms.WriteByte(0xE1); // block end
        ms.WriteByte(0xFF); // EOF marker
        ms.WriteByte(0xAA); ms.WriteByte(0x55); // trailing bytes

        string path = Path.Combine(root, "proj.vsb");
        File.WriteAllBytes(path, ms.ToArray());
        var doc = VsbReader.LoadRaw(path);
        Check(doc.TrailingData.Span.SequenceEqual(new byte[] { 0xAA, 0x55 }), "VsbDocument keeps trailing bytes");
        Check(doc.Notes.Single().TimeBits == unchecked((int)0x8000_0000u), "VsbDocument keeps negative zero TimeBits");
        var chart = doc.ToChart(_ => ["custom_mod"]);
        Check(chart.ObjectName == "obj_demo" && chart.Proxies == 3
            && chart.Mods.Single().Name == "custom_mod" && chart.Mods.Single().Proxy == -1
            && chart.PerFrame.Single().Function == "pf_demo"
            && chart.BinaryPayloadLength == doc.PayloadLength,
            "VsbDocument.ToChart projects proxies, extraMods, perFrame and payload length");
    }

    static void CheckNotePreviewAndDocumentHelpers(string root)
    {
        // Build VSB with valid note section followed by corrupt mod bytes; ReadNotes must stop at 0xC1 without reading 0xE0
        var ms = new MemoryStream();
        ms.Write("VSC"u8);
        ms.WriteByte(1);
        ms.WriteByte(0);
        ms.WriteByte(0xC0);
        ms.WriteByte(0xA0);
        ms.WriteByte(0xA2); ms.WriteByte(2); // hold
        ms.WriteByte(0xA3); ms.WriteByte(1);
        ms.WriteByte(0xA4);
        Span<byte> f32 = stackalloc byte[4];
        BinaryPrimitives.WriteSingleLittleEndian(f32, 1000f); ms.Write(f32);
        ms.WriteByte(0xA6);
        ms.WriteByte(0xB6); ms.WriteByte(1);
        BinaryPrimitives.WriteSingleLittleEndian(f32, 500f); ms.Write(f32); // reversed hold end=500ms < start=1000ms
        ms.WriteByte(0xA7);
        ms.WriteByte(0xA1);
        ms.WriteByte(0xC1);
        ms.Write([0xE0, 0xFE, 0xFE]); // invalid mod tag after note end must not be touched by ReadNotes

        var collected = new List<(float TimeMs, byte Type, byte Lane, double End)>();
        var sink = new NoteCollectorSink(collected);
        ms.Position = 0;
        VsbReader.ReadNotes(ms, sink);
        Check(collected.Count == 1 && collected[0].TimeMs == 1000f && collected[0].Type == 2 && collected[0].End == 500d,
            "VsbReader.ReadNotes decodes notes and stops before 0xE0 mod block");

        // Reverse Holds are playable in 6222. A caller may explicitly request the old strict check.
        var rawOnlyNotes = ms.ToArray()[..^3].Concat(new byte[] { 0xFF }).ToArray();
        var docReversed = VsbReader.ReadRaw(rawOnlyNotes, "reversed.vsb");
        Check(docReversed.SourcePath == "reversed.vsb" && docReversed.Notes.Single().TryGetExtra(1, out var endField) && endField.AsNumber() == 500d,
            "VsbReader.ReadRaw(span, sourcePath) and TryGetExtra work");
        bool threw = false;
        try { docReversed.ToChart(allowReversedHolds: false); } catch (InvalidDataException) { threw = true; }
        Check(threw, "VsbDocument.ToChart explicit strict mode");
        string vsb = Path.Combine(root, "reversed.vsb"), reverseVsc = Path.Combine(root, "reversed.vsc");
        File.WriteAllBytes(vsb, rawOnlyNotes);
        File.WriteAllText(reverseVsc, "1000,2,1,500\n");
        foreach (var parsed in new[] { docReversed.ToChart(), VsbReader.Load(vsb), VscReader.Load(reverseVsc) })
        {
            var hold = parsed.Notes.Single();
            Check(!parsed.Diagnostics.Any(d => d.Error) && hold.IsReversedHold && hold.Time == 1 && hold.End == .5 &&
                Convert.ToDouble(hold.Extra[1]) == 500, "preserve absolute reverse hold anchors on all input paths");
        }
        File.WriteAllText(reverseVsc, "1000,2,1,NaN\n1000,2,4,500\n1000,2,1\n");
        Check(VscReader.Load(reverseVsc).Diagnostics.Count(d => d.Error) == 3, "invalid holds still fail validation");

        Check(Easings.TryBinaryId("linear") == 1 && Easings.TryBinaryId("EaseOutCirc") == 19 && Easings.TryBinaryId("") == 0
            && Easings.TryBinaryId("inOutBack") == null, "Easings.TryBinaryId");
        Check(ModCatalog.TryEncode("prx") == 1 && ModCatalog.TryEncode("drawuntil") == 73
            && ModCatalog.TryEncode("custom_b", ["custom_a", "custom_b"]) == 130
            && ModCatalog.TryEncode("missing") == null, "ModCatalog.TryEncode");
        Check(VsmSyntax.TryExtractModName("0,1,linear,0,1, sp_foo_x , -1 // hi", out var modName) && modName == "sp_foo_x"
            && !VsmSyntax.TryExtractModName("0,1,cb", out _), "VsmSyntax.TryExtractModName");
        Check(VspSyntax.TryParseLayerRow(" bg_layer , -100 ", out var layerName, out var depth)
            && layerName == "bg_layer" && depth == "-100", "VspSyntax.TryParseLayerRow");

        string dir = Path.Combine(root, "vscdoc");
        Directory.CreateDirectory(dir);
        string vsc = Path.Combine(dir, "ENCORE.vsc");
        string vsm = Path.Combine(dir, "ENCORE.vsm");
        File.WriteAllText(vsc, "2000,0,1\n1000,0,0\n");
        File.WriteAllText(vsm, "!obj:obj_demo\n!proxies:2\n0:2:1,0.5,EaseOutCubic,0,10,custom_x,1\nmpf\n0,4,cb_a\n");
        var loaded = VscReader.LoadDocument(vsc, obj => obj == "obj_demo" ? ["custom_x"] : []);
        Check(loaded.Notes.Count == 2 && loaded.Notes[0].Index == 1 && loaded.Notes[0].TimeMs == 1000f
            && loaded.GimmickObject == "obj_demo" && loaded.ProxyCount == 2
            && loaded.Mods.Count == 3 && loaded.Mods[2].StartBeat == 2f && loaded.Mods[2].ModId == 129
            && loaded.Mods[2].EaseId == 10 && loaded.Mods[2].Proxy == 1
            && loaded.Callbacks.Single().Name == "cb_a" && loaded.SourceChart != null,
            "VscReader.LoadDocument combines VSC notes and VSM mods cleanly");
    }

    readonly struct FullLegacyProbe(string? missingFile) : ILegacy200FrameProbe
    {
        public bool HasFrame(string spriteName, int frame, string fileName) =>
            !string.Equals(fileName, missingFile, StringComparison.Ordinal);
    }

    static void CheckLegacy200ManifestAndVscExtensions(string root)
    {
        Check(Legacy200AssetManifest.RequiredGroups.Count == 12
            && Legacy200AssetManifest.RequiredGroups.Sum(static g => g.RequiredFrames) == 123
            && Legacy200AssetManifest.OptionalGroups.Count == 7
            && Legacy200AssetManifest.AllGroups.Count == 19
            && Legacy200AssetManifest.AllGroups.Sum(static g => g.MaxFrames) == 144,
            "Legacy200AssetManifest counts (12 required / 123 frames, 19 total / 144 max frames)");

        Check(Legacy200AssetManifest.TryGetGroup("sp_lg_holdbody", out var holdBody)
            && holdBody is { RequiredFrames: 2, MaxFrames: 2, Width: 24, Height: 1, OriginX: 12, OriginY: 0 }
            && Legacy200AssetManifest.GetOrigin("sp_lg_press") == (11, 144)
            && Legacy200AssetManifest.GetOrigin("sp_lg_combofont") == (0, 0)
            && Legacy200AssetManifest.GetOrigin("sp_lg_notetypes") == (13, 0)
            && Legacy200AssetManifest.GetOrigin("sp_lg_bumper_timing") == (53, 3)
            && Legacy200AssetManifest.TryGetGroup("sp_lg_asset_frame", out var frameGroup) && frameGroup is { RequiredFrames: 1, MaxFrames: 2 }
            && Legacy200AssetManifest.TryGetGroup("sp_lg_asset_receptors", out var recGroup) && recGroup is { RequiredFrames: 1, MaxFrames: 5 },
            "Legacy200AssetManifest canonical dimensions, origins and optional frame counts");

        var okProbe = new FullLegacyProbe(null);
        var missingLast = new FullLegacyProbe("sp_lg_combofont_94.png");
        Check(Legacy200AssetManifest.ValidateRequired(in okProbe)
            && !Legacy200AssetManifest.ValidateRequired(in missingLast)
            && Legacy200SkinLayout.ValidateRequiredSprites(static (_, _) => true)
            && !Legacy200AssetManifest.ValidateRequiredFiles(static f => f != "sp_lg_press_1.png"),
            "Legacy200AssetManifest required frame validation");

        Func<string, int, bool> cachedPred = static (_, _) => true;
        _ = Legacy200AssetManifest.ValidateRequired(in okProbe);
        _ = Legacy200AssetManifest.ValidateRequired(cachedPred);
        long allocBefore = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 1024; i++)
        {
            if (!Legacy200AssetManifest.ValidateRequired(in okProbe) || !Legacy200AssetManifest.ValidateRequired(cachedPred))
                throw new InvalidDataException("Unexpected validation failure");
        }
        Check(GC.GetAllocatedBytesForCurrentThread() - allocBefore == 0, "Legacy200AssetManifest.ValidateRequired must be allocation-free");

        // Item 7: VscReader.LoadDocument preserves extension tracks & non-binary known easings on non-custom objects while rejecting unknown easings
        string extDir = Directory.CreateDirectory(Path.Combine(root, "vsc-ext")).FullName;
        string extVsc = Path.Combine(extDir, "FINALE.vsc");
        string extVsm = Path.Combine(extDir, "FINALE.vsm");
        File.WriteAllText(extVsc, "1000,0,0\n");
        File.WriteAllText(extVsm, """
            !obj:obj_base_gimmick
            !proxies:1
            0,2,linear,0,50,prx,0
            0,2,inOutBack,10,160,imgX_hero,-1
            1,3,outBounce,0,1,textalp_sub,-1
            2,2,outQuint,1,2,xoffsetind0,-1
            mpf
            0,4,loop_base
            """);
        var extDoc = VscReader.LoadDocument(extVsc);
        Check(extDoc.GimmickObject == "obj_base_gimmick"
            && extDoc.Mods.Count == 1 && extDoc.Mods[0].Proxy == 0
            && extDoc.SourceChart != null
            && extDoc.SourceChart.Mods.Count == 4
            && extDoc.SourceChart.Mods.Any(m => m.Name == "imgX_hero" && m.Ease == "inOutBack")
            && extDoc.SourceChart.Mods.Any(m => m.Name == "textalp_sub" && m.Ease == "outBounce")
            && extDoc.SourceChart.Mods.Any(m => m.Name == "xoffsetind0" && m.Ease == "outQuint")
            && extDoc.SourceChart.PerFrame.Single().Function == "loop_base",
            "VscReader.LoadDocument projects binary mods while retaining all extension tracks and non-binary easings in SourceChart");

        File.WriteAllText(extVsm, "!obj:obj_base_gimmick\n0,1,notAnEasing,0,1,prx,-1\n");
        bool badEaseThrew = false;
        try { VscReader.LoadDocument(extVsc); }
        catch (InvalidDataException) { badEaseThrew = true; }
        Check(badEaseThrew, "VscReader.LoadDocument rejects unknown VSM easing with InvalidDataException");
    }

    sealed class NoteCollectorSink(List<(float TimeMs, byte Type, byte Lane, double End)> target) : INoteRecordSink
    {
        double end;
        public void AddField(int offset, byte key, byte type, object value)
        {
            if (key == 1 && value is not string)
            {
                end = value is Half h ? (double)h : Convert.ToDouble(value, System.Globalization.CultureInfo.InvariantCulture);
            }
        }
        public void EndNote(int offset, float timeMs, byte type, byte lane)
        {
            target.Add((timeMs, type, lane, end));
            end = 0;
        }
    }
}
