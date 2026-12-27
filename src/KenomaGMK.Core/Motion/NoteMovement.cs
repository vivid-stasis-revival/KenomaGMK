// 实现谱面滚动、律动和逐轨偏移共用的音符运动公式。

namespace KenomaGMK.Core;

/// <summary>
/// 常规自制协议的音符运动公式。distance 是距判定时刻的毫秒数；不能把音频校准延迟混入演出时钟。
/// </summary>
// Custom Gimmicks v1.12.7 的 csmNoteMods，音符与图片时间偏移共用这套公式。
public static class NoteMovement
{
    /// <summary>原版滚动倍率：scrollspeed × scrollindN × velocity。velocity 不做额外缩放。</summary>
    /// <param name="scrollSpeed">全局流速。</param>
    /// <param name="laneScroll">轨道流速乘数。</param>
    /// <param name="velocity">velocity 轨道值。</param>
    /// <returns>完整的滚动速度乘数。</returns>
    public static double ScrollMultiplier(double scrollSpeed, double laneScroll, double velocity) => scrollSpeed * laneScroll * velocity;

    /// <summary>保守估计未来音符的可见截止时间，单位为毫秒。越过 boost 过渡后，纵坐标由线性项和有界的 wave、boost 项组成。</summary>
    /// <param name="alignment">判定对齐偏移。</param>
    /// <param name="yOffset">纵向偏移轨道值。</param>
    /// <param name="driven">driven 轨道值。</param>
    /// <param name="beatsPerSecond">每秒拍数。</param>
    /// <param name="scroll">综合滚动倍率。</param>
    /// <param name="wave">波形强度。</param>
    /// <param name="boostTime">加速过渡时间。</param>
    /// <param name="boostDistance">加速位移。</param>
    /// <param name="custom">是否应用 Custom boost 规则。</param>
    /// <returns>保守可见性截止距离，单位为毫秒；无法取有限界时为正无穷。</returns>
    public static double FutureDistance(double alignment, double yOffset, double driven, double beatsPerSecond,
        double scroll, double wave, double boostTime, double boostDistance, bool custom)
    {
        if (scroll == 0) return double.PositiveInfinity;
        double center = alignment + 144 + yOffset * .1 * scroll - driven * beatsPerSecond * 22 * scroll;
        double radius = Math.Abs(wave * .2) + Math.Abs(boostDistance);
        double distance = (scroll > 0 ? center + 25 + radius : 205 - center + radius) / (.1 * Math.Abs(scroll));
        // Custom boost 在 bt 之前按三次曲线计算，此后其幅值以 bd 的绝对值为界。
        distance = Math.Max(distance, custom ? Math.Max(0, boostTime + yOffset) : 0);
        return double.IsFinite(distance) ? distance + 1e-6 : double.PositiveInfinity;
    }

    /// <summary>已求值参数版横向偏移；渲染热路径按 lane 缓存 mod 后调用，避免逐 Note 重复查时间轴。</summary>
    /// <param name="beatAtTime">当前歌曲拍数。</param>
    /// <param name="distance">距判定时刻的毫秒数。</param>
    /// <param name="xOffset">已求值的横向偏移。</param>
    /// <param name="beatMotion">beat 轨道的运动强度。</param>
    /// <returns>逻辑空间中的横向偏移。</returns>
    public static double XFromValues(double beatAtTime, double distance, double xOffset, double beatMotion)
    {
        if (beatMotion == 0 && double.IsFinite(beatAtTime) && double.IsFinite(distance)) return xOffset;
        double beat = (beatAtTime + .3) % 2, f = beat % 1, amount = 0;
        if (f < .3)
        {
            amount = Math.Pow(f / .3, 2);
        }
        else if (f < .7)
        {
            amount = 1 - Math.Pow((f - .3) / .4, 2);
        }
        return xOffset + beatMotion / 100 * 11 * amount * (beat < 1 ? 1 : -1) * Math.Sin(distance / 60 + Math.PI / 2);
    }

