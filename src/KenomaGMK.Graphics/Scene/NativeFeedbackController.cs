#nullable enable
using System;
using System.Collections.Generic;

namespace KenomaGMK.Graphics.Scene;

/// <summary>进入本帧 Proxy 表面前，历史缓冲的初始化动作。</summary>
public enum FeedbackSurfaceAction : byte
{
    ClearBlack = 0,
    RestoreHistory = 1
}

/// <summary>
/// 宿主 GPU 目标与取消令牌的零分配回调接收端；由 <see cref="NativeFeedbackController"/> 驱动，
/// 共享引擎不直接持有或操作任何宿主 GPU 纹理/目标。
/// </summary>
public interface INativeFeedbackHost
{
    double SampleHom(long tick);
    void ThrowIfCancellationRequested();
    void ClearHistoryAndCheckpoints();
    void RestoreCheckpoint(long tick);
    void RenderTick(long tick, double timeSeconds);
    void RenderBypass(double timeSeconds);
    bool CanSaveCheckpoint { get; }
    void SaveCheckpoint(long tick);
    void EvictCheckpoint(long tick);
}

/// <summary>
/// 跨帧 Native Feedback（Hall of Mirrors）状态机与回放规划器。
/// 统一管理 60 Hz tick 量化、上下文失效复位、交互拖动有界回放、精确回放/零 HOM 截断、
/// 检查点调度与淘汰，以及历史表面的清除/恢复决策。
/// </summary>
public sealed class NativeFeedbackController
{
    public const int DefaultInteractiveFrameBudget = 4;
    public const int DefaultCheckpointInterval = 300;
    public const int DefaultMaxCheckpoints = 24;
    public const double TicksPerSecond = 60.0;

    readonly int interactiveBudget;
    readonly int checkpointInterval;
    readonly int maxCheckpoints;
    readonly List<long> checkpoints;

    object? owner;
    long lastTick = -1;
    bool hasHistory;
    int contextKey;
    bool interactive;

    public NativeFeedbackController(
        int interactiveBudget = DefaultInteractiveFrameBudget,
        int checkpointInterval = DefaultCheckpointInterval,
        int maxCheckpoints = DefaultMaxCheckpoints)
    {
        if (interactiveBudget <= 0) throw new ArgumentOutOfRangeException(nameof(interactiveBudget));
        if (checkpointInterval <= 0) throw new ArgumentOutOfRangeException(nameof(checkpointInterval));
        if (maxCheckpoints < 0) throw new ArgumentOutOfRangeException(nameof(maxCheckpoints));
        this.interactiveBudget = interactiveBudget;
        this.checkpointInterval = checkpointInterval;
        this.maxCheckpoints = maxCheckpoints;
        checkpoints = new List<long>(Math.Min(maxCheckpoints + 1, 64));
    }

    public bool HasHistory => hasHistory;
    public long LastTick => lastTick;
    public int CheckpointCount => checkpoints.Count;

    /// <summary>判断给定 Proxy 边界是否启用跨帧 Native Feedback。</summary>
    public static bool UsesApplicationFeedback(RenderPipeline.ProxyBoundary boundary) =>
        RenderPipeline.UsesApplicationProxy(boundary);

    /// <summary>将呈现秒数按 60 Hz 量化为逻辑 tick（带 +1e-8 防止二进制浮点整数倍回退 1 tick）。</summary>
    public static long TickAt(double time) => (long)Math.Floor(time * TicksPerSecond + 1e-8);

    interface IHomSampler
    {
        double SampleHom(long tick);
    }

    readonly struct DelegateHomSampler(Func<long, double> hom) : IHomSampler
    {
        public double SampleHom(long tick) => hom(tick);
    }

    readonly struct HostHomSampler<THost>(THost host) : IHomSampler
        where THost : struct, INativeFeedbackHost
    {
        public double SampleHom(long tick) => host.SampleHom(tick);
    }

    static (long PreviousTick, bool KeepHistory) PlanInteractiveCore<TSampler>(
        long target,
        long previousTick,
        bool keepHistory,
        int budget,
        ref TSampler sampler)
        where TSampler : struct, IHomSampler
    {
        long first = Math.Max(0, target - budget + 1);
        if (!keepHistory || target < previousTick || previousTick < first - 1)
        {
            previousTick = first - 1;
            keepHistory = false;
        }
        for (long tick = target; tick > previousTick; tick--)
        {
            if (sampler.SampleHom(tick) == 0)
                return (tick - 1, false);
        }
        return (previousTick, keepHistory);
    }

