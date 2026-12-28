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

/// <summary>实时游玩帧的跨帧 Application Feedback 执行策略。</summary>
public enum RealtimeFeedbackAction : byte
{
    /// <summary>当前帧未启用跨帧 Application Feedback：清空历史状态，单次从黑底绘制当前 Proxy。</summary>
    Bypass = 0,
    /// <summary>游戏暂停且已有已提交历史：直接复用已提交历史纹理，不再次执行 HOM 缩放旋转以免暂停期间无限累积。</summary>
    ReuseCommitted = 1,
    /// <summary>高于 60 FPS 的子帧：基于上一已提交 60 Hz 历史表面绘制最新实时 Proxy 与一次 Feedback，但不推进已提交历史。</summary>
    OverlayPreviousHistory = 2,
    /// <summary>进入新的 60 Hz 逻辑 tick，且此前无有效历史或当前 hom &lt;= 0：从黑底绘制并提交为最新历史。</summary>
    AdvanceFromBlack = 3,
    /// <summary>进入新的 60 Hz 逻辑 tick，且延续上一有效历史：从上一已提交历史恢复、绘制当前帧与 Feedback 并提交为最新历史。</summary>
    AdvanceFromHistory = 4,
    /// <summary>高于 60 FPS 的子帧且当前已提交 tick 起始自黑底（如首个活动 tick 或 hom&lt;=0 后）：从黑底绘制最新实时 Proxy 与一次 Feedback，但不覆盖已提交的 60 Hz 历史表面。</summary>
    OverlayFromBlack = 5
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

/// <summary>The caller maps elapsed and room clocks onto its route and owns all GPU surfaces.</summary>
public interface IGlowHistoryHost
{
    void ResetGlow();
    void ThrowIfCancellationRequested();
    double PresentationAt(double localSeconds, double roomSeconds);
    double SampleAlpha(double presentationTime);
    void RenderPrior(double presentationTime, double roomSeconds);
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

    object? glowOwner;
    int glowContext;
    double lastGlowSeconds = double.NaN;

    // Snap the sample grid before subtraction so an exact event at 1s is not sampled at .999999999.
    static double Earlier(double seconds, long ticks)
    {
        double grid = seconds * TicksPerSecond;
        if (Math.Abs(grid - Math.Round(grid)) < 1e-7) grid = Math.Round(grid);
        return (grid - ticks) / TicksPerSecond;
    }

    /// <summary>Replay only missing glow samples, oldest first, starting at the last opaque
    /// overwrite. The caller renders the destination separately at the exact presentation time.
    /// This history is independent of HOM ticks and remains valid across authored song jumps.</summary>
    public void ReplayGlow<T>(object session, int context, bool enabled, double time,
        double roomSeconds, double elapsed, ref T host) where T : struct, IGlowHistoryHost
    {
        if (!enabled || !double.IsFinite(roomSeconds))
        {
            glowOwner = null;
            return;
        }
        double delta = roomSeconds - lastGlowSeconds;
        bool reset = !ReferenceEquals(glowOwner, session) || context != glowContext ||
            !double.IsFinite(delta) || delta < -1e-8;
        // Cancellation or a failed host draw must not mark partial history as reusable.
        glowOwner = null;
        if (reset) host.ResetGlow();
        if (host.SampleAlpha(time) is > 0 and < 1 && (reset || delta > 1 / TicksPerSecond + 1e-8))
        {
            long steps = 0;
            double available = reset ? roomSeconds : Math.Min(roomSeconds, delta - .5 / TicksPerSecond);
            while (Earlier(available, steps + 1) >= 0)
            {
                host.ThrowIfCancellationRequested();
                ++steps;
                double t = host.PresentationAt(Earlier(elapsed, steps), Earlier(roomSeconds, steps));
                if (host.SampleAlpha(t) is <= 0 or >= 1) break;
            }
            for (long i = steps; i > 0; --i)
            {
                host.ThrowIfCancellationRequested();
                double room = Earlier(roomSeconds, i);
                host.RenderPrior(host.PresentationAt(Earlier(elapsed, i), room), room);
            }
        }
        glowOwner = session;
        glowContext = context;
        lastGlowSeconds = roomSeconds;
    }

    readonly int interactiveBudget;
    readonly int checkpointInterval;
    readonly int maxCheckpoints;
    readonly List<long> checkpoints;

    object? owner;
    long lastTick = -1;
    bool hasHistory;
    bool hasPreviousHistory;
    double lastRealtimeSeconds = double.NegativeInfinity;
    long lastSeekGeneration = -1;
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
    public long StepFirstTick { get; private set; } = -1;
    public int StepCount { get; private set; }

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
        glowOwner = null;
        owner = null;
        hasHistory = false;
        hasPreviousHistory = false;
        lastTick = -1;
        lastRealtimeSeconds = double.NegativeInfinity;
        lastSeekGeneration = -1;
        StepFirstTick = -1;
        StepCount = 0;
    }

