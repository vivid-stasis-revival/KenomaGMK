#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;

namespace KenomaGMK.Graphics.Scene;

/// <summary>单一合成阶段内按 DrawOrder 排序的公共场景命令。</summary>
public readonly struct SceneStageCommand
{
    public int DrawOrder { get; }
    public NativeSpriteCommand? Sprite { get; }
    public NativeRectCommand? Rectangle { get; }
    public NativeLineCommand? Line { get; }
    public NativeTextCommand? Text { get; }
    public NativeSurfaceCommand? Surface { get; }

    public SceneStageCommand(NativeSpriteCommand sprite) { DrawOrder = sprite.DrawOrder; Sprite = sprite; }
    public SceneStageCommand(NativeRectCommand rectangle) { DrawOrder = rectangle.DrawOrder; Rectangle = rectangle; }
    public SceneStageCommand(NativeLineCommand line) { DrawOrder = line.DrawOrder; Line = line; }
    public SceneStageCommand(NativeTextCommand text) { DrawOrder = text.DrawOrder; Text = text; }
    public SceneStageCommand(NativeSurfaceCommand surface) { DrawOrder = surface.DrawOrder; Surface = surface; }
}

/// <summary>Host bindings for the five ordered scene commands. The frame owns dispatch and draw order.</summary>
public interface ISceneStageSink
{
    void Draw(NativeSpriteCommand sprite);
    void Draw(NativeRectCommand rectangle);
    void Draw(NativeLineCommand line);
    void Draw(NativeTextCommand text);
    void Draw(NativeSurfaceCommand surface);
}