    /// <summary>
    /// vivid/stasis 6.2.2.2 NoteModsY 的公共滚动项。velocity 不是额外位移，而是与 scrollspeed / scrollind
    /// 一起乘在完整滚动项上；把这部分集中在这里，避免普通谱面与 Custom 预览再次各自演化出一套速度语义。
    /// boost 的 Custom 扩展规则仍由各调用方保留。
    /// </summary>
    /// <param name="distance">距判定时刻的毫秒数。</param>
    /// <param name="yOffset">纵向偏移轨道值。</param>
    /// <param name="driven">driven 轨道值。</param>
    /// <param name="beatsPerSecond">每秒拍数。</param>
    /// <param name="scroll">综合滚动倍率。</param>
    /// <param name="wave">波形强度。</param>
    /// <returns>按公共滚动项得到的逻辑纵坐标。</returns>
    public static double YFromScroll(double distance, double yOffset, double driven, double beatsPerSecond, double scroll, double wave)
    {
        return 144 - (((distance - yOffset) * .1) + driven * beatsPerSecond * 22) * scroll
            - (wave == 0 && double.IsFinite(distance) ? 0 : wave * .2 * Math.Sin(distance * .006578947368421052));
    }

    /// <summary>Custom 的 boost 在阈值前使用三次曲线；时间差与阈值均为毫秒。</summary>
    public static double CustomBoost(double distance, double boostTime, double boostDistance)
        => boostDistance == 0 ? 0 : -boostDistance + (distance < boostTime && boostTime > 0
            ? boostDistance * Math.Pow((boostTime - distance) / boostTime, 3) : 0);

    /// <summary>Base/native 音符的 boost 公式；时间差与阈值均为毫秒。</summary>
    public static double BaseBoost(double distance, double boostTime, double boostDistance)
        => boostTime == 0 ? -boostDistance : -boostDistance
            + boostDistance * Math.Pow(Math.Clamp((boostTime - distance) / boostTime, 0, 1), 3);

    /// <summary>由轨道求值委托直接采样横向位移；避免宿主再包一层 NoteMotion 包装。</summary>
    public static double X(Func<string, double, double> track, IBeatClock bpm, double time, int lane, double distance) =>
        XFromValues(bpm.Beat(time), distance, track("xoffset", time) + track("xoffsetind" + lane, time), track("beat", time));

    /// <summary>由轨道求值委托直接采样纵坐标并叠加全局/分轨 boost。</summary>
    public static double Y(Func<string, double, double> track, IBeatClock bpm, double time, int lane, double distance)
    {
        double scroll = ScrollMultiplier(track("scrollspeed", time), track("scrollind" + lane, time), track("velocity", time));
        double y = YFromScroll(distance, track("yoffset", time) + track("yoffsetind" + lane, time), track("driven", time),
            bpm.BpmAtBeat(bpm.Beat(time)) / 60, scroll, track("wave", time));
        double boostDistance = track("boost_distance", time);
        if (boostDistance != 0)
        {
            y += CustomBoost(distance, track("boost_time", time) + track("boost_timeind" + lane, time),
                boostDistance + track("boost_distanceind" + lane, time));
        }
        return y;
    }

    /// <summary>计算 driven 移动后的判定目标纵坐标。</summary>
    public static double TargetY(double driven, double beatsPerSecond, double scroll) =>
        144 - driven * beatsPerSecond * scroll * 22;

    /// <summary>按综合滚动倍率判断是否向下滚动。</summary>
    public static bool IsDownscroll(double scroll) => scroll >= 0;

    /// <summary>按已求值的轨道参数直接采样音符位置，统一 NVS 实时游玩与前景对话掉落计算。</summary>
    public static (double X, double Y) CustomPosition(
        double distanceMs, double beatAtTime, double lanePosition,
        double scroll, double yOffset, double driven, double beatsPerSecond, double wave,
        double boostTime, double boostDistance, double xOffset, double beatMotion)
    {
        double exact = distanceMs - yOffset;
        double y = YFromScroll(exact, 0, driven, beatsPerSecond, scroll, wave)
            + CustomBoost(exact, boostTime, boostDistance);
        double x = beatMotion != 0
            ? XFromValues(beatAtTime, distanceMs, lanePosition + xOffset, beatMotion)
            : lanePosition + xOffset;
        return (x, y);
    }
}
