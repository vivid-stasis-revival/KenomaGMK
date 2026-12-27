#nullable enable
using System;
using System.Collections.Generic;
using System.Numerics;

namespace KenomaGMK.Graphics.Scene;

public static partial class RenderPipeline
{
    // o_csm_proxy_compositor is at depth -3000. Its input is the complete
    // application surface, including foreground VSP sprites, not a transparent field.
    public const double CustomProxyPriority = 3000;

    public readonly record struct ApplicationProxyPlan(bool Draw74, bool MatchAlpha, double RemainingPriority)
    {
        // Without an object shader, Draw_74 presents pixelated_topscreen over opaque black.
        public bool ResolveOverBlack(bool objectShader) => MatchAlpha && (!Draw74 || !objectShader);
    }

    public static ApplicationProxyPlan PlanApplicationProxy(bool custom, ProxyBoundary boundary)
    {
        bool match = UsesCustomSurfaceProxy(custom, boundary);
        return new(boundary == ProxyBoundary.Draw74, match, match && boundary == ProxyBoundary.BeforeRoom
            ? CustomProxyPriority : PlayfieldLayerBands.BeforeHudMaxPriority);
    }
    public static bool UsesCustomSurfaceProxy(bool custom, ProxyBoundary boundary) =>
        custom && boundary is ProxyBoundary.BeforeRoom or ProxyBoundary.Draw74;

    /// <summary>XYXY in the logical field; black draws accumulate alpha without sampling a side strip.</summary>
    public readonly record struct ProxyUnderlay(Vector4 Rect, float Alpha, bool Black);

    /// <summary>32 字节标准 Proxy 顶点数据（逻辑位置、归一化源 UV、RGBA 乘色）。</summary>
    public readonly record struct ProxyVertex(Vector2 Position, Vector2 TexCoord, Vector4 Color);

    /// <summary>单次 Proxy 或底衬四边形绘制的统一描述，覆盖平面仿射与齐次 W 透视两条路径。</summary>
    public readonly record struct ProxyQuadDraw(
        Vector4 SourceRect,
        Vector4 Color,
        bool Projective,
        Matrix3x2 Affine,
        Matrix4x4 Projection,
        Vector4 WaveX,
        Vector4 WaveY,
        Vector4 MaskStart,
        Vector4 MaskFade,
        bool SolidBlack = false);

    public static int ScheduleProxyUnderlay(Span<ProxyUnderlay> draws, double hom, double uiAlpha,
        bool darkenHistory, bool drawExterior, bool maskFooter, int playfieldWidth = 92)
    {
        int n = 0;
        float exterior = (float)(1 - hom);
        if (darkenHistory) draws[n++] = new(new(0, 0, 320, 180), exterior, true);
        if (drawExterior)
        {
            float leftStripRight = playfieldWidth == 92 ? 81f : Math.Max(0, 160 - playfieldWidth / 2 - 33);
            float rightStripLeft = playfieldWidth == 92 ? 239f : Math.Min(320, 160 + playfieldWidth / 2 + 33);
            if (leftStripRight > 0f) draws[n++] = new(new(0, 0, leftStripRight, 180), exterior, false);
            if (rightStripLeft < 320f) draws[n++] = new(new(rightStripLeft, 0, 320, 180), exterior, false);
            if (rightStripLeft > leftStripRight) draws[n++] = new(new(leftStripRight, 165, rightStripLeft, 180), exterior, false);
            if (maskFooter) draws[n++] = new(new(0, 165, 320, 180), (float)Math.Clamp(1 - uiAlpha, 0, 1), true);
        }
        return n;
    }

    /// <summary>
    /// 仅为低于 60 FPS 跳过的中间 60 Hz tick 生成历史衰减底衬（全幅黑底衰减 <c>1 - hom</c> 与可选外侧边条，不含任何赛道音符 Proxy），
    /// 供宿主在中间 tick 上衰减并执行 <c>Other_20</c> 变换而绝不重复叠加当前帧赛道音符。
    /// </summary>
    public static int ScheduleProxyHistoryDecayUnderlay(
        Span<ProxyUnderlay> draws,
        double hom,
        double uiAlpha = 1.0,
        bool drawExterior = true,
        bool maskFooter = false,
        int playfieldWidth = 92) =>
        ScheduleProxyUnderlay(draws, hom, uiAlpha, darkenHistory: true, drawExterior: drawExterior, maskFooter: maskFooter, playfieldWidth: playfieldWidth);