/// <summary>渲染一帧所需的公共命令。时间以毫秒表示；列表按引用传入，生成者应在消费者绘制完成前保持内容有效。</summary>
public record SceneFrame(double TimeMs, double Beat, bool ApplyProxies, bool ProxyMode00,
    IReadOnlyList<ProxyEffectFrame> Proxies, IReadOnlyDictionary<string, double> Globals,
    IReadOnlyList<NativeSpriteCommand> Sprites, IReadOnlyList<string> Unimplemented)
{
    public void ExecuteStage<T>(string stage, List<SceneStageCommand> scratch, T sink) where T : ISceneStageSink
    {
        CollectStageCommands(stage, scratch);
        foreach (var command in scratch)
        {
            if (command.Sprite is { } sprite) sink.Draw(sprite);
            else if (command.Rectangle is { } rectangle) sink.Draw(rectangle);
            else if (command.Line is { } line) sink.Draw(line);
            else if (command.Text is { } text) sink.Draw(text);
            else if (command.Surface is { } surface) sink.Draw(surface);
            else throw new InvalidOperationException("Empty command in scene stage " + stage);
        }
    }

    /// <summary>Evaluated application-surface width; the GUI and fixed proxy history have separate grids.</summary>
    public int ApplicationWidth { get; init; } = 320;
    public bool DrawDefaultHoldOverlay { get; init; } = true;
    public PlayfieldLayerBands.PlayfieldOverlayPlan PlayfieldOverlays { get; init; } =
        new(true, false, PlayfieldLayerBands.DefaultRailsSprite, 1f, false,
            true, PlayfieldLayerBands.DefaultHoldOverlaySprite, 0, false, 1f);

    /// <summary>房间各深度层的图像、平铺和独立特效配置。</summary>
    public IReadOnlyList<NativeRoomLayerFrame> RoomLayers { get; init; } = [];
    /// <summary>背景热浪与大半径模糊滤镜链（在颗粒/背景层上执行）。</summary>
    public IReadOnlyList<NativeShaderPass> BackgroundFilterPasses { get; init; } = [];
    /// <summary>前景公共房间滤镜链（已按原版深度与插入点排序）。</summary>
    public IReadOnlyList<NativeShaderPass> RoomFilterPasses { get; init; } = [];
    /// <summary>场景后处理，顺序为提交顺序。</summary>
    public IReadOnlyList<NativeShaderPass> PostPasses { get; init; } = [];
    public IReadOnlyList<NativeFireworkBatch> Fireworks { get; init; } = [];
    public NativeShaderPass? TerminalQuantize { get; init; }

    /// <summary>应用目标合成阶段的 shader 列表。</summary>
    public IReadOnlyList<NativeShaderPass> CompositePasses { get; init; } = [];
    /// <summary>独立桌面窗口目标使用的滤镜。</summary>
    public NativeShaderPass? DesktopWindowShader { get; init; }
    /// <summary>是否启用应用目标合成。</summary>
    public bool CompositeEnabled { get; init; } = true;
    /// <summary>按 Stage 和 DrawOrder 参与合成的矩形。</summary>
    public IReadOnlyList<NativeRectCommand> Rectangles { get; init; } = [];
    /// <summary>带独立混合模式的线段。</summary>
    public IReadOnlyList<NativeLineCommand> Lines { get; init; } = [];
    /// <summary>谱面声明的图片实例。</summary>
    public IReadOnlyList<NativeCustomImage> CustomImages { get; init; } = [];
    /// <summary>字体与换行参数由每个文字命令指定。</summary>
    public IReadOnlyList<NativeTextCommand> Text { get; init; } = [];
    /// <summary>对已命名 Surface 的引用及合成变换。</summary>
    public IReadOnlyList<NativeSurfaceCommand> Surfaces { get; init; } = [];
    /// <summary>宿主合成策略，控制遮罩、后处理、Proxy 边界与混合顺序。</summary>
    public NativeRenderPolicy Policy { get; init; } = new();
    /// <summary>持久棋盘瓦片层帧。</summary>
    public NativeCheckerFrame? Checker { get; init; }
    /// <summary>当前激活的交互式插段演出状态。</summary>
    public NativeInterludeFrame? Interlude { get; init; }
    /// <summary>当前时刻的音符皮肤名与定时撞块可见性。</summary>
    public NativeSkinFrame Skin { get; init; } = new("normal", false);
    /// <summary>当前自制/原版基础皮肤编号（0=normal, 1=stopmotion, 2=extendnova, 3=stargazers, 4=legacy200）。</summary>
    public int BaseSkinIndex { get; init; }
    /// <summary>局部皮肤混合因子。</summary>
    public NativeSkinBlendFrame PartialSkinBlend { get; init; } = new(0, false, false);
    /// <summary>是否处于 CGM Legacy 2.0.0 UI 模式（uimode &gt;= 0.5）。</summary>
    public bool LegacyUi { get; init; }
    /// <summary>是否启用 CGM Legacy 2.0.0 背景粒子模式（bgparticles200 &gt;= 0.5）。</summary>
    public bool LegacyParticles { get; init; }
    /// <summary>当前生效的顶部 HUD 临时读数覆盖（COUNTDOWN / CYCLE COUNT）。</summary>
    public (string Text, string Label, bool HideJudgement, int JudgementOffset)? HudCounter { get; init; }
    /// <summary>当前帧可见或已激活的信号/回调事件。</summary>
    public IReadOnlyList<NativeEffectEvent> Events { get; init; } = [];
    /// <summary>剧情序列触发的音效事件。</summary>
    public IReadOnlyList<NativeAudioCue> AudioCues { get; init; } = [];
    /// <summary>剧情序列触发的音频淡入淡出事件。</summary>
    public IReadOnlyList<NativeMusicFade> MusicFades { get; init; } = [];
    /// <summary>歌曲跳转控制事件。</summary>
    public IReadOnlyList<NativeSongSeek> SongSeeks { get; init; } = [];
    /// <summary>本帧触发的侧边粒子爆发批次。</summary>
    public IReadOnlyList<NativeParticleBurst> ParticleBursts { get; init; } = [];

    public double Value(string name, double fallback = 0) => Globals.GetValueOrDefault(name, fallback);
    public float HallOfMirrors => (float)Value("hom");
    public float UiAlpha => (float)Value("uialpha", 1);
    /// <summary>cc.Draw: score, pause, caption, difficulty, judgement statistics and pace.</summary>
    public float FixedHudAlpha => Policy.FadeFixedHudWithUiAlpha ? Math.Clamp(UiAlpha, 0f, 1f) : 1f;

    /// <summary>Combo and live judgement use the separate 6222 global.fade_in_track switch.</summary>
    public float FeedbackAlpha
    {
        get
        {
            if (Globals.TryGetValue("fade_in_track", out double live))
                return live > .5 ? Math.Clamp(UiAlpha, 0f, 1f) : 1f;
            if (!Policy.FadeFeedbackWithUiAlpha) return 1f;
            if (Policy.FeedbackFadeEnd is { } end)
                foreach (var ev in Events)
                    if (ev.Name == end.Callback && TimeMs >= ev.TimeMs + end.DurationMs)
                        return 1f;
            return Math.Clamp(UiAlpha, 0f, 1f);
        }
    }

    public float Contrast => (float)Value("fx_contrast", 1);
    public float ChromaDistortion => (float)Value("fx_chroma_distort");
    public float Glow => (float)Value("fx_glow");
    public float ParticleGlow => (float)Value("fx_particleglow", .5);
    public bool Film => Value("fx_film") >= .5;

    /// <summary>将 GameMaker 深度与同层序号统一映射为递增的绘制顺序键。</summary>
    public static int DrawOrderFromDepth(int depth, int sortOrder = 0) => -depth * 1000 + sortOrder;

    /// <summary>按原版深度降序（数值大先画在底层）及 SortOrder 升序排列精灵命令。</summary>
    public static NativeSpriteCommand[] SortSprites(IEnumerable<NativeSpriteCommand> sprites) =>
        sprites.OrderByDescending(static s => s.Depth).ThenBy(static s => s.SortOrder).ToArray();

    /// <summary>按原版深度降序排列房间层。</summary>
    public static NativeRoomLayerFrame[] SortRoomLayers(IEnumerable<NativeRoomLayerFrame> layers) =>
        layers.OrderByDescending(static r => r.Depth).ToArray();

    /// <summary>指定阶段是否引用已捕获的 Surface（决定是否在进入阶段前快照应用层）。</summary>
    public bool HasStageSurfaces(string stage)
    {
        for (int i = 0; i < Surfaces.Count; i++)
            if (Surfaces[i].Stage == stage) return true;
        return false;
    }

    /// <summary>收集指定阶段的全部公共绘制命令，按 DrawOrder 稳定排序后写入目标列表。</summary>
    public void CollectStageCommands(string stage, List<SceneStageCommand> destination)
    {
        destination.Clear();
        for (int i = 0; i < Sprites.Count; i++)
            if (Sprites[i].Stage == stage) destination.Add(new(Sprites[i]));
        for (int i = 0; i < Rectangles.Count; i++)
            if (Rectangles[i].Stage == stage) destination.Add(new(Rectangles[i]));
        for (int i = 0; i < Lines.Count; i++)
            if (Lines[i].Stage == stage) destination.Add(new(Lines[i]));
        for (int i = 0; i < Text.Count; i++)
            if (Text[i].Stage == stage) destination.Add(new(Text[i]));
        for (int i = 0; i < Surfaces.Count; i++)
            if (Surfaces[i].Stage == stage) destination.Add(new(Surfaces[i]));
        if (destination.Count <= 1) return;
        // List.Sort 不保证相等键稳定；用索引保持五类命令的原始相对提交次序。
        var indexed = new (int Order, int Sequence, SceneStageCommand Command)[destination.Count];
        for (int i = 0; i < destination.Count; i++)
            indexed[i] = (destination[i].DrawOrder, i, destination[i]);
        Array.Sort(indexed, static (a, b) =>
        {
            int cmp = a.Order.CompareTo(b.Order);
            return cmp != 0 ? cmp : a.Sequence.CompareTo(b.Sequence);
        });
        for (int i = 0; i < indexed.Length; i++)
            destination[i] = indexed[i].Command;
    }
}

