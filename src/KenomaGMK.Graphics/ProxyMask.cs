#nullable enable
using System;
using System.Numerics;

namespace KenomaGMK.Graphics;

/// <summary>遮罩使用整块 320×180 画布的归一化 UV，独立于有方向的 Proxy 源裁剪框。</summary>
/// <param name="Left">左侧裁剪比例。</param>
/// <param name="Right">右侧裁剪比例。</param>
/// <param name="Top">上侧裁剪比例。</param>
/// <param name="Bottom">下侧裁剪比例。</param>
/// <param name="FadeLeft">左边缘淡化宽度。</param>
/// <param name="FadeRight">右边缘淡化宽度。</param>
/// <param name="FadeTop">上边缘淡化宽度。</param>
/// <param name="FadeBottom">下边缘淡化宽度。</param>
public readonly record struct ProxyMask(float Left, float Right, float Top, float Bottom,
    float FadeLeft, float FadeRight, float FadeTop, float FadeBottom)
{
    /// <summary>按 proxy.frag 约定的（上、下、左、右）四通道顺序打包起始边界。</summary>
    public Vector4 MaskStart => new(Top, Bottom, Left, Right);

    /// <summary>按 proxy.frag 约定的（上、下、左、右）四通道顺序打包淡化宽度。</summary>
    public Vector4 MaskFade => new(FadeTop, FadeBottom, FadeLeft, FadeRight);

    /// <summary>从已求值轨道回调采样指定 Proxy 的四边遮罩与淡化。</summary>
    public static ProxyMask Sample(Func<string, double> mod)
    {
        float M(string name) => (float)mod(name);
        return new(M("shcl"), M("shcr"), M("shct"), M("shcb"), M("shfl"), M("shfr"), M("shft"), M("shfb"));
    }

    /// <summary>从 proxy.frag 的（上、下、左、右）向量恢复结构化遮罩。</summary>
    public static ProxyMask FromVectors(Vector4 maskStart, Vector4 maskFade) =>
        new(maskStart.Z, maskStart.W, maskStart.X, maskStart.Y, maskFade.Z, maskFade.W, maskFade.X, maskFade.Y);

    /// <summary>按完整 320×180 场地中的源点到四条裁剪边的距离计算遮罩不透明度。</summary>
    public float AlphaAt(Vector2 source)
    {
        static float Ramp(float distance, float fade) => Math.Clamp(distance / Math.Max(fade, .0001f), 0, 1);
        return Ramp(source.X / 320 - Left, FadeLeft) * Ramp(1 - Right - source.X / 320, FadeRight) *
            Ramp(source.Y / 180 - Top, FadeTop) * Ramp(1 - Bottom - source.Y / 180, FadeBottom);
    }
}
