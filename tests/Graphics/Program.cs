using System.Collections.Generic;
using Pipeline = KenomaGMK.Graphics.Scene.RenderPipeline;
using System;
using KenomaGMK.Graphics;

// 00 模式、双精度与单精度复位、邻近非默认值及反向采样的回归。
static void Check(ProxyCrop actual, ProxyCrop expected)
{
    if (actual != expected) throw new Exception($"{actual} != {expected}");
}
Check(ProxyCrop.Sample(true, 4, .2, .3, 80, 40), new(109, 0, 212, 165));
Check(ProxyCrop.Sample(false, 1, .08, 0, .35, .35), new(112, 0, 209, 165));
Check(ProxyCrop.Sample(false, 1, .08f, 0, .35f, .35f), new(112, 0, 209, 165));
Check(ProxyCrop.Sample(false, 0, Math.BitIncrement(.08), 0, 300, 10), new(300, -1, 10, 165));
Check(ProxyCrop.Sample(false, 0, .251, .25, Math.BitIncrement(.35), .35), new(.35f, 44, .35f, 134));
Console.WriteLine("ProxyCrop: 5 passed");

// 验证跨视口裁剪、齐次平面、退化矩阵及正反投影。
var identity = new ProxyProjection(System.Numerics.Matrix4x4.Identity, true);
if (!identity.ClipSegment(new(-10, 90), new(340, 90), out var start, out var end) ||
    MathF.Abs(start.X) > .0001f || MathF.Abs(end.X - 320) > .0001f) throw new Exception("线段裁剪错误");
Span<System.Numerics.Vector2> vertices = stackalloc System.Numerics.Vector2[9];
if (identity.ClipRegion(new(-10, -10, 330, 190), vertices) != 4)
    throw new Exception("视口裁剪错误");
var matrix = System.Numerics.Matrix4x4.Identity;
matrix.M14 = -.002f;
var projection = new ProxyProjection(matrix, true);
var point = new System.Numerics.Vector2(105, 62);
if (!projection.TryProject(point, out var projected) || !projection.TryUnproject(projected, out var recovered)
    || System.Numerics.Vector2.Distance(point, recovered) > .0001f)
    throw new Exception("投影逆变换错误");
if (projection.TryProject(new(501, 0), out _) || new ProxyProjection(default, true).TryUnproject(point, out _))
    throw new Exception("无效投影应拒绝");
Console.WriteLine("ProxyProjection: clipping and inverse passed");