/// <summary>目标代理的二维/齐次变换、有向源区域四个端点、透明度、波形及软遮罩。</summary>
public sealed record ProxyEffectFrame(int Index, Matrix3x2 Transform, Vector4 SourceRect,
    float Alpha, Vector3 WaveX, Vector3 WaveY, Vector4 MaskStart, Vector4 MaskFade)
{
    private readonly Matrix4x4? projection;
    private readonly double? rawAlpha;

    /// <summary>将源点变换到齐次空间的 4×4 行向量矩阵；未显式提供时由仿射矩阵提升。</summary>
    public Matrix4x4 Projection
    {
        get => projection ?? new Matrix4x4(Transform);
        init => projection = value;
    }

    /// <summary>是否需要保留齐次 W 分量至顶点投影与透视 UV 插值阶段。</summary>
    public bool Projective { get; init; }

    /// <summary>几何姿态本身是否有限且非退化（即使 pra 为 0，编辑器参考线仍可据此裁剪）。</summary>
    public bool Renderable { get; init; } = true;

    /// <summary>未经可见性截断的原始 pra 轨道采样值。</summary>
    public double RawAlpha
    {
        get => rawAlpha ?? Alpha;
        init => rawAlpha = value;
    }

    /// <summary>变换使用的源空间局部支点。</summary>
    public Vector2 Origin { get; init; } = new(160, 82);
    public double X { get; init; }
    public double Y { get; init; }
    public float Angle { get; init; }
    public double ScaleX { get; init; } = 1;
    public double ScaleY { get; init; } = 1;

    /// <summary>用于投影、逆投影与齐次视口裁剪的几何包装。</summary>
    public ProxyProjection Geometry => new(Projection, Renderable);

    /// <summary>全画布 UV 遮罩与软边缘。</summary>
    public ProxyMask Mask => ProxyMask.FromVectors(MaskStart, MaskFade);

    /// <summary>保留方向的有向源裁剪区域。</summary>
    public ProxyCrop SignedCrop => new(SourceRect.X, SourceRect.Y, SourceRect.Z, SourceRect.W);

    /// <summary>参考线与拾取共用的轨道区域，排除宽裁剪中额外露出的背景和界面。</summary>
    public ProxyCrop TrackCrop(double waveX = 0, double waveY = 0)
    {
        float minX = Math.Min(SourceRect.X, SourceRect.Z), maxX = Math.Max(SourceRect.X, SourceRect.Z);
        float minY = Math.Min(SourceRect.Y, SourceRect.W), maxY = Math.Max(SourceRect.Y, SourceRect.W);
        float left = Math.Max(minX, 113 - (float)Math.Abs(waveX));
        float right = Math.Min(maxX, 208 + (float)Math.Abs(waveX));
        float top = Math.Max(minY, -(float)Math.Abs(waveY));
        float bottom = Math.Min(maxY, 165 + (float)Math.Abs(waveY));
        return new(left, top, Math.Max(left, right), Math.Max(top, bottom));
    }

    /// <summary>按原版 GML Matrices + obj_base_gimmick Draw_64 / Other_21 及 CGMK 透视规则统一求值单个 Proxy。</summary>
    public static ProxyEffectFrame Evaluate(int index, bool mode00, bool custom, bool degreeTilt,
        double rotDir, Func<string, double> mod, int playfieldWidth = 92)
    {
        double scale = mod("przm") * mod("przmb") * mod("przmc");
        double sx = scale * mod("przx") * Math.Cos(mod("prrx") * Math.PI / 180);
        double sy = scale * mod("przy") * Math.Cos(mod("prry") * Math.PI / 180);
        double x = mod("prx") + mod("prxb") + mod("prxc") + mod("prxd");
        double y = mod("pry") + mod("pryb") + mod("pryc") + mod("pryd");
        double shxa = mod("shxa");
        var crop = ProxyCrop.Sample(mode00, shxa, mod("prct"), mod("prcb"), mod("prcl"), mod("prcr"), playfieldWidth);
        float left = crop.Left, right = crop.Right, top = crop.Top, bottom = crop.Bottom;

        float angle;
        Vector2 origin;
        Matrix3x2 affine;
        bool projective = false;
        Matrix4x4 proj;

        if (mode00)
        {
            angle = (float)(mod("prrz") + mod("prrzb"));
            origin = new((left + right) / 2f, 82.5f);
            affine = Matrix3x2.CreateTranslation(-origin)
                * Matrix3x2.CreateScale((float)sx, (float)sy)
                * Matrix3x2.CreateRotation(-angle * MathF.PI / 180f)
                * Matrix3x2.CreateTranslation(160 + (float)x, 82 + (float)y)
                * new Matrix3x2(1, 0, (float)mod("prsx"), 1, 0, 0);
            proj = new Matrix4x4(affine);
        }
        else
        {
            // obj_base_gimmick Create_0 的 MToOrigin=(-47,-82) 配合 Draw_64 的 left-oleft (oleft=113-shxa)
            // 使源支点恒为 (160-shxa, 82)，MatrixRotateZ 在 M[1] 取 +dsin，与 CGMK 完全同源。
            angle = (float)((mod("prrz") + mod("prrzb")) * rotDir);
            origin = new(160 - (float)shxa, 82);
            float skewX = (float)mod("prsx");
            float skewY = custom ? (float)mod("prsy") : 0f;
            affine = Matrix3x2.CreateTranslation(-origin)
                * Matrix3x2.CreateScale((float)sx, (float)sy)
                * Matrix3x2.CreateRotation(angle * MathF.PI / 180f)
                * new Matrix3x2(1, -skewY, -skewX, 1, 0, 0)
                * Matrix3x2.CreateTranslation(160 + (float)x, 82 + (float)y);

            double tx = custom ? mod("prtrX") : 0, ty = custom ? mod("prtrY") : 0;
            projective = custom && (tx != 0 || ty != 0);
            if (projective)
            {
                float c = (float)Math.Cos(angle * Math.PI / 180), s = (float)Math.Sin(angle * Math.PI / 180);
                var rotation = new Matrix4x4(c, s, 0, 0, -s, c, 0, 0, 0, 0, 1, 0, 0, 0, 0, 1);
                var trapezoid = Matrix4x4.Identity;
                if (degreeTilt)
                {
                    tx *= Math.PI / 180;
                    ty *= Math.PI / 180;
                    double distance = mod("prtrD"), inv = distance == 0 ? 0 : 1 / distance;
                    trapezoid.M11 = (float)Math.Cos(ty);
                    trapezoid.M22 = (float)Math.Cos(tx);
                    trapezoid.M14 = (float)(Math.Sin(ty) * inv);
                    trapezoid.M24 = (float)(Math.Sin(tx) * inv);
                }
                else
                {
                    trapezoid.M14 = (float)tx;
                    trapezoid.M24 = (float)ty;
                }
                var skew = Matrix4x4.Identity;
                skew.M12 = -skewY;
                skew.M21 = -skewX;
                proj = Matrix4x4.CreateTranslation(-origin.X, -origin.Y, 0)
                    * Matrix4x4.CreateScale((float)sx, (float)sy, 1)
                    * rotation * trapezoid * skew
                    * Matrix4x4.CreateTranslation((float)(160 + x), (float)(82 + y), 0);
            }
            else
            {
                proj = new Matrix4x4(affine);
            }
        }

        double pra = mod("pra");
        bool finite = float.IsFinite(left) && float.IsFinite(right) && float.IsFinite(top) && float.IsFinite(bottom)
            && double.IsFinite(sx) && double.IsFinite(sy)
            && float.IsFinite(proj.M11) && float.IsFinite(proj.M12) && float.IsFinite(proj.M14)
            && float.IsFinite(proj.M21) && float.IsFinite(proj.M22) && float.IsFinite(proj.M24)
            && float.IsFinite(proj.M41) && float.IsFinite(proj.M42) && float.IsFinite(proj.M44);
        bool nonDegenerate = Math.Abs(sx) > .001 && Math.Abs(sy) > .001;
        bool renderable = finite && nonDegenerate
            && (!mode00 || (double.IsFinite(pra) && pra > .001 && Math.Abs(x) < 240 && Math.Abs(y - 8) < 240));
        bool visible = renderable && double.IsFinite(pra) && pra > .001 && left != right && top != bottom;
        var mask = ProxyMask.Sample(mod);

        return new ProxyEffectFrame(
            index,
            affine,
            new(left, top, right, bottom),
            visible ? (float)pra : 0f,
            new((float)mod("shxs"), (float)mod("shxp"), (float)shxa),
            new((float)mod("shys"), (float)mod("shyp"), (float)mod("shya")),
            mask.MaskStart,
            mask.MaskFade)
        {
            Projection = proj,
            Projective = projective,
            Renderable = renderable,
            RawAlpha = pra,
            Origin = origin,
            X = x,
            Y = y,
            Angle = angle,
            ScaleX = sx,
            ScaleY = sy
        };
    }

    /// <summary>按原版从大索引到小索引（从后往前）顺序求值全部 Proxy。</summary>
    public static ProxyEffectFrame[] EvaluateList(int count, bool mode00, bool custom, bool degreeTilt,
        double rotDir, Func<int, string, double> mod, int playfieldWidth = 92)
    {
        if (count <= 0) return [];
        var result = new ProxyEffectFrame[count];
        int write = 0;
        for (int index = count - 1; index >= 0; index--)
        {
            int target = index;
            result[write++] = Evaluate(target, mode00, custom, degreeTilt, rotDir, name => mod(target, name), playfieldWidth);
        }
        return result;
    }

    /// <summary>按渲染前景优先顺序（小索引在前）逆投影命中检测逻辑坐标。</summary>
    public static int? Pick(int count, bool mode00, bool custom, bool degreeTilt, double rotDir,
        Func<int, string, double> mod, Vector2 logical, int? onlyProxy = null)
    {
        if (!float.IsFinite(logical.X) || !float.IsFinite(logical.Y)
            || logical.X < 0 || logical.X >= 320 || logical.Y < 0 || logical.Y >= 180)
            return null;
        for (int p = 0; p < count; p++)
        {
            if (onlyProxy is int only && p != only) continue;
            int target = p;
            var frame = Evaluate(target, mode00, custom, degreeTilt, rotDir, name => mod(target, name));
            if (!frame.Renderable || frame.Alpha <= 0 || !frame.Geometry.TryUnproject(logical, out var source)) continue;
            var track = frame.TrackCrop(frame.WaveX.Z, frame.WaveY.Z);
            if (track.Right <= track.Left || track.Bottom <= track.Top) continue;
            if (source.X < track.Left || source.X > track.Right || source.Y < track.Top || source.Y > track.Bottom) continue;
            double alpha = Math.Clamp(frame.RawAlpha, 0, 1) * frame.Mask.AlphaAt(source);
            if (double.IsFinite(alpha) && alpha > .001) return p;
        }
        return null;
    }
}

