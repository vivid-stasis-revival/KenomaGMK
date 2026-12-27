using KenomaGMK.Core;
using KenomaGMK.Graphics.Scene;
using KenomaGMK.Runtime.Definitions;
using KenomaGMK.Runtime.Particles;
using KenomaGMK.Runtime.Timeline;

namespace KenomaGMK.Runtime.Behaviors;

/// <summary>通用场景阶段，由定义组合绘制能力，无需按对象名分派。</summary>
public enum GimmickComponentStage
{
    /// <summary>生成遮罩前。</summary>
    BeforeMask,
    /// <summary>房间背景绘制后。</summary>
    AfterRoom,
    /// <summary>绘制曲绘前。</summary>
    BeforeJacket,
    /// <summary>后方粒子层。</summary>
    BackParticles,
    /// <summary>前方粒子层。</summary>
    FrontParticles,
    /// <summary>绘制曲绘后。</summary>
    AfterJacket,
    /// <summary>中间斩击层。</summary>
    NeutralSlashes,
    /// <summary>绘制游戏区域前。</summary>
    BeforePlayfield,
    /// <summary>后处理开始前。</summary>
    BeforePost,
    /// <summary>早期 GUI 阶段。</summary>
    EarlyGui,
    /// <summary>常规 GUI 阶段。</summary>
    Gui,
    /// <summary>结尾 GUI 阶段。</summary>
    EndingGui,
    /// <summary>最上方遮盖层。</summary>
    Cover
}

public readonly record struct NativeCheckerSample(bool[] Pixels, int Revision, double Alpha);

public interface INativeParticleSink
{
    void Checker(NativeCheckerSample checker);
    void Draw(SceneFrame frame, string stage, bool invert = false);
}

/// <summary>Shared absolute-time emitter. Full-frame and staged renderers consume the same
/// particle geometry; the staged path also separates slash and dust passes around the jacket.</summary>
public sealed class NativeParticlePasses
{
    readonly GimmickTimeline timeline;
    readonly bool particlesEnabled;
    readonly GimmickBehaviorDefinition? jacket;
    readonly NativeEffectEvent[] events;
    public MaskedStarFieldState? MaskedStars { get; }
    public DirectionalDustTimeline? InverseDust { get; }
    public LayeredParticlesState? Dust { get; }

    public static NativeParticlePasses? Create(GimmickTimeline timeline, Chart chart, double duration, bool particlesEnabled = true) =>
        timeline.Native is { } native && (native.HasBehavior("jacket-particles") || native.HasBehavior("masked-starfield"))
            ? new(timeline, chart, duration, particlesEnabled) : null;

    NativeParticlePasses(GimmickTimeline timeline, Chart chart, double duration, bool particlesEnabled)
    {
        this.timeline = timeline;
        this.particlesEnabled = particlesEnabled;
        jacket = timeline.Native!.Behavior("jacket-particles");
        if (jacket != null) Dust = new(timeline);
        // A callback's emission index seeds slash geometry, independently of parser source order.
        events = jacket == null ? [] : timeline.Callbacks
            .Where(c => c.Name is "plaudite_slash_saturday" or "plaudite_slash_dawn" or "plaudite_slash_neutral" or "plaudite_ending_event")
            .Select(c => NativeOfflineBehaviorEmitter.ToEffectEvent(c) with { EmissionIndex = c.Index }).ToArray();
        if (timeline.Native.HasBehavior("masked-starfield"))
        {
            MaskedStars = new(timeline, chart, duration);
            InverseDust = new(timeline, chart, duration);
        }
    }

    static double Tick(double t) => Math.Floor(Math.Max(0, t) * 60 + 1e-8) / 60;

    public NativeCheckerSample? CheckerAt(double t)
    {
        double tick = Tick(t);
        if (MaskedStars?.CheckerAt(tick) is not { } checker) return null;
        double alpha = timeline.Get("lasthours_checker_alpha", tick);
        return alpha > 0 ? new(checker.Pixels, checker.Revision, alpha) : null;
    }

    internal void AppendMask(double t, List<NativeSpriteCommand> sprites, List<NativeLineCommand> lines, ref int order)
    {
        NativeOfflineBehaviorEmitter.EmitCenterRects(MaskedStars!, timeline.Native!.Data, Tick(t), sprites, ref order);
        NativeOfflineBehaviorEmitter.EmitMaskedStarFieldMaskObjects(MaskedStars!, t, sprites, lines);
        NativeOfflineBehaviorEmitter.EmitMaskedStarFieldLateDust(InverseDust!, t, sprites);
    }

    internal void AppendJacket(double t, bool particles, List<NativeSpriteCommand> sprites,
        List<NativeRectCommand> rects, List<NativeLineCommand> lines) =>
        NativeOfflineBehaviorEmitter.EmitLayeredParticles(Dust!, jacket, timeline, events, t,
            particles, particles, true, true, sprites, rects, lines);

    readonly List<NativeSpriteCommand> sprites = [];
    readonly List<NativeLineCommand> lines = [];
    readonly List<NativeRectCommand> rects = [];
    static readonly IReadOnlyDictionary<string, double> Empty = new Dictionary<string, double>();
    SceneFrame? frame, slashes, particles;

    void Sample(double t)
    {
        if (frame?.TimeMs == t * 1000) return;
        sprites.Clear();
        lines.Clear();
        rects.Clear();
        int order = 0;
        if (MaskedStars != null) AppendMask(t, sprites, lines, ref order);
        if (Dust != null) AppendJacket(t, particlesEnabled, sprites, rects, lines);
        frame = new(t * 1000, timeline.Bpm.Beat(t), false, false, [], Empty, sprites, [])
            { Lines = lines, Rectangles = rects };
        if (Dust == null) return;
        // Scene retains ending rectangles; only the interleaved Background and AfterJacket
        // passes are partitioned into lines (slashes) and sprites (dust).
        slashes = frame with { Sprites = [], Rectangles = [] };
        particles = frame with { Lines = [], Rectangles = [] };
    }

    public void Draw<T>(GimmickComponentStage stage, double t, ref T sink) where T : INativeParticleSink
    {
        if (stage == GimmickComponentStage.BeforeMask && MaskedStars != null)
        {
            Sample(t);
            if (CheckerAt(t) is { } checker) sink.Checker(checker);
            sink.Draw(frame!, GimmickStages.BehindMask);
            sink.Draw(frame!, GimmickStages.SceneInvert, true);
        }
        if (Dust == null) return;
        Sample(t);
        switch (stage)
        {
            case GimmickComponentStage.BeforeJacket: sink.Draw(slashes!, GimmickStages.Background); break;
            case GimmickComponentStage.BackParticles: sink.Draw(particles!, GimmickStages.Background); break;
            case GimmickComponentStage.FrontParticles: sink.Draw(particles!, GimmickStages.AfterJacket); break;
            case GimmickComponentStage.NeutralSlashes: sink.Draw(slashes!, GimmickStages.AfterJacket); break;
            case GimmickComponentStage.BeforePost: sink.Draw(frame!, GimmickStages.Scene); break;
            case GimmickComponentStage.EndingGui:
                sink.Draw(frame!, GimmickStages.Gui);
                sink.Draw(frame!, GimmickStages.Cover);
                break;
        }
    }

    public void DrawMask<T>(double t, ref T sink) where T : INativeParticleSink
    {
        if (MaskedStars == null) return;
        Sample(t);
        sink.Draw(frame!, GimmickStages.Mask);
        sink.Draw(frame!, GimmickStages.MaskInvert, true);
    }
}
