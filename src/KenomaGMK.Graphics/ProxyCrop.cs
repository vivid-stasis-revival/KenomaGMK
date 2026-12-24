using System;

namespace KenomaGMK.Graphics;

/// <summary>320×180 场地中的有方向源边界。左右端点可反向。</summary>
/// <param name="Left">横向采样起点，单位为像素。</param>
/// <param name="Top">纵向采样起点，单位为像素。</param>
/// <param name="Right">横向采样终点，单位为像素。</param>
/// <param name="Bottom">纵向采样终点，单位为像素。</param>
public readonly record struct ProxyCrop(float Left, float Top, float Right, float Bottom)
{
    /// <summary>按 Proxy 模式和已求值轨道计算源边界，无副作用。</summary>
    /// <param name="mode00">旧版 00 模式忽略自定义裁剪轨道。</param>
    /// <param name="waveAmplitude">shxa 横向波动振幅，单位为逻辑像素。</param>
    /// <param name="top">prct 轨道值，作用于下边界。</param>
    /// <param name="bottom">prcb 轨道值，作用于上边界。</param>
    /// <param name="left">prcl 轨道值。</param>
    /// <param name="right">prcr 轨道值。</param>
    /// <param name="playfieldWidth">逻辑赛道宽度（原版默认 92，Direct Touch 宽赛道如 240）。</param>
    public static ProxyCrop Sample(bool mode00, double waveAmplitude, double top, double bottom, double left, double right,
        int playfieldWidth = 92)
    {
        float defaultLeft = (playfieldWidth == 92 ? 113 : Math.Max(0, 160 - playfieldWidth / 2 - 1)) - (float)waveAmplitude;
        float defaultRight = (playfieldWidth == 92 ? 208 : Math.Min(320, 160 + playfieldWidth / 2 + 2)) + (float)waveAmplitude;
        var crop = new ProxyCrop(defaultLeft, 0, defaultRight, 165);
        if (mode00) return crop;
        if (!IsDefault(top, .08) || bottom != 0)
            crop = crop with { Top = (float)(180 * bottom - 1), Bottom = (float)(180 - Math.Ceiling(180 * top)) };
        if (!IsDefault(left, .35) || !IsDefault(right, .35))
            crop = crop with { Left = (float)left, Right = (float)right };
        return crop;
    }

    // 序列化前后两种精度都是合法哨兵，相邻的自定义值仍应生效。
    private static bool IsDefault(double value, double sentinel) =>
        value == sentinel || value == (double)(float)sentinel;
}