/// <summary>Shader 参数与采样器绑定。字符串键保留源 shader 的大小写。</summary>
public sealed record NativeShaderPass(string Shader, IReadOnlyDictionary<string, double[]> Uniforms,
    IReadOnlyDictionary<string, string> Samplers, IReadOnlyList<string> LinearSamplers,
    IReadOnlyList<string> ClampSamplers);

/// <summary>逻辑画布中的精灵。Stage、Depth 和 SortOrder 决定合成位置，ColorBgr 采用 GameMaker 颜色顺序。</summary>
public sealed record NativeSpriteCommand(string Sprite, Vector2 Position, Vector2 Scale,
    float Angle, float Alpha, int Frame, uint ColorBgr, string Stage, int Depth, int SortOrder, bool NotesOnly)
{
    /// <summary>Filter the sprite in its own UV space, then place/tint the result.
    /// A screen-space layer shader would write outside the transformed quad.</summary>
    public bool FilterSourceTexture { get; init; }
    public bool LinearSampling { get; init; }
    /// <summary>该精灵的局部滤镜。</summary>
    public NativeShaderPass? Effect { get; init; }
    /// <summary>按全屏尺寸伸缩图像。</summary>
    public bool StretchToScreen { get; init; }
    /// <summary>可选裁剪区域。</summary>
    public Vector4? Clip { get; init; }
    /// <summary>阶段内绘制序号。</summary>
    public int DrawOrder { get; init; }
    /// <summary>单独执行滤镜时的目标尺寸，例如 N7 的 320×180 背景目标。</summary>
    public Vector2? EffectSurfaceSize { get; init; }
    /// <summary>在滤镜输出上应用 tint。</summary>
    public bool TintAfterShader { get; init; }
    /// <summary>局部特效先绘制到不透明黑底。</summary>
    public bool EffectOpaqueBlack { get; init; }
}