    /// <summary>
    /// 交互拖动时的有界回放规划：大幅跳转或倒拖仅重建末尾连续一小段；
    /// 窗口内任意 hom == 0 的 tick 都会截断更早历史并从该复位帧开始。
    /// </summary>
    public static (long PreviousTick, bool KeepHistory) PlanInteractiveFeedback(
        long target,
        long previousTick,
        bool keepHistory,
        Func<long, double> hom,
        int budget = DefaultInteractiveFrameBudget)
    {
        var sampler = new DelegateHomSampler(hom);
        return PlanInteractiveCore(target, previousTick, keepHistory, budget, ref sampler);
    }

    /// <summary>判断当前渲染 tick 进入 Proxy 表面时应恢复历史画面还是清空为黑色。</summary>
    public FeedbackSurfaceAction BeginProxySurface() =>
        hasHistory ? FeedbackSurfaceAction.RestoreHistory : FeedbackSurfaceAction.ClearBlack;

    /// <summary>清空跨帧逻辑状态与检查点记录（宿主应同步释放检查点 GPU 目标）。</summary>
    public void Reset()
    {
        checkpoints.Clear();
        owner = null;
        hasHistory = false;
        lastTick = -1;
    }

    /// <summary>
    /// 规划并驱动单次渲染请求的跨帧 Feedback 操作序列：
    /// 包括旁路直通、上下文失效清除、同 tick 缓存命中、交互/精确回放以及检查点保存与淘汰。
    /// </summary>
    public void Render<THost>(
        RenderPipeline.ProxyBoundary boundary,
        object? sessionOwner,
        double time,
        int visualContextKey,
        bool interactiveMode,
        ref THost host)
        where THost : struct, INativeFeedbackHost
    {
        if (!UsesApplicationFeedback(boundary) || time < 0 || !double.IsFinite(time))
        {
            owner = null;
            hasHistory = false;
            host.RenderBypass(time);
            return;
        }

        if (!ReferenceEquals(owner, sessionOwner) || contextKey != visualContextKey || interactive != interactiveMode)
        {
            host.ClearHistoryAndCheckpoints();
            checkpoints.Clear();
            hasHistory = false;
            lastTick = -1;
            owner = sessionOwner;
            contextKey = visualContextKey;
            interactive = interactiveMode;
        }

        long target = TickAt(time);
        if (hasHistory && target == lastTick)
            return;

        if (interactiveMode)
        {
            var sampler = new HostHomSampler<THost>(host);
            (lastTick, hasHistory) = PlanInteractiveCore(target, lastTick, hasHistory, interactiveBudget, ref sampler);
        }
        else if (!hasHistory || target < lastTick)
        {
            long start = target;
            while (start > 0 && host.SampleHom(start) != 0)
            {
                host.ThrowIfCancellationRequested();
                start--;
            }
            long? checkpoint = FindLatestCheckpoint(start, target);
            hasHistory = false;
            if (checkpoint is long cpTick)
            {
                host.RestoreCheckpoint(cpTick);
                lastTick = cpTick;
                hasHistory = true;
            }
            else
            {
                lastTick = start - 1;
            }
        }

        if (!interactiveMode && host.SampleHom(target) == 0)
        {
            lastTick = target - 1;
            hasHistory = false;
        }

        for (long tick = lastTick + 1; tick <= target; tick++)
        {
            host.RenderTick(tick, tick / TicksPerSecond);
            lastTick = tick;
            hasHistory = true;
            if (!interactiveMode && maxCheckpoints > 0 && tick % checkpointInterval == 0 && host.CanSaveCheckpoint && !HasCheckpoint(tick))
            {
                host.SaveCheckpoint(tick);
                InsertCheckpoint(tick);
                while (checkpoints.Count > maxCheckpoints)
                {
                    long oldest = checkpoints[0];
                    checkpoints.RemoveAt(0);
                    host.EvictCheckpoint(oldest);
                }
            }
        }
    }

    long? FindLatestCheckpoint(long minInclusive, long maxExclusive)
    {
        long? result = null;
        for (int i = checkpoints.Count - 1; i >= 0; i--)
        {
            long cp = checkpoints[i];
            if (cp < minInclusive) break;
            if (cp < maxExclusive)
            {
                result = cp;
                break;
            }
        }
        return result;
    }

    bool HasCheckpoint(long tick) => checkpoints.BinarySearch(tick) >= 0;

    void InsertCheckpoint(long tick)
    {
        int index = checkpoints.BinarySearch(tick);
        if (index < 0) checkpoints.Insert(~index, tick);
    }
}
