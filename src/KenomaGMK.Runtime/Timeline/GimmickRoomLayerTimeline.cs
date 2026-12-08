using System.Runtime.CompilerServices;
using KenomaGMK.Runtime.Definitions;

namespace KenomaGMK.Runtime.Timeline;

/// <summary>房间背景从 mod 时间轴采样透明度，并按歌曲绝对时间计算位置，使拖动和高刷新率绘制得到相同的运动轨迹。</summary>
public static class GimmickRoomLayerTimeline
{
    static readonly ConditionalWeakTable<GimmickTimeline, Dictionary<string, List<double>>> animationFrames = new();

    /// <summary>在固定 60 Hz 网格上积分帧率轨道，变速或倒拖时保持累计动画位置。</summary>
    public static double IntegratedFrames(GimmickTimeline timeline, string mod, double time)
    {
        if (!double.IsFinite(time) || time <= 0) return 0;
        time = Math.Min(time, 3600);
        var cache = animationFrames.GetOrCreateValue(timeline);
        lock (cache)
        {
            if (!cache.TryGetValue(mod, out var frames)) cache[mod] = frames = [0];
            int tick = (int)Math.Floor(time * 60);
            while (frames.Count <= tick)
            {
                int i = frames.Count - 1;
                double speed = timeline.Get(mod, (i + .5) / 60);
                frames.Add(frames[^1] + (double.IsFinite(speed) ? speed / 60 : 0));
            }
            double remainder = time - tick / 60.0;
            double value = timeline.Get(mod, tick / 60.0 + remainder / 2);
            return frames[tick] + (double.IsFinite(value) ? value * remainder : 0);
        }
    }

    /// <summary>先判断图层可见性，再将轨道、绑定与基础不透明度相乘并限制在 0 至 1。</summary>
    public static double Alpha(GimmickRoomLayer layer, GimmickTimeline timeline, double time)
    {
        if (layer.VisibleMod is { } visibleMod)
        {
            double visible = timeline.Get(visibleMod, time);
            if (!double.IsFinite(visible) || visible < .5) return 0;
        }
        else if (!layer.Visible) return 0;
        double mod = layer.AlphaMod == null ? 1 : timeline.Get(layer.AlphaMod, time);
        if (layer.Bindings.TryGetValue("alpha", out var binding)) mod *= timeline.EvaluateScalar(binding, time);
        if (!double.IsFinite(mod) || !double.IsFinite(layer.Alpha)) return 0;
        return Math.Clamp(mod * layer.Alpha, 0, 1);
    }

    public static double X(GimmickRoomLayer layer, double time) =>
        layer.OffsetX + Math.Max(0, time) * layer.ScrollX;

    public static double Y(GimmickRoomLayer layer, double time) =>
        layer.OffsetY + Math.Max(0, time) * layer.ScrollY;

    public static double X(GimmickRoomLayer layer, GimmickTimeline timeline, double time) =>
        layer.Bindings.TryGetValue("x", out var binding) ? timeline.EvaluateScalar(binding, time) : X(layer, time);

    public static double Y(GimmickRoomLayer layer, GimmickTimeline timeline, double time) =>
        layer.Bindings.TryGetValue("y", out var binding) ? timeline.EvaluateScalar(binding, time) : Y(layer, time);

    public static int Frame(GimmickRoomLayer layer, GimmickTimeline timeline, double time, int count)
    {
        double frame = layer.Bindings.TryGetValue("frame", out var binding) ? timeline.EvaluateScalar(binding, time)
            : layer.FrameMod is { } mod ? timeline.Get(mod, time)
            : layer.FrameSpeedMod is { } speedMod ? IntegratedFrames(timeline, speedMod, time)
            : Math.Max(0, time) * layer.FramesPerSecond;
        return count <= 0 || !double.IsFinite(frame) ? 0 : (int)((Math.Floor(frame) % count + count) % count);
    }

    /// <summary>将坐标绕回一个铺设周期内，尺寸非正或坐标非有限时返回 0。</summary>
    public static double Wrap(double position, double size)
    {
        if (size <= 0 || !double.IsFinite(position)) return 0;
        double value = position % size;
        return value < 0 ? value + size : value;
    }
}
