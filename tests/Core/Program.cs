using KenomaGMK.Core;

// 使用合成输入隔离路径、资源许可和宿主设置。异常使测试进程返回非零。
static void Check(bool condition, string label)
{
    if (!condition) throw new InvalidDataException(label);
}
var dir = Directory.CreateTempSubdirectory();
try
{
    var legacySkin = Legacy200SkinLayout.Default;
    NoteSkinFrame Legacy(int type, int lane) => legacySkin.Frames[legacySkin.FrameIndex(type, lane)];
    Check(legacySkin.Frames.Count == 13 && Legacy(0, 0) == Legacy(2, 1) &&
        Legacy(0, 2) is { SourceFrame: 1, LocalX: -11, LocalY: -3 } &&
        Legacy(6, 3).File == "sp_lg_chip_mine_1.png" &&
        Legacy(1, 1) is { Width: 107, LocalX: -53 } && Legacy(8, 2).SourceSprite == "sp_lg_bumper_timing" &&
        Legacy(7, 0) is { Width: 45, LocalX: -22 } && legacySkin.FrameIndex(8, 3) == -1 &&
        legacySkin.FrameIndex(0, -1) == -1 && legacySkin.FrameIndex(3, 0) == -1, "Legacy200 帧、原点与轨道映射");
    foreach (var frame in legacySkin.Frames) File.WriteAllBytes(Path.Combine(dir.FullName, frame.File), [0]);
    var legacyDisk = new Legacy200SkinLayout(dir.FullName);
    Check(legacyDisk.Frames.All(f => Path.IsPathRooted(f.File) && File.Exists(f.File)), "Legacy200 可选磁盘路径");

    string path = Path.Combine(dir.FullName, "a.vsc");
    File.WriteAllText(path, "1000,0,3\n0,2,2,500,fx:undefined\n1000,0,2\n0,2,1,-2\n0,2,1,bad\n2000,3,0,t:4|b:240");
    var chart = VscReader.Load(path);
    Check(chart.Notes.Count == 5 && chart.Diagnostics.Single().Line == 5, "VSC 行恢复");
    Check(chart.Notes[1].IsReversedHold && chart.Notes[1].End == -.002, "允许负数尾锚");
    Check(chart.Notes[2].Lane == 3 && chart.Notes[3].Lane == 2, "同刻稳定顺序");
    Check(chart.Notes[0].End == .5 && chart.Notes[0].ModExtra!["fx"] == null, "Hold 与第五列");
    var changeMap = BpmMap.FromChanges([(-1d, (object)90), (1d, 120), (1d, 240)], 333, -20);
    Check(changeMap.Segments.Count == 2 && changeMap.BpmAtBeat(-1) == 90 && changeMap.BpmAtBeat(1.5) == 240 &&
        changeMap.BpmAtBeat(double.NaN) == 240, "负时刻、同刻末项及 NaN 速度查询");
    var nativeMap = BpmMap.FromChanges([], 333, 0, nativePoints: [new(0,90),new(1,120),new(1,150)]);
    Check(nativeMap.Segments.Count == 2 && nativeMap.Time(1) == 60d/90 && nativeMap.BpmAtBeat(1) == 150,
        "原生变速覆盖及同拍末项");
    var map = new BpmMap(chart, 120, 100);
    Check(map.Time(4) == 2.1 && Math.Abs(map.Beat(2.35)-5)<1e-9, "偏移与变速");
    Check(new BpmMap(chart,120,0,60).Time(4) == 4, "固定 BPM");
    VsmReader.ReplaceModsText(chart, "0(:1:0.1),1,EaseInQuad,_,1,prx,-1\nmpf\n0,8,fn", "memory");
    Check(chart.Mods.Count == 11 && chart.Mods[^1].Beat == 1 && chart.Mods[0].From == 573613 && chart.Mods[0].Ease == "inQuad", "VSM 循环与哨兵");
    Check(chart.PerFrame.Single().EndBeat == 8, "回调区间");
    Check(Easings.Eval("linear",2)==1 && Easings.EvalBinary(1,2)==2 && Easings.EvalBinary(250,-1)==-1, "缓动边界");
    Check(ModCatalog.Decode(129,"obj",["a"])=="a" && ModCatalog.Decode(128,"obj")=="obj:mod_128", "扩展编号");
    var textIssues = new List<Diagnostic>();
    var cues = TextCues.Parse("\ufeff2,first\r1,hello{comma}world{n}again\r2,last\nmalformed\nNaN,bad", "text",
        static (beat, value) => new TestCue(beat, value), textIssues.Add);
    Check(cues.Count == 3 && TextCues.At(cues, 0) == "" && TextCues.At(cues, 1) == "hello,world\nagain" &&
        TextCues.At(cues, 2) == "last" && textIssues.Count == 2 && textIssues[1].Error, "字幕稳定同拍优先级与行诊断");
    Check(TextCues.Default("textX", true) == 160 && TextCues.Default("textX") == 0 &&
        TextCues.TryMod("textY_a_b", out _, out var textId) && textId == "a_b", "字幕 ID 与 legacy 默认值");
    // 难度资源优先于 GLOBAL，显式窗口配置只覆盖自己声明的键。
    string chartPath = Path.Combine(dir.FullName, "ENCORE.vsc");
    File.WriteAllText(chartPath, "");
    File.WriteAllText(Path.Combine(dir.FullName, "GLOBAL.vsm"), "");
    File.WriteAllText(Path.Combine(dir.FullName, "ENCORE_cgmk_config.json"), "{\"ENABLE_TEXT\":true,\"label\":\"song\"}");
    var resources = SongResources.FromFile(chartPath) with
    {
        ConfigOverride = new System.Text.Json.Nodes.JsonObject
        {
            ["format"] = "ExtCustomGimmick.WindowMovement", ["label"] = "editor"
        }
    };
    Check(Path.GetFileName(resources.Gimmick) == "GLOBAL.vsm" && resources.Config("ENABLE_TEXT", false) &&
        resources.ConfigString("label", "") == "editor", "歌曲配置回退");
    File.WriteAllText(Path.Combine(dir.FullName, "GLOBAL_text_shared.txt"), "0,shared\n1,\n2,next");
    var sharedText = resources.LoadTexts(chart, static (beat, value) => new TestCue(beat, value)).Single();
    Check(sharedText.Id == "shared" && sharedText.At(.25) == "shared" && sharedText.At(1.25) == "",
        "GLOBAL text fallback and empty cue");
    File.WriteAllText(Path.Combine(dir.FullName, "ENCORE_text_id.txt"), "0,suffix");
    Check(resources.LoadTexts(chart, static (beat, value) => new TestCue(beat, value)).Single().Id == "id",
        "Difficulty subtitles replace the whole fallback group");
    var warp = VsvScroll.Parse(["addVelo(100,2)", "addVelo(200,0)", "addVelo(220,-1)"]);
    Check(warp.At(120)==140 && warp.At(210)==300 && warp.At(250)==270 && warp.At(0)==0, "VSV stop, reverse and seek");
    var tween = VsvScroll.Parse(["addVeloTween(0,2,1,3,linear,1)"]);
    Check(tween.At(2)==3 && tween.At(3)==6, "VSV sample prefix");
    Check(double.IsPositiveInfinity(warp.LastTimeAtOrBelow(150)) &&
        VsvScroll.Parse(["addVelo(100,0)", "addVelo(200,1)"]).LastTimeAtOrBelow(100)==200, "VSV reverse and stop bounds");
    File.WriteAllText(Path.Combine(dir.FullName, "ENCORE_text.txt"), "0,legacy");
    var textTracks = resources.LoadTexts(chart, static (beat, value) => new TestCue(beat, value));
    Check(textTracks.Single().Id == "" && textTracks[0].At(0) == "legacy", "旧式单字幕优先");
    File.WriteAllText(Path.Combine(dir.FullName, "GLOBAL.vsp"), "#Layer\nA,0\n#Image\nA:\nstatic,id,sample,0");
    File.WriteAllText(Path.Combine(dir.FullName, "sample"), "head");
    var globalImages = resources.LoadImages(chart, stream => stream.Length == 4 ? (4, 8) : null);
    Check(globalImages!.Items.Single().Height == 8 && Path.GetFileName(globalImages.Path) == "GLOBAL.vsp", "GLOBAL 图片与借出文件流");
    var images = VspImages.Read("a.vsp", dir.FullName,
        ["#Layer","outer,3","inner,-1","#Image","outer:","animated,a,sheet,0,4","inner:","static,b,sheet,0","static,b,sheet,1"],
        chart, _ => (64,32));
    Check(images.Items.Count == 2 && images.Items[0].Id == "b" && images.Items[1].Width == 16 && images.Files.Count == 1, "VSP 帧带、重复声明与层序");
    var masks = VspImages.Read("mask.vsp", dir.FullName,
        ["#Layer","top,120,BG,custom,bm_src_alpha,ONE","base,-1,mask,multiply","front,2,,screen",
         "#Image","top:","static,t,sheet,0","base:","static,m,sheet,0","front:","static,f,sheet,0"],
        chart, _ => (64,32));
    Check(masks.Items.Select(i => i.DrawPriority).SequenceEqual([-799d,-702d,2d]) &&
        masks.Items[0].Options.Mask && masks.Items[1].Options is { Mask:true, Blend:"custom", Source:"bm_src_alpha", Destination:"one" } &&
        masks.Items[2].Options is { Mask:false, Blend:"screen" } &&
        VspSyntax.TryParseLayerRow("top,120,BG,custom,bm_src_alpha,ONE", out _, out var token) && token == "120",
        "VSP mask stage, priority clamp, extended blend and editor depth token");
    var shared = Directory.CreateDirectory(Path.Combine(dir.FullName, "Gimmicks", "obj_demo"));
    File.WriteAllText(Path.Combine(shared.FullName, "manifest.json"), """{"objectName":"obj_demo","extraMods":["a","","c"]}""");
    var embedded = new Func<string,IReadOnlyList<string>>(_ => ["builtin"]);
    Check(VsbExtraMods.Resolve("obj_demo",dir.FullName,shared.Parent!.FullName,embedded).SequenceEqual(["a","","c"]), "共享扩展表保留空槽");
    File.WriteAllText(Path.Combine(dir.FullName, "gimmick-object.json"), """{"objectName":"wrong","extraMods":["wrong"]}""");
    Check(VsbExtraMods.Resolve("obj_demo",dir.FullName,shared.Parent.FullName,embedded).Count == 0,
        "损坏或不匹配的曲包声明不得静默退回共享表");
    path = Path.Combine(dir.FullName, "a.vsb");
    File.WriteAllBytes(path, [86,83,67,1,0,0xc0,0xa0,0xa2,0,0xa3,2,0xa1,0xc1,0xff,0xfa]);
    var binary = VsbReader.Load(path);
    Check(binary.Notes.Single().Lane == 2 && binary.BinaryPayloadLength == 14, "VSB 尾部位置");
    // 两个 mod 块的缺省值分别初始化；重复键取最后一个，磁盘顺序仍可检查。
    byte[] tagged = [86,83,67,1,0,0xc0,0xa0,0xa4,0,0,0,128,0xa6,0xb0,1,3,0xb1,1,255,0xa7,
        0xa1,0xc1,0xe0,0xe4,7,0xe1,0xe0,0xe1,0xff,99];
    var raw = VsbReader.ReadRaw(tagged);
    tagged[^1] = 1;
    Check(raw.Blocks[0].ProxyCount == 7 && raw.ActiveBlock!.ProxyCount == 1 && raw.TrailingData.Span[0] == 99, "原始块视图与字节快照");
    var note = raw.Notes.Single();
    Check(note.Offset == 6 && BitConverter.SingleToInt32Bits(note.TimeMs) == int.MinValue &&
        note.Extras.Count == 2 && note.LastField(1)!.Value is sbyte signed && signed == -1, "负零与重复 extra");
    byte[] DrawLimit(byte id, float duration, float to, byte proxy) =>
        [86,83,67,1,0,0xe0,0xe2,0xe9, .. BitConverter.GetBytes(914.5f), .. BitConverter.GetBytes(duration),
        1,0,0,0,0, .. BitConverter.GetBytes(to),id,proxy,0xe3,0xe1,0xff];
    const float inf = float.PositiveInfinity;
    File.WriteAllBytes(path, DrawLimit(73, 0, inf, 255));
    var reset = VsbReader.LoadRaw(path);
    Check(reset.Mods.Single().To == inf && reset.ToChart().Mods.Single().To == float.MaxValue &&
        VsbReader.Load(path).Mods.Single().To == float.MaxValue, "raw vs projected drawuntil reset");
    foreach (byte[] bad in new[] { DrawLimit(72, 0, inf, 255), DrawLimit(73, 1, inf, 255),
        DrawLimit(73, 0, inf, 0), DrawLimit(73, 0, -inf, 255), DrawLimit(73, 0, float.NaN, 255) })
    {
        File.WriteAllBytes(path, bad);
        try { VsbReader.Load(path); throw new Exception("invalid VSB target accepted"); }
        catch (InvalidDataException) { }
        try { VsbReader.ReadRaw(bad).ToChart(); throw new Exception("invalid raw target projected"); }
        catch (InvalidDataException) { }
    }
    File.WriteAllBytes(path,[86,83,67,1,0,0xe0]);
    try { VsbReader.Load(path); throw new Exception("截断 VSB 被接受"); }
    catch (InvalidDataException) { }
    MusicChecks.Run();
    CoreSyntaxChecks.Run();
    TimingAndScoreChecks.Run();
    Console.WriteLine("Core regression checks passed.");
}
finally { dir.Delete(true); }

// 宿主可保留已有字幕类型，仅提供可排序的拍数及文本。
sealed record TestCue(double Beat, string Text) : ITextCue;
