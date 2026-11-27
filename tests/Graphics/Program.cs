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

SurfaceChecks.Run();

if (args.Length == 2 && args[0] == "--gpu") GpuSmoke.Run(args[1]);

// 首遍半径为开方值，随后交替取负号，强度向下量化到 8 位。
var glow = new KenomaGMK.Graphics.GlowPasses<double>(16, 4, .5);
foreach (double radius in new double[]{2,-4,8,-16})
{
    if (glow.Radius != radius || glow.Tint != 127d/255) throw new Exception("Glow pass 参数错误。");
    glow.Advance();
}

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