{
    static double DefaultMod(string name) => name switch
    {
        "przm" or "przmb" or "przmc" or "przx" or "przy" => 1,
        "pra" => 1,
        "prct" => .08,
        "prcl" or "prcr" => .35,
        "shxs" or "shys" => .2,
        "shxp" or "shyp" => 10,
        "prtrD" => 320,
        _ => 0
    };
    foreach (bool custom in new[] { false, true })
    {
        var rotated = KenomaGMK.Graphics.Scene.ProxyEffectFrame.Evaluate(0, false, custom, false, 1,
            name => name switch { "prrz" => 90, "prx" => 10, "shxa" => 10, _ => DefaultMod(name) });
        if (!rotated.Geometry.TryProject(new(150, 82), out var pivot)
            || System.Numerics.Vector2.Distance(pivot, new(170, 82)) > .001f)
            throw new Exception("Base/Custom shxa 扩展支点应统一为 (160-shxa, 82)");
        if (!rotated.Geometry.TryProject(new(170, 82), out var tip)
            || System.Numerics.Vector2.Distance(tip, new(170, 102)) > .001f)
            throw new Exception("Base/Custom MatrixRotateZ 正角顺时针旋转不一致");
    }
    var tilted = KenomaGMK.Graphics.Scene.ProxyEffectFrame.Evaluate(0, false, true, true, 1,
        name => name switch { "prtrX" => 30, "prtrY" => -30, "prcl" => 220, "prcr" => 100, _ => DefaultMod(name) });
    if (!tilted.Projective || Math.Abs(tilted.Projection.M14 + .5f / 320f) > .00001f
        || Math.Abs(tilted.Projection.M24 - .5f / 320f) > .00001f || tilted.Alpha <= 0)
        throw new Exception("齐次透视或反向裁剪求值错误");
    var draws = new System.Collections.Generic.List<Pipeline.ProxyQuadDraw>();
    Pipeline.CompileProxyPass(draws, true, [tilted], .25, 1, 2, fieldOnly: false, clearFooter: true);
    if (draws.Count != 5 || !draws[4].Projective)
        throw new Exception("CompileProxyPass 未保留底衬与透视 Proxy 绘制项");
    if (!tilted.Geometry.TryProject(new(165, 110), out var hit)
        || KenomaGMK.Graphics.Scene.ProxyEffectFrame.Pick(1, false, true, true, 1,
            (_, name) => name switch { "prtrX" => 30, "prtrY" => -30, "prcl" => 220, "prcr" => 100, _ => DefaultMod(name) }, hit) != 0)
        throw new Exception("反向裁剪透视 Proxy 拾取失败");
    var crossing = KenomaGMK.Graphics.Scene.ProxyEffectFrame.Evaluate(0, false, true, false, 1,
        name => name switch { "prtrX" => .03, _ => DefaultMod(name) });
    if (!crossing.Geometry.ClipSegment(new(113, 82), new(208, 82), out var ca, out var cb)
        || ca.X < -.002f || cb.X > 320.002f || !float.IsFinite(ca.Y) || !float.IsFinite(cb.Y))
        throw new Exception("跨投影平面裁剪失败");
    var combined = KenomaGMK.Graphics.Scene.ProxyEffectFrame.Evaluate(0, false, true, true, 1,
        name => name switch { "prrz" => 25, "shxa" => 12, "prcl" => 220, "prcr" => 100, "prtrX" => 20, "shcl" => .25, _ => DefaultMod(name) });
    if (!combined.Projective || combined.SignedCrop.Left <= combined.SignedCrop.Right
        || combined.Origin != new System.Numerics.Vector2(148, 82) || combined.Mask.MaskStart.Z != .25f)
        throw new Exception("仿射/透视/反向裁剪/波形/遮罩组合求值错误");
    var stageFrame = new KenomaGMK.Graphics.Scene.SceneFrame(0, 0, false, false, [], new System.Collections.Generic.Dictionary<string, double>(),
        [new("sp_b", default, System.Numerics.Vector2.One, 0, 1, 0, 0xffffff, "s", 0, 0, false) { DrawOrder = 20 }], [])
    {
        Rectangles = [new(new(0, 0, 10, 10), 0xffffff, 1, "s") { DrawOrder = 10 }],
        Surfaces = [new("application", System.Numerics.Matrix3x2.Identity, new(0, 0, 320, 180), 1, "s") { DrawOrder = 15 }]
    };
    var stageCommands = new System.Collections.Generic.List<KenomaGMK.Graphics.Scene.SceneStageCommand>();
    stageFrame.CollectStageCommands("s", stageCommands);
    if (!stageFrame.HasStageSurfaces("s") || stageCommands.Count != 3
        || stageCommands[0].Rectangle == null || stageCommands[1].Surface == null || stageCommands[2].Sprite == null)
        throw new Exception("SceneFrame 阶段命令排序错误");
    Console.WriteLine("ProxyEffectFrame & SceneFrame: GML pivot/rotation, projective tilt, reversed crop, picking and stage order passed");
}

