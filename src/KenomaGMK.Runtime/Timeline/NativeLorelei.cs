using KenomaGMK.Core;
using KenomaGMK.Runtime.Definitions;
using KenomaGMK.Runtime.Particles;

namespace KenomaGMK.Runtime.Timeline;

/// <summary>Distorted Fate 与 First Breath 共用的原版回调约定。</summary>
public static class NativeLorelei
{
    /// <summary>Lorelei 重着色使用的原版颜色表。</summary>
    public static readonly uint[] Palette = [14418175, 255, 65462, 16776960, 27391, 55551, 16749568];

    /// <summary>按持续秒数计算 First Breath 的 repeat 次数，取最近偶数舍入。</summary>
    public static int FirstBreathCount(double durationSeconds) => (int)Math.Clamp(
        Math.Round(1 + durationSeconds * 100, MidpointRounding.ToEven), 0, int.MaxValue);

    /// <summary>将事件来源顺序确定性地映射到原版调色板。</summary>
    public static uint Recolor(int eventOrder) => Palette[Math.Min(Palette.Length - 1,
        (int)(ParticleMotion.Hash(unchecked((uint)eventOrder * 65537 + 8171)) * Palette.Length))];

    internal static bool TryAdd(GimmickDefinition? native, ModEvent e, double start, double duration,
        ref double loreleiColor, List<CustomTimeline.LoreleiSlash> slashes, ref double end)
    {
        if (native?.HasBehavior("palette-slash") == true)
        {
            if (e.Name == "lr_slash_color") loreleiColor = Recolor(e.Order);
            else slashes.Add(new(start, 1, loreleiColor, e.Order));
        }
        else if (native?.HasBehavior("duration-slash") == true)
        {
            int count = FirstBreathCount(duration);
            if (count > 0)
            {
                slashes.Add(new(start, count, 255, unchecked(e.Order * 2)));
                if (e.Name == "lr_slash_color")
                    slashes.Add(new(start, count, 0, unchecked(e.Order * 2 + 1)));
            }
        }
        else return false;
        end = Math.Max(end, start + 1);
        return true;
    }
}