    /// <summary>
    /// 为实时游玩宿主规划当前渲染帧的 60 Hz Application Feedback 动作：
    /// 统一处理会话/跳转失效、暂停冻结、高于 60 FPS 的子帧非破坏叠加、低于 60 FPS 的有界多 tick 追赶、
    /// 小于 1 tick 的音频时钟微回退容忍以及中间/当前 tick 的零 HOM 截断。
    /// </summary>
    public RealtimeFeedbackAction PlanRealtimeStep(
        RenderPipeline.ProxyBoundary boundary,
        object? sessionOwner,
        long seekGeneration,
        double timeSeconds,
        double hom,
        bool paused,
        double backwardJitterToleranceSeconds = 1.0 / TicksPerSecond,
        Func<long, double>? sampleHomAtTick = null)
    {
        if (!UsesApplicationFeedback(boundary) || !double.IsFinite(timeSeconds))
        {
            owner = null;
            hasHistory = false;
            hasPreviousHistory = false;
            lastTick = -1;
            lastRealtimeSeconds = double.NegativeInfinity;
            StepFirstTick = -1;
            StepCount = 0;
            return RealtimeFeedbackAction.Bypass;
        }

        bool backwardJump = double.IsFinite(lastRealtimeSeconds)
            && timeSeconds < lastRealtimeSeconds - Math.Max(0, backwardJitterToleranceSeconds);
        if (!ReferenceEquals(owner, sessionOwner) || seekGeneration != lastSeekGeneration || backwardJump)
        {
            owner = sessionOwner;
            lastSeekGeneration = seekGeneration;
            hasHistory = false;
            hasPreviousHistory = false;
            lastTick = -1;
            lastRealtimeSeconds = timeSeconds;
        }
        else if (timeSeconds > lastRealtimeSeconds)
        {
            lastRealtimeSeconds = timeSeconds;
        }

        if (timeSeconds < 0)
        {
            hasHistory = false;
            hasPreviousHistory = false;
            lastTick = -1;
            StepFirstTick = -1;
            StepCount = 0;
            return RealtimeFeedbackAction.AdvanceFromBlack;
        }

        long target = TickAt(timeSeconds);
        if (hasHistory && target < lastTick)
            target = lastTick;

        if (paused && hasHistory && target == lastTick)
        {
            StepFirstTick = target;
            StepCount = 0;
            return RealtimeFeedbackAction.ReuseCommitted;
        }

        if (hasHistory && target == lastTick)
        {
            StepFirstTick = target;
            StepCount = 0;
            return hasPreviousHistory && double.IsFinite(hom) && hom > 0
                ? RealtimeFeedbackAction.OverlayPreviousHistory
                : RealtimeFeedbackAction.OverlayFromBlack;
        }

        if (!double.IsFinite(hom) || hom <= 0)
        {
            lastTick = target;
            hasPreviousHistory = false;
            hasHistory = true;
            StepFirstTick = target;
            StepCount = 1;
            return RealtimeFeedbackAction.AdvanceFromBlack;
        }

        if (!hasHistory)
        {
            hasPreviousHistory = false;
            hasHistory = true;
            lastTick = target;
            StepFirstTick = target;
            StepCount = 1;
            return RealtimeFeedbackAction.AdvanceFromBlack;
        }

        long first = Math.Max(lastTick + 1, target - interactiveBudget + 1);
        bool restore = true;
        if (sampleHomAtTick != null)
        {
            for (long tick = target - 1; tick >= first; tick--)
            {
                double tickHom = sampleHomAtTick(tick);
                if (!double.IsFinite(tickHom) || tickHom <= 0)
                {
                    first = tick + 1;
                    restore = false;
                    break;
                }
            }
        }

        hasPreviousHistory = restore;
        hasHistory = true;
        lastTick = target;
        StepFirstTick = first;
        StepCount = (int)(target - first + 1);
        return restore ? RealtimeFeedbackAction.AdvanceFromHistory : RealtimeFeedbackAction.AdvanceFromBlack;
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
        ref THost host,
        bool feedbackEnabled = true)
        where THost : struct, INativeFeedbackHost
    {
        // A proxy is not necessarily temporal. Without HOM neither snap the
        // presentation time to 60 Hz nor reuse a different subframe's pixels.
        if (!feedbackEnabled || !UsesApplicationFeedback(boundary) || time < 0 || !double.IsFinite(time))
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