SurfaceChecks.Run();
{
    // A scalar array is reflected as separate fields by ShaderSourceCompiler,
    // but its GameMaker upload uses the unindexed name.
    var values = new Dictionary<string, double[]> { ["weights"] = [1, -2, 1] };
    var pass = new KenomaGMK.Graphics.Scene.NativeShaderPass("source", values, new Dictionary<string,string>(), [], []);
    var resources = new Dictionary<string, Pipeline.Extent>();
    var layout = new KenomaGMK.Graphics.Scene.MaterialLayout
    {
        Vectors = 3,
        Fields = [
            new() { Name="weights[0]", Type="float", Offset=0, Components=1, Count=1 },
            new() { Name="weights[1]", Type="float", Offset=1, Components=1, Count=1 },
            new() { Name="weights[2]", Type="float", Offset=2, Components=1, Count=1 }
        ]
    };
    byte[] bound = layout.Bind(pass, 0, Pipeline.LogicalExtent, resources, false);
    if (BitConverter.ToSingle(bound, 0)!=1 || BitConverter.ToSingle(bound, 16)!=-2 ||
        BitConverter.ToSingle(bound, 32)!=1 || BitConverter.ToSingle(bound, 4)!=0)
        throw new Exception("Runtime scalar array was not bound at std140 stride");
    values["weights[1]"] = [7];
    if (BitConverter.ToSingle(layout.Bind(pass, 0, Pipeline.LogicalExtent, resources, false),16)!=7 ||
        KenomaGMK.Graphics.Scene.MaterialLayout.ResolveUniform("weights[3]",pass,0,Pipeline.LogicalExtent,resources,false)!=null)
        throw new Exception("Array fallback overrode a field or accepted an invalid index");
}
{
    byte[] block = new byte[48];
    KenomaGMK.Graphics.Scene.UniformBlock.Write<double>(block,16,2,2,false,[1.25,-2,3,4]);
    KenomaGMK.Graphics.Scene.UniformBlock.Write<float>(block,0,1,1,true,[7]);
    if (BitConverter.ToInt32(block,0)!=7 || BitConverter.ToSingle(block,16)!=1.25f ||
        BitConverter.ToSingle(block,20)!=-2 || BitConverter.ToInt32(block,24)!=0 ||
        BitConverter.ToSingle(block,32)!=3 || BitConverter.ToSingle(block,36)!=4)
        throw new Exception("Uniform block type, offset or array stride changed.");
    Console.WriteLine("UniformBlock: integer encoding, vector offset and array stride passed");
}
{
    var app = Pipeline.LogicalExtent;
    var hd = Pipeline.SourceGrid(1440);
    var basic = new Pipeline.FrameComposition();
    var shader = basic with { ObjectShader = true };
    var desktop = Pipeline.PlanPresentation(app, hd, shader, "desktop");
    if (desktop.World != app || desktop.Output != hd || !desktop.Desktop || !desktop.SeparateWorld ||
        desktop.PostToOutput || !Pipeline.PlanPresentation(app, app, basic, "desktop").SeparateWorld)
        throw new Exception("Desktop must sample a distinct, source-sized application.");
    var gui = Pipeline.PlanPresentation(app, hd, basic, null);
    if (gui.World != app || gui.Output != hd || !gui.SeparateWorld || gui.PostToOutput ||
        Pipeline.PlanPresentation(app, hd, basic with { HudBeforePost = true }, null) != gui ||
        Pipeline.PlanPresentation(app, hd, false, null, false) != Pipeline.PlanPresentation(app, hd, false, null, true) ||
        Pipeline.PlanPresentation(hd, app, basic, null).Output != hd)
        throw new Exception("GUI raster depends on feedback/dialogue or downsampled an oversized source.");
    var inspect = Pipeline.PlanPresentation(app, hd, shader with { InspectApplication = true }, null);
    if (inspect.Output != app || inspect.World != app || inspect.PostToOutput)
        throw new Exception("Application inspection must not include GUI presentation.");
    var late = shader with { LateProxy = true, Quantize = true };
    var before = Pipeline.PlanPresentation(app, hd, late, null);
    var after = Pipeline.PlanPresentation(app, hd, late with { PostAfterProxy = true }, null);
    var capture = shader with { Composite = true, CompositeAfterGui = true, CompositeApplication = true };
    if (before.World != app || before.PostToOutput || after.World != app || !after.PostToOutput ||
        before.Output != hd || after.Output != hd || Pipeline.PlanPresentation(app, hd, capture, "filter-chain").PostToOutput)
        throw new Exception("Proxy or application snapshot was resized before the GUI Begin draw.");
    var plain = new KenomaGMK.Graphics.Scene.NativeShaderPass("plain", new Dictionary<string,double[]>(), new Dictionary<string,string>(), [], []);
    if (!Pipeline.PlanPresentation(app, hd, shader, null).PostToOutput ||
        Pipeline.PostPassExtent(shader, app, hd, [plain]) != hd ||
        Pipeline.PostPassExtent(late, app, hd, [plain]) != app ||
        Pipeline.PostPassExtent(capture, app, hd, [plain]) != app)
        throw new Exception("GUI Begin shader grid must depend on its target, not active distortion uniforms.");
    Console.WriteLine("Presentation: application, GUI Begin, GUI, proxy, desktop and inspection grids passed");
}
{
    Span<Pipeline.FrameStep> storage=stackalloc Pipeline.FrameStep[Pipeline.MaxFrameSteps];
    var frame=new Pipeline.FrameComposition{BackgroundFilters=true,Mask=true,LateProxy=true,RoomFilters=true,
        ObjectShader=true,PostAfterProxy=true,Quantize=true,AfterEffects=true,UnfilteredProxy=true,
        Composite=true,CompositeApplication=true,CompositeAfterGui=true,FinalGui=true};
    var ops=Pipeline.CompileFrame(frame,storage).ToArray();
    if(!System.Linq.Enumerable.SequenceEqual(System.Linq.Enumerable.Select(ops,x=>x.Pass),new[]{
        Pipeline.FramePass.Background,Pipeline.FramePass.BackgroundFilters,Pipeline.FramePass.Mask,
        Pipeline.FramePass.WorldGeometry,Pipeline.FramePass.RoomFilters,Pipeline.FramePass.Quantize,Pipeline.FramePass.SaveProxySource,
        Pipeline.FramePass.AfterEffects,Pipeline.FramePass.SaveApplication,Pipeline.FramePass.LateProxy,Pipeline.FramePass.ObjectShader,
        Pipeline.FramePass.PresentWorld,Pipeline.FramePass.Gui,Pipeline.FramePass.GuiComposite,Pipeline.FramePass.FinalGui}))
        throw new Exception("Frame order changed.");
    if(Array.Find(ops,x=>x.Pass==Pipeline.FramePass.LateProxy).Input!=Pipeline.FrameImage.ProxySnapshot ||
        Array.Find(ops,x=>x.Pass==Pipeline.FramePass.GuiComposite).Input!=Pipeline.FrameImage.ApplicationSnapshot)
        throw new Exception("A snapshot consumer was rebound to current output.");
    // Distinct symbolic images expose accidental source reuse even if the pass list is correct.
    var result = Pipeline.ExecuteFrame(frame, "scene", new Pipeline.FrameOperations<string>
    {
        BackgroundFilters = x => x + "/bg", RoomFilters = x => x + "/room",
        Quantize = (x, _) => x + "/quant", Geometry = (_, _) => true,
        Capture = (x, slot) => x + "/" + slot, WritableWorld = x => x + "/written",
        Proxy = (x, late) => late && x == "scene/bg/room/quant/UnfilteredProxySource" ? "proxy" : throw new Exception("proxy input: " + x),
        ObjectShader = (x, _) => x + "/fx", Present = x => x + "/present",
        Composite = (current, source, kind, afterGui) =>
            current == "proxy/fx/present" && source == "scene/bg/room/quant/written/CompositeApplication" &&
            kind == Pipeline.FrameImage.ApplicationSnapshot && afterGui ? "composited" : throw new Exception("composite input")
    });
    if (result != "composited") throw new Exception("Incorrect surviving image");
    var probe=Pipeline.CompileFrame(frame with{InspectApplication=true},storage);
    if(probe[^1].Pass!=Pipeline.FramePass.PresentWorld)throw new Exception("Inspection captured GUI content.");
    Console.WriteLine("RenderPipeline: complete frame order, snapshot fork, final HUD and inspection boundaries passed.");
}

