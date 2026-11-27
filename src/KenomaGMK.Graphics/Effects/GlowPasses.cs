using System;
using System.Numerics;

namespace KenomaGMK.Graphics;

/// <summary>按原版顺序提供逐遍 blur 半径及按 8 位量化的合成强度。T 保留调用端原有 float 或 double 精度。</summary>
public struct GlowPasses<T> where T : IFloatingPointIeee754<T>
{
    private readonly T multiplier;
    /// <summary>当前 pass 的带符号采样半径，单位为源纹理像素。</summary>
    public T Radius { get; private set; }
    /// <summary>合成着色器使用的强度。</summary>
    public T Tint { get; }

    /// <summary>quality 为遍数，调用者在创建前处理零强度直通路径。超出宿主配置限制的遍数由宿主拒绝。</summary>
    public GlowPasses(T radius, int quality, T intensity)
    {
        if (quality < 1 || radius < T.Zero || !T.IsFinite(radius)) throw new ArgumentOutOfRangeException();
        Radius = multiplier = T.Pow(radius, T.One / T.CreateChecked(quality));
        T scale = T.CreateChecked(255);
        Tint = T.Floor(T.Clamp(intensity, T.Zero, T.One) * scale) / scale;
    }

    /// <summary>切换到下一遍，翻转采样方向。</summary>
    public void Advance() => Radius *= -multiplier;
}