/// <summary>All sprites of one source color share a cleared, logical 320x180 XOR mask.</summary>
public sealed record NativeFireworkBatch(uint Rgb, IReadOnlyList<NativeSpriteCommand> Sprites);

/// <summary>独立房间层的深度、平铺方式、位移和可选滤镜。</summary>
public sealed record NativeRoomLayerFrame(string Name, string? Sprite, int Depth, Vector2 Offset,
    float Alpha, int Frame, uint ColorBgr, bool Stretch, bool TileHorizontal, bool TileVertical,
    bool FilterOnly, NativeShaderPass? Effect)
{
    public RoomFilterBand FilterBand {get;init;}
}

public enum RoomFilterBand { ByDepth, BackdropAfterJacket, AfterChecker }

public static class RoomFilterOrder
{
    public const double BeforeRailsPriority=-300;

    // 6222 scene_gameplay clears to opaque black at depth 1000. Nothing drawn
    // behind it survives. This visible interval precedes the CSM white backing.
    public static LayerRange GameplayBackgroundImages => LayerRange.FromDescendingDepth(801, 1000);

    /// <summary>Run image ranges and authored filters on their actual sides of the checker.
    /// The optional late jacket is part of the image-depth stream; it must not split the
    /// same image range twice or run after a filter that samples it.</summary>
    public static void DrawBackdrop<T>(IReadOnlyList<T> layers,Func<T,RoomFilterBand> band,Func<T,int> depth,
        Action<T> filter,Action<double,double> images,Action foreground,Action checker,Action? lateJacket=null,
        Action? blur698=null,Action? earlyJacket=null,bool gameplayBackground=false)
    {
        // The host already drew GameplayBackgroundImages before the depth-801 backing.
        double cursor=gameplayBackground ? GameplayBackgroundImages.Maximum : double.NegativeInfinity;
        const double beforeChecker=-301;
        void Insert(ref Action? draw, double priority, double limit)
        {
            if(draw==null || priority>=limit) return;
            images(cursor,priority);
            draw();
            draw=null;
            cursor=priority;
        }
        void InsertBefore(double limit)
        {
            Insert(ref earlyJacket,-700,limit);
            Insert(ref blur698,-698,limit);
            Insert(ref lateJacket,-490,limit);
        }
        foreach(var layer in layers.Where(l=>band(l)==RoomFilterBand.BackdropAfterJacket).OrderByDescending(depth))
        {
            double priority=Math.Min(beforeChecker,-(double)depth(layer));
            InsertBefore(priority);
            images(cursor,priority);filter(layer);cursor=priority;
        }
        InsertBefore(beforeChecker);
        foreground();
        images(cursor,beforeChecker);
        checker();
        images(beforeChecker,BeforeRailsPriority);
        foreach(var layer in layers)
            if(band(layer)==RoomFilterBand.AfterChecker) filter(layer);
    }