// Draw End must operate on the room-filter result, before the first snapshot
// and post shader, even when the host requests a final GUI group as well.
{
    var covered = Pipeline.BuildComposition(Pipeline.ProxyBoundary.None, roomFilters:true, afterEffects:true)
        with { HudBeforePost = true };
    var order = Pipeline.CompileFrame(covered, new Pipeline.FrameStep[Pipeline.MaxFrameSteps]).ToArray();
    if (Array.FindIndex(order, s => s.Pass == Pipeline.FramePass.AfterEffects) + 1 !=
        Array.FindIndex(order, s => s.Pass == Pipeline.FramePass.DrawEndFeedback))
        throw new Exception("A room cover must precede Draw End feedback");
    Pipeline.PrepareFeedbackOpacity(.5);
    var frame = Pipeline.BuildComposition(Pipeline.ProxyBoundary.AfterRoom,
        roomFilters:true, objectShader:true, unfilteredProxy:true, finalGui:true) with { HudBeforePost = true };
    var draws = 0;
    Pipeline.ExecuteFrame(frame, 1, new Pipeline.FrameOperations<int>
    {
        RoomFilters = _ => 2, Present = x => x, Proxy = (x, _) => x,
        Geometry = (pass, input) =>
        {
            if (pass == Pipeline.FramePass.FinalGui) throw new Exception("Duplicate GUI feedback");
            if (pass == Pipeline.FramePass.DrawEndFeedback)
            {
                if (input != 2 || Color.White.A != .5f) throw new Exception("Wrong Draw End target/opacity");
                draws++;
            }
            return true;
        },
        Capture = (x, _) => draws == 1 ? x : throw new Exception("Snapshot omitted feedback"),
        ObjectShader = (x, _) => draws == 1 && Color.White.A == 1 ? x : throw new Exception("Shader feedback order")
    });
    if (draws != 1) throw new Exception("Draw End count");
}