    /// <summary>将底衬与已求值 Proxy 列表统一编译为绘制序列。支持透明轨道反预乘、反向源裁剪、单 Proxy 检视及齐次透视。</summary>
    public static void CompileProxyPass(
        List<ProxyQuadDraw> destination,
        bool applyProxies,
        IReadOnlyList<ProxyEffectFrame> proxies,
        double hom,
        double uiAlpha,
        double beat,
        bool fieldOnly,
        bool clearFooter,
        bool drawExterior = true,
        int? onlyProxy = null,
        bool? darkenHistory = null,
        int playfieldWidth = 92)
    {
        destination.Clear();
        float unpremultiply = fieldOnly ? 1f : 0f;
        Vector4 neutralWaveX = new(.2f, 10f, 0f, (float)beat);
        Vector4 neutralWaveY = new(.2f, 10f, 0f, unpremultiply);

        if (!applyProxies)
        {
            destination.Add(new(
                new(0, 0, 320, 180),
                Vector4.One,
                false,
                Matrix3x2.Identity,
                Matrix4x4.Identity,
                neutralWaveX,
                neutralWaveY,
                Vector4.Zero,
                Vector4.Zero));
            return;
        }

        Span<ProxyUnderlay> underlays = stackalloc ProxyUnderlay[5];
        int count = ScheduleProxyUnderlay(underlays, hom, uiAlpha,
            darkenHistory: darkenHistory ?? !fieldOnly,
            drawExterior: drawExterior,
            maskFooter: clearFooter,
            playfieldWidth: playfieldWidth);
        for (int i = 0; i < count; i++)
        {
            var layer = underlays[i];
            if (layer.Alpha <= .001f || layer.Rect.Z == layer.Rect.X || layer.Rect.W == layer.Rect.Y) continue;
            Vector4 color = layer.Black ? new(0, 0, 0, layer.Alpha) : new(1, 1, 1, layer.Alpha);
            destination.Add(new(
                layer.Rect,
                color,
                false,
                Matrix3x2.Identity,
                Matrix4x4.Identity,
                neutralWaveX,
                layer.Black ? new(.2f, 10f, 0f, 0f) : neutralWaveY,
                Vector4.Zero,
                Vector4.Zero,
                SolidBlack: layer.Black));
        }

        for (int i = 0; i < proxies.Count; i++)
        {
            var proxy = proxies[i];
            if (onlyProxy is int only && proxy.Index != only) continue;
            var r = proxy.SourceRect;
            if (!proxy.Renderable || proxy.Alpha <= .001f || r.X == r.Z || r.Y == r.W) continue;
            destination.Add(new(
                r,
                new(1, 1, 1, proxy.Alpha),
                proxy.Projective,
                proxy.Transform,
                proxy.Projection,
                new(proxy.WaveX, (float)beat),
                new(proxy.WaveY, unpremultiply),
                proxy.MaskStart,
                proxy.MaskFade));
        }
    }

    /// <summary>
    /// 编译低于 60 FPS 时中间跳过 tick 的纯历史衰减通道（仅输出 <c>1 - hom</c> 衰减底衬与可选外侧边条，零赛道 Proxy 四边形）。
    /// </summary>
    public static void CompileProxyHistoryDecayPass(
        List<ProxyQuadDraw> destination,
        double hom,
        double beat,
        double uiAlpha = 1.0,
        bool clearFooter = false,
        bool drawExterior = true,
        int playfieldWidth = 92) =>
        CompileProxyPass(
            destination,
            applyProxies: true,
            Array.Empty<ProxyEffectFrame>(),
            hom,
            uiAlpha,
            beat,
            fieldOnly: false,
            clearFooter: clearFooter,
            drawExterior: drawExterior,
            onlyProxy: null,
            darkenHistory: true,
            playfieldWidth: playfieldWidth);

    /// <summary>生成单个 ProxyQuadDraw 的六个三角形顶点。透视模式保留未变换源坐标交由顶点着色器输出齐次 W。</summary>
    public static void EmitProxyQuadVertices(in ProxyQuadDraw draw, Span<ProxyVertex> vertices)
    {
        if (vertices.Length < 6) throw new ArgumentException("Proxy quad requires six vertices.", nameof(vertices));
        var r = draw.SourceRect;
        Vector2 tl = new(r.X, r.Y), tr = new(r.Z, r.Y), bl = new(r.X, r.W), br = new(r.Z, r.W);
        bool projective = draw.Projective;
        Matrix3x2 affine = draw.Affine;
        Vector4 color = draw.Color;

        ProxyVertex V(Vector2 p) => new(
            projective ? p : Vector2.Transform(p, affine),
            new(p.X / 320f, p.Y / 180f),
            color);

        var vTl = V(tl);
        var vTr = V(tr);
        var vBl = V(bl);
        var vBr = V(br);
        vertices[0] = vTl;
        vertices[1] = vTr;
        vertices[2] = vBl;
        vertices[3] = vBl;
        vertices[4] = vTr;
        vertices[5] = vBr;
    }

    public readonly record struct FeedbackDraw(float AngleDegrees, float Opacity)
    {
        public const float Scale = 1.03f;
        public Vector4 Bounds => new(-4.8f, -2.7f, 329.6f, 185.4f);
        public Matrix3x2 Transform => Matrix3x2.CreateTranslation(-160, -90) *
            Matrix3x2.CreateScale(Scale) * Matrix3x2.CreateRotation(AngleDegrees * MathF.PI / 180) *
            Matrix3x2.CreateTranslation(160, 90);
    }

    /// <summary>判断给定 Proxy 边界是否需要跨帧 Application Proxy 与 Feedback 历史表面。</summary>
    public static bool UsesApplicationProxy(ProxyBoundary boundary) =>
        boundary is ProxyBoundary.BeforeRoom or ProxyBoundary.AfterRoom or ProxyBoundary.Draw74;

    /// <summary>无堆分配求值 Other_20 反馈绘制参数；hom &lt;= 0 时返回 false。</summary>
    public static bool TryComputeProxyFeedback(double hom, double beat, out FeedbackDraw draw)
    {
        if (hom <= 0)
        {
            draw = default;
            return false;
        }
        draw = new((float)(-2 * Math.Sin(beat * Math.PI / 16)), (float)(hom * .96));
        return true;
    }

    /// <summary>Other_20 captures the current, already-composited proxy image (not the previous
    /// frame) before scaling it back over itself. Storage may retain the result in place.</summary>
    public static void ExecuteProxyFeedback<T>(double hom, double beat, Func<T> capture, Action<T, FeedbackDraw> blend)
    {
        if (!TryComputeProxyFeedback(hom, beat, out var draw)) return;
        T image = capture();
        blend(image, draw);
    }
}