    public static RoomFilterBand Band(string name,int depth) => depth<0 ? RoomFilterBand.ByDepth : name switch
    {
        "Effect_1" or "glow" => RoomFilterBand.BackdropAfterJacket,
        "FX_zoom" => RoomFilterBand.AfterChecker,
        _ => RoomFilterBand.ByDepth
    };
}

/// <summary>变换后的自定义图片帧。File 由宿主资源提供者解析。</summary>
public sealed record NativeCustomImage(string File, int Width, int Height, int Frames, int Frame,
    Matrix3x2 Matrix, uint Rgb, float Alpha, double Priority)
{
    public bool MaskStage { get; init; }
    public SurfaceBlend Blend { get; init; } = SurfaceBlend.Alpha;
}

/// <summary>纯色矩形命令，支持局部变换。</summary>
public sealed record NativeRectCommand(Vector4 Rect, uint ColorBgr, float Alpha, string Stage)
{
    /// <summary>阶段内绘制序号。</summary>
    public int DrawOrder { get; init; }
    /// <summary>附加的局部二维变换。</summary>
    public Matrix3x2? Transform { get; init; }
}

/// <summary>在指定阶段按给定线宽和混合模式连接两个逻辑点。</summary>
public sealed record NativeLineCommand(Vector2 Start, Vector2 End, float Width, uint ColorBgr,
    float Alpha, string Stage, string Blend = "alpha")
{
    /// <summary>阶段内绘制序号。</summary>
    public int DrawOrder { get; init; }
}