// Story GUI is always full strength. Only the separate feedback pass fades.
foreach (double opacity in new[] { 0, .5, 1 })
{
    Pipeline.PrepareFeedbackOpacity(opacity);
    var f = Pipeline.BuildComposition(Pipeline.ProxyBoundary.None, compositeAfterGui:true, finalGui:opacity == 1);
    bool gui = false, feedback = false;
    Pipeline.ExecuteFrame(f, 0, new Pipeline.FrameOperations<int>
    {
        Present = x => x, Capture = (x, _) => x,
        Geometry = (pass, _) =>
        {
            if (pass == Pipeline.FramePass.Gui) gui = Color.White.A == 1 && f.FinalGui;
            if (pass == Pipeline.FramePass.FinalGui)
                feedback = Color.White.A == opacity && Color.Hex(0).Alpha(.5).A == opacity * .5;
            return true;
        }
    });
    if (!gui || feedback != (opacity > 0) || Color.White.A != 1 ||
        Pipeline.BuildComposition(Pipeline.ProxyBoundary.None, compositeAfterGui:true).FinalGui)
        throw new Exception("Feedback fade escaped its frame or changed story GUI.");
}

if (args.Length == 2 && args[0] == "--gpu") GpuSmoke.Run(args[1]);

// 首遍半径为开方值，随后交替取负号，强度向下量化到 8 位。
var glow = new KenomaGMK.Graphics.GlowPasses<double>(16, 4, .5);
foreach (double radius in new double[]{2,-4,8,-16})
{
    if (glow.Radius != radius || glow.Tint != 127d/255) throw new Exception("Glow pass 参数错误。");
    glow.Advance();
}

// 6222 optimized glow packs RGB instead of truncating a draw alpha.
var optimized = KenomaGMK.Graphics.Scene.BuiltinMaterial.Glow(.5, 256, 5, 0) with
    { Shader = KenomaGMK.Graphics.Scene.BuiltinMaterial.OptimizedGlow };
int optimizedCombines = 0;
Pipeline.ExecuteMaterial<int,int>(optimized, -1, -2, slot => (int)slot, t => t, _ => new(320,180),
    (_, _, pass, _, _) => {
        if (pass.Shader != KenomaGMK.Graphics.Scene.BuiltinMaterial.Combine) return;
        if (pass.Uniforms["intensity"][0] != 128d/255) throw new Exception("6222 half tint is 128/255.");
        optimizedCombines++;
    }, (_,_) => {});
if (optimizedCombines != 5) throw new Exception("Expected five optimized glow combines.");

ImagePoseChecks.Run();

