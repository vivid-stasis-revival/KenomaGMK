using System.Runtime.CompilerServices;
using KenomaGMK.Core;
using KenomaGMK.Graphics.Scene;
using KenomaGMK.Runtime.Timeline;

namespace KenomaGMK.Runtime.Skins;

/// <summary>重建原版 lane_sprites 的锁存行为，包括 last_drawn_alpha 缓存与未在零值时复位的分支。</summary>
public class PartialSkinBlendState
{
    /// <summary>单步实时推进原版锁存状态（与预烘焙构造函数共用的量化公式）；状态发生变化时返回 true。</summary>
    public static bool StepNativeLatch(double value, ref int cachedAlpha, ref NativeSkinBlendFrame current)
    {
        if (!double.IsFinite(value) || value <= 0) return false;
        if (value >= 1)
        {
            if (current.Direct) return false;
            current = new(1, true, true);
            return true;
        }
        int quantized = (int)Math.Round(value * 255, MidpointRounding.ToEven);
        if (quantized == cachedAlpha) return false;
        cachedAlpha = quantized;
        current = new(value, true, false);
        return true;
    }

    /// <summary>单步推进 Custom Gimmick 的局部换肤锁存（包含基础皮肤切换触发的重新烘焙判定）。</summary>
    public static bool StepCustomLatch(double value, int skin, ref int cachedAlpha, ref int lastSkin, ref NativeSkinBlendFrame current)
    {
        double clamped = double.IsFinite(value) ? Math.Clamp(value, 0, 1) : 0;
        int mark = (int)Math.Round(clamped * 255, MidpointRounding.ToEven);
        if (mark == cachedAlpha && skin == lastSkin) return false;
        lastSkin = skin;
        cachedAlpha = mark;
        current = new(clamped, mark > 0, mark >= 255);
        return true;
    }
    /// <summary>一次皮肤混合状态变化。</summary>
    /// <param name="Time">变化生效的歌曲秒数。</param>
    /// <param name="Alpha">叠加皮肤的不透明度。</param>
    /// <param name="Active">是否启用叠加。</param>
    /// <param name="Direct">是否直接使用完整叠加皮肤。</param>
    public readonly record struct State(double Time, double Alpha, bool Active, bool Direct);
    readonly List<State> states = [new(double.MinValue, 0, false, false)];

    /// <summary>沿时间轴按固定 tick 重建轨道皮肤的混合状态变化。</summary>
    /// <param name="end">采样终点，单位为秒。最多采样 3600 秒。</param>
    /// <param name="custom">启用 Custom Gimmick 的独立换肤锁存语义。</param>
    /// <param name="changes">按时间升序排列的换肤事件（秒）。</param>
    /// <param name="overlay">按秒读取 chorus_greenleft_overlay 的值。</param>
    public PartialSkinBlendState(double end, bool custom, IEnumerable<double> changes, Func<double,double> overlay)
        : this(end, custom, changes, overlay, null) { }

    PartialSkinBlendState(double end, bool custom, IEnumerable<double> changes, Func<double,double> overlay,
        Func<double, int>? skinAt)
    {
        int cachedAlpha = 0, lastSkin = 0;
        State current = states[0];
        using var events = changes.GetEnumerator();
        bool hasChange = events.MoveNext();
        for (int tick = 0; tick <= Math.Ceiling(Math.Min(3600, end) * 60); tick++)
        {
            double time = tick / 60.0, value = overlay(time);
            if (custom)
            {
                // CGM invalidates its bake when the underlying sprite set changes,
                // even if the same quantized amount is still active.
                while (hasChange && events.Current <= time)
                {
                    hasChange = events.MoveNext();
                    cachedAlpha = -1;
                }
                int skin = skinAt?.Invoke(time) ?? 0;
                var nextCustom = new NativeSkinBlendFrame(current.Alpha, current.Active, current.Direct);
                if (StepCustomLatch(value, skin, ref cachedAlpha, ref lastSkin, ref nextCustom))
                    states.Add(current = new(time, nextCustom.Alpha, nextCustom.Active, nextCustom.Direct));
                continue;
            }
            var next = new NativeSkinBlendFrame(current.Alpha, current.Active, current.Direct);
            if (StepNativeLatch(value, ref cachedAlpha, ref next))
                states.Add(current = new(time, next.Alpha, next.Active, next.Direct));
        }
    }

    /// <summary>基于 GimmickTimeline 身份缓存的皮肤混合采样。</summary>
    static readonly ConditionalWeakTable<GimmickTimeline, PartialSkinBlendState> TimelineCache = new();

    public PartialSkinBlendState(GimmickTimeline timeline)
        : this(timeline.End, timeline.IsCustomGimmick, [],
            time => timeline.Get("chorus_greenleft_overlay", time),
            timeline.CustomSkinChangeEnabled ? timeline.CustomSkinAt : null) { }

    public static State At(GimmickTimeline timeline, double time) =>
        TimelineCache.GetValue(timeline, static key => new(key)).Sample(time);

    public static State EvaluateForTimeline(GimmickTimeline timeline, double time, bool legacyAvailable,
        out int baseSkin, out double legacyOverlay)
    {
        baseSkin = timeline.IsCustomGimmick ? Notes.NoteFrameEvaluator.ResolveCustomSkinIndex(timeline, time, legacyAvailable) : 0;
        legacyOverlay = baseSkin == CustomScope.Legacy200Skin ? timeline.Get("chorus_greenleft_overlay", time) : 0;
        return EvaluateForTimeline(timeline, time);
    }

    /// <summary>按当前对象的局部换肤支持条件（Custom 或 masked-starfield 行为）采样混合状态。</summary>
    public static State EvaluateForTimeline(GimmickTimeline timeline, double time) =>
        timeline.IsCustomGimmick || timeline.Native?.Data?.HasBehavior("masked-starfield") == true
            ? At(timeline, time)
            : default;

    public static bool OverridesHold(bool active, int lane) => active && lane is 0 or 1;

    public static bool UseLegacyBody(bool legacy, bool active, bool direct, int lane) =>
        legacy && !(direct && OverridesHold(active, lane));

    /// <summary>返回局部图集槽位；-1 沿用基础皮肤，-2 隐藏被覆盖的地雷。</summary>
    public static int NoteSlot(bool active, int type, int lane) => type switch
    {
        0 when OverridesHold(active, lane) => 0,
        6 when OverridesHold(active, lane) => -2,
        1 when OverridesTimingBumper(active, lane) => 2,
        7 when OverridesTimingBumper(active, lane) => -2,
        8 when OverridesTimingBumper(active, lane) => 3,
        _ => -1
    };

    /// <summary>左侧局部换肤激活时覆盖第 0 轨（L）的原生 Timing Bumper。</summary>
    public static bool OverridesTimingBumper(bool partialSkinActive, int lane) => partialSkinActive && lane == 0;

    /// <summary>查询当前时刻最后生效的皮肤状态。</summary>
    /// <param name="time">采样时刻，单位为秒。</param>
    /// <returns>最近一次已生效的混合状态。</returns>
    public State Sample(double time) => states[Math.Max(0, SortedSearch.UpperBound(states, time, x => x.Time) - 1)];
}