/// <summary>文本实例及其布局参数，字体名由宿主解析。</summary>
public sealed record NativeTextCommand(string Text, float X, float Y, string Font, float Scale,
    uint ColorBgr, float Alpha, int Align, string Stage)
{
    /// <summary>换行宽度。</summary>
    public float WrapWidth { get; init; }
    /// <summary>Use draw_text_ext word wrapping instead of the original story TextDrawer.</summary>
    public bool WordWrap { get; init; }
    /// <summary>相邻文本行的间距。</summary>
    public float LineHeight { get; init; } = 10;
    /// <summary>阶段内绘制序号。</summary>
    public int DrawOrder { get; init; }
    /// <summary>局部二维变换。</summary>
    public Matrix3x2? Transform { get; init; }
    /// <summary>文字垂直渐变的底色。</summary>
    public uint? BottomColorBgr { get; init; }
    /// <summary>请求宿主绘制文字描边。</summary>
    public bool Outline { get; init; }
    /// <summary>请求描边时使用的 GameMaker BGR 颜色。</summary>
    public uint OutlineColorBgr { get; init; }
}

/// <summary>以变换矩阵合成指定源 Surface，不转移纹理或 GPU 资源所有权。</summary>
public sealed record NativeSurfaceCommand(string Source, Matrix3x2 Transform, Vector4 SourceRect,
    float Alpha, string Stage)
{
    /// <summary>阶段内绘制序号。</summary>
    public int DrawOrder { get; init; }
}

/// <summary>持久棋盘瓦片图层状态。</summary>
public sealed record NativeCheckerFrame(string Sprite, int Generation, float Alpha, uint ColorBgr, int Mode);

/// <summary>按时间点切换的音符皮肤名与定时撞块隐藏标记。</summary>
public sealed record NativeSkinFrame(string Name, bool HideTimingBumpers)
{
    public bool IsLegacy200 => Name == "legacy200";
    public string Chip => Name switch
    {
        "legacy200" => "sp_lg_chip",
        "stargazers" => "sp_note_chip_stargazers",
        "stopmotion" => "sp_note_chip_stopmotion",
        "extendnova" => "sp_note_chip_extendnova",
        _ => "sp_note_chip_normal"
    };
    public string HoldStart => Name is "stargazers" or "stopmotion" ? "sp_note_hold_start_" + Name : Chip;
    public string HoldBody => Name is "stargazers" or "stopmotion" or "extendnova" ? "sp_note_hold_" + Name : "sp_note_hold_normal";
    public string HoldEnd => Name is "stargazers" or "stopmotion" ? "sp_note_hold_end_" + Name : Chip;
    public string Mine => Name == "legacy200"
        ? "sp_lg_chip_mine"
        : Name is "stargazers" or "stopmotion" ? "sp_empty" : "sp_note_chip_mine_normal";
    public string Bumper => Name == "legacy200"
        ? "sp_lg_bumper"
        : Name is "stargazers" or "stopmotion" or "extendnova" ? "sp_note_bumper_" + Name : "sp_note_bumper_normal";
    public string TimingBumper => HideTimingBumpers || Name == "stopmotion"
        ? "sp_empty"
        : Name == "legacy200"
            ? "sp_lg_bumper_timing"
            : Name == "stargazers" ? "sp_note_bumper_timing_stargazers" : "sp_note_bumper_timing_normal";
    public string BumperMine => Name == "legacy200"
        ? "sp_lg_bumper_mine"
        : Name is "stargazers" or "stopmotion" ? "sp_empty" : "sp_note_bumper_mine_normal";
}