// 90 度字幕在屏幕坐标中按负角旋转；顶点经过缩放后再平移。
var caption = KenomaGMK.Graphics.Scene.CustomTextLayout.Create(100, 20, 2, 90, 8, -1, 3, 1);
var endpoint = System.Numerics.Vector2.Transform(System.Numerics.Vector2.UnitX, caption.Matrix);
if (caption.Top != -12 || caption.Step != 8 || caption.Height != 24 ||
    System.Numerics.Vector2.Distance(endpoint, new(100, 18)) > .0001f)
    throw new Exception("字幕变换与垂直居中错误");

ShaderPackChecks.Run();
if (args.Length == 2 && args[0] == "--shader-packs") ShaderPackChecks.Corpus(args[1]);
NoteGeometryChecks.Run();

if (args.Length == 2 && args[0] == "--shader-cache") ShaderCacheChecks.Run(args[1]);

{
    var normal=new KenomaGMK.Graphics.Notes.SkinPixels(3,1,1,0,0,0,3,1,3,1,[0,0,255,255, 0,0,255,255, 0,0,255,255]);
    var overlay=new KenomaGMK.Graphics.Notes.SkinPixels(1,1,0,0,0,0,1,1,1,1,[255,0,0,255]);
    byte[] pixels=new byte[12];
    KenomaGMK.Graphics.Notes.PartialSkinMix.WriteBand(pixels,3,normal,overlay,.5,true);
    if(!pixels.AsSpan().SequenceEqual(new byte[]{0,0,255,255,128,0,128,255,0,0,255,255}))
        throw new Exception("Custom bumper extents or source/overlay rounding");
    KenomaGMK.Graphics.Notes.PartialSkinMix.WriteBand(pixels,1,normal,overlay,.5,false);
    if(!pixels.AsSpan(0,4).SequenceEqual(new byte[]{128,0,128,255}))throw new Exception("Native bumper origin");
    Console.WriteLine("PASS shared partial-skin blend and native/custom extents");
}

{
    var material=new KenomaGMK.Graphics.Scene.NativeShaderPass("sampling",new Dictionary<string,double[]>(),
        new Dictionary<string,string>{{"noise","sprite"}},["noise"],["blurred"]);
    var inputs=new KenomaGMK.Graphics.Scene.MaterialInputs<string>(material,["noise","gm_BaseTexture","blurred"],
        new("world",new(640,360)),(id,repeat,linear)=>id=="sprite"&&repeat&&linear?new("noiseTex",new(64,32)):throw new Exception("sampler state"),
        "blurred",new("scratch",new(320,180)));
    if(inputs.Slots[0].Resource.Image!="noiseTex"||inputs.Slots[1].Resource.Image!="world"||inputs.Slots[2].Repeat||
        inputs.Extents["blurred"].Width!=320||inputs.Extents["noise"].Height!=32)throw new Exception("Reflected sampler order or transient metadata");
    byte[] snapshot = new byte[64];
    snapshot[60] = 17;
    KenomaGMK.SDL3.MaterialBlock.Write(
        [new("gm_pSurfaceDimensions","vec2",0),new("noiseDimensions","vec2",16),
         new("gm_pPreMultiplyAlpha","bool",32),new("gm_pTime","float",48)],
        snapshot, material, inputs, new(640,360), 2.5, true);
    if (BitConverter.ToSingle(snapshot,0)!=640 || BitConverter.ToSingle(snapshot,4)!=360 ||
        BitConverter.ToSingle(snapshot,16)!=64 || BitConverter.ToSingle(snapshot,20)!=32 ||
        BitConverter.ToInt32(snapshot,32)!=1 || BitConverter.ToSingle(snapshot,48)!=2.5f || snapshot[60]!=17)
        throw new Exception("Reflected material byte offsets, generated uniforms, or padding changed");
    Console.WriteLine("PASS shared sampler binding order, wrapping and transient inputs");
}