/// <summary>局部换肤混合系数与启用标志。</summary>
public sealed record NativeSkinBlendFrame(double Alpha, bool Active, bool Direct);

/// <summary>公共步进/演出信号与回调事件；时间与时长以毫秒计。</summary>
public sealed record NativeEffectEvent(string Name, double TimeMs, double DurationMs, double From, double Value, int EaseId, int SourceOrder)
{
    // Do not use the VSB mod ordinal as a PRNG stream position. Non-callback mods do not spawn instances.
    public int? EmissionIndex {get;init;}
    public int VisualSeed => EmissionIndex ?? SourceOrder;
}

/// <summary>剧情触发的音效事件。</summary>
public sealed record NativeAudioCue(double TimeMs, string Path, float Gain);

/// <summary>剧情触发的音频淡入淡出事件。</summary>
public sealed record NativeMusicFade(double TimeMs, double DurationMs, float From, float To);

/// <summary>谱面或剧情触发的歌曲时间跳转。</summary>
public sealed record NativeSongSeek(double TimeMs, double TargetMs, double FadeInMs);

/// <summary>侧边爆发粒子事件。</summary>
public sealed record NativeParticleBurst(long Id, double TimeMs, int Left, int Right, float Speed)
{
    // A chart event keeps its original random seed. Live-only impulses still have a unique Id for consumption.
    public int? SourceOrder {get;init;}
}

/// <summary>交互式插段音频控制命令。</summary>
public sealed record NativeInterludeAudioCommand(int Id, string Kind, string? Path, float Gain, bool Loop, double PresentationMs)
{
    public string Channel { get; init; } = "bgm";
    public double DurationMs { get; init; }
    public double? From { get; init; }
    public double To { get; init; }
}

/// <summary>当前交互式插段的外部只读状态。</summary>
public sealed record NativeInterludeFrame(string Trigger, int Step, bool HoldSong, bool WaitingForConfirm, double PresentationMs,
    IReadOnlyList<NativeInterludeAudioCommand> AudioCommands)
{
    public int InstanceId { get; init; }
    public double SongTimeMs { get; init; }
    public bool MaximizeApplication { get; init; }
}

/// <summary>一帧的合成管线策略标志，由定义文件与当前状态共同求值。</summary>
public sealed record NativeRenderPolicy
{
    public bool ApplyMask { get; init; }
    public bool RoomFxProfileResolved { get; init; }
    public string? SceneComposite { get; init; }
    public bool CompositeAfterGui { get; init; }
    public string CompositeSource { get; init; } = "final";
    public RenderPipeline.ProxyBoundary ProxyBoundary { get; init; }
    public bool NativeApplicationProxy => ProxyBoundary == RenderPipeline.ProxyBoundary.AfterRoom;
    public bool ProxyFieldOnly => ProxyBoundary == RenderPipeline.ProxyBoundary.Field;
    public bool AmbientParticles { get; init; } = true;
    public bool DisableJacketMultiply { get; init; }
    public bool HudBeforePost { get; init; }
    // Fixed means outside the proxy, not exempt from cc.mod_uialpha.
    public bool FadeFixedHudWithUiAlpha { get; init; } = true;
    public bool FadeFeedbackWithUiAlpha { get; init; }
    public (string Callback, double DurationMs)? FeedbackFadeEnd { get; init; }
    public bool UseCommonPostProcessing { get; init; } = true;
    public bool UseNativeColorControls { get; init; }
    public bool UseCommonWhiteFlash { get; init; } = true;
    public bool ClearProxyFooter { get; init; } = true;
    public bool ApplicationProxyUsesUnfilteredSource { get; init; }
    public bool PostAfterApplicationProxy { get; init; }
    public bool BurstAfterJacket { get; init; }
    public bool UseRecolorTint { get; init; }
    public bool ReplaceJudgmentOverlay { get; init; }
}