{
    // Shared playfield band sequence, legacy rail geometry, BuiltinMaterial lookup/diagnostics, and SDL3 GpuBackend policy.
    var recordedBands = new List<string>();
    KenomaGMK.Graphics.Scene.PlayfieldLayerBands.Draw(
        layer => recordedBands.Add(layer.ToString()),
        (lo, hi) => recordedBands.Add($"[{lo},{hi})"));
    string[] expectedBands =
    [
        "Rails", "AfterRails", "[-200,-100)", "FixedJudgment", "[-100,0)",
        "HoldOverlay", "BeforeNotes", "[0,10)", "Subtitles", "[10,50)",
        "Checker", "[50,350)", "Notes", "[350,375)", "HitFeedback",
        "[375,400)", "Covers", "[400,1000)"
    ];
    if (!System.Linq.Enumerable.SequenceEqual(recordedBands, expectedBands))
        throw new Exception("PlayfieldLayerBands draw sequence changed: " + string.Join(" -> ", recordedBands));
    if (KenomaGMK.Graphics.Scene.PlayfieldLayerBands.LegacyRailFills.Length != 7 ||
        KenomaGMK.Graphics.Scene.PlayfieldLayerBands.LegacyRailFills[0].Bounds.X != 115 ||
        KenomaGMK.Graphics.Scene.PlayfieldLayerBands.LegacyRailFills[^1].Bounds.X +
        KenomaGMK.Graphics.Scene.PlayfieldLayerBands.LegacyRailFills[^1].Bounds.W != 206)
        throw new Exception("LegacyRailFills geometry mismatch");

    if (!KenomaGMK.Graphics.Scene.BuiltinMaterial.TryResolveInlineFragment(KenomaGMK.Graphics.Scene.BuiltinMaterial.Combine, out var combineSrc) ||
        !combineSrc.Contains("blurred") ||
        KenomaGMK.Graphics.Scene.BuiltinMaterial.ResolveShaderFileName("_filter_underwater_shader") != "water.frag" ||
        KenomaGMK.Graphics.Scene.BuiltinMaterial.ResolveShaderFileName(KenomaGMK.Graphics.Scene.BuiltinMaterial.CustomMain) != "custom.frag")
        throw new Exception("BuiltinMaterial mapping mismatch");
    bool unknownRejected = false;
    try { _ = KenomaGMK.Graphics.Scene.BuiltinMaterial.ResolveShaderFileName("_filter_nonexistent_shader"); }
    catch (System.IO.InvalidDataException ex) when (ex.Message.Contains("_filter_nonexistent_shader")) { unknownRejected = true; }
    if (!unknownRejected) throw new Exception("Unknown material did not emit explicit InvalidDataException diagnostic");

    if (KenomaGMK.SDL3.GpuBackend.DefaultDriver(KenomaGMK.SDL3.GpuBackendPlatform.MacOS) != "metal" ||
        KenomaGMK.SDL3.GpuBackend.DefaultDriver(KenomaGMK.SDL3.GpuBackendPlatform.IOS) != "metal" ||
        KenomaGMK.SDL3.GpuBackend.DefaultDriver(KenomaGMK.SDL3.GpuBackendPlatform.Windows) != "direct3d12" ||
        KenomaGMK.SDL3.GpuBackend.DefaultDriver(KenomaGMK.SDL3.GpuBackendPlatform.Linux) != "vulkan")
        throw new Exception("Platform default GPU driver mismatch");

    var winCandidates = KenomaGMK.SDL3.GpuBackend.Candidates(KenomaGMK.SDL3.GpuBackendPlatform.Windows);
    if (winCandidates.Length != 2 || winCandidates[0].Driver != "direct3d12" || winCandidates[1].Driver != "vulkan")
        throw new Exception("Windows GPU candidate fallback order changed");
    var forcedCandidates = KenomaGMK.SDL3.GpuBackend.Candidates(KenomaGMK.SDL3.GpuBackendPlatform.MacOS, "vulkan");
    if (forcedCandidates.Length != 1 || forcedCandidates[0].Driver != "vulkan" ||
        forcedCandidates[0].AcceptedFormats != KenomaGMK.SDL3.GpuShaderFormatFlags.SpirV)
        throw new Exception("Explicit GPU driver override failed to lock candidate");

    if (KenomaGMK.SDL3.GpuBackend.SelectShaderFormat("metal", (uint)(KenomaGMK.SDL3.GpuShaderFormatFlags.Msl | KenomaGMK.SDL3.GpuShaderFormatFlags.MetalLib)) != KenomaGMK.SDL3.PackedShaderFormat.Msl ||
        KenomaGMK.SDL3.GpuBackend.EntryPointFor(KenomaGMK.SDL3.PackedShaderFormat.Msl) != "main0" ||
        KenomaGMK.SDL3.GpuBackend.SelectShaderFormat("direct3d12", (uint)KenomaGMK.SDL3.GpuShaderFormatFlags.Dxil) != KenomaGMK.SDL3.PackedShaderFormat.Dxil ||
        KenomaGMK.SDL3.GpuBackend.SelectShaderFormat("vulkan", (uint)KenomaGMK.SDL3.GpuShaderFormatFlags.SpirV) != KenomaGMK.SDL3.PackedShaderFormat.SpirV ||
        KenomaGMK.SDL3.GpuBackend.EntryPointFor(KenomaGMK.SDL3.PackedShaderFormat.SpirV) != "main")
        throw new Exception("Driver/shader format or entry point matching failed");

    foreach (var (badDriver, badFormats) in new (string, uint)[]
    {
        ("metal", (uint)KenomaGMK.SDL3.GpuShaderFormatFlags.SpirV),
        ("direct3d12", (uint)KenomaGMK.SDL3.GpuShaderFormatFlags.SpirV),
        ("vulkan", (uint)KenomaGMK.SDL3.GpuShaderFormatFlags.Msl),
        ("opengl", (uint)KenomaGMK.SDL3.GpuShaderFormatFlags.SpirV),
        ("", 0xFFu)
    })
    {
        bool threw = false;
        try { _ = KenomaGMK.SDL3.GpuBackend.SelectShaderFormat(badDriver, badFormats); }
        catch (PlatformNotSupportedException) { threw = true; }
        if (!threw) throw new Exception($"Unsupported driver/format combination ({badDriver}, 0x{badFormats:X}) was not rejected");
    }

    if (KenomaGMK.SDL3.GpuBackend.ParsePreference(null).Mode != KenomaGMK.SDL3.RenderDriverMode.AutoGpuWithFallback ||
        KenomaGMK.SDL3.GpuBackend.ParsePreference("software").Mode != KenomaGMK.SDL3.RenderDriverMode.Software ||
        KenomaGMK.SDL3.GpuBackend.ParsePreference("gpu") != new KenomaGMK.SDL3.RenderDriverPreference(KenomaGMK.SDL3.RenderDriverMode.RequireGpu, null) ||
        KenomaGMK.SDL3.GpuBackend.ParsePreference("METAL") != new KenomaGMK.SDL3.RenderDriverPreference(KenomaGMK.SDL3.RenderDriverMode.RequireGpu, "metal"))
        throw new Exception("RenderDriverPreference classification mismatch");

    foreach (Action invalidCall in new Action[]
    {
        () => _ = KenomaGMK.SDL3.GpuBackend.ParsePreference("bogus-driver"),
        () => _ = KenomaGMK.SDL3.GpuBackend.Candidates(KenomaGMK.SDL3.GpuBackendPlatform.MacOS, "opengl"),
        () => _ = KenomaGMK.SDL3.GpuBackend.DefaultDriver(KenomaGMK.SDL3.GpuBackendPlatform.Other)
    })
    {
        bool threw = false;
        try { invalidCall(); }
        catch (PlatformNotSupportedException) { threw = true; }
        if (!threw) throw new Exception("Expected PlatformNotSupportedException for invalid GPU backend configuration");
    }

    if (!KenomaGMK.SDL3.GpuBackend.IsSoftwareVulkan("llvmpipe (LLVM 19)", "Mesa") ||
        !KenomaGMK.SDL3.GpuBackend.IsSoftwareVulkan("Microsoft Basic Render Driver", "Dozen") ||
        KenomaGMK.SDL3.GpuBackend.IsSoftwareVulkan("Apple M3 Max", "MoltenVK") ||
        KenomaGMK.SDL3.GpuBackend.IsSoftwareVulkan("NVIDIA GeForce RTX 4080", "Dozen"))
        throw new Exception("Software Vulkan heuristic mismatch");

    Console.WriteLine("PASS shared BuiltinMaterial mapping, PlayfieldLayerBands order, and SDL3 GpuBackend policy");
}
RenderMigrationChecks.Run();
GameplayHudChecks.Run();
