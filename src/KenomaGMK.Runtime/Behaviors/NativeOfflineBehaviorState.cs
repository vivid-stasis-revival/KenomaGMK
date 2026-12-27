using System.Globalization;
using KenomaGMK.Core;
using KenomaGMK.Graphics;
using KenomaGMK.Graphics.Scene;
using KenomaGMK.Runtime.Definitions;
using KenomaGMK.Runtime.Particles;
using KenomaGMK.Runtime.Timeline;
using static KenomaGMK.Runtime.Behaviors.NativeBehaviorEmitter;

namespace KenomaGMK.Runtime.Behaviors;

/// <summary>Precomputed native state for one chart/timeline. Sampling is absolute:
/// seeks never step a second simulation or reuse particles from another scene.</summary>
public sealed class NativeOfflineBehaviorState
{
    public const string StoryBackdrop = "story-backdrop";
    static readonly string[] KeyboardLabels = ["D", "F", "J", "K"];
    readonly GimmickTimeline timeline;
    readonly GimmickBehaviorDefinition[] components;
    readonly GimmickBehaviorDefinition[] sceneBindings;
    public bool HasComponents => components.Length != 0;
    readonly bool stagedParticles;
    public NativeEffectEvent[] Events { get; }
    readonly Lazy<CustomStarTimeline?>? stars;
    public CustomStarTimeline? Stars => stars?.Value;
    readonly Lazy<NativeParticlePasses?>? particles;
    public NativeParticlePasses? Particles => particles?.Value;
    public LayeredParticlesState? Dust => Particles?.Dust;
    public SideStarFieldState? SideStars { get; }
    public MaskedStarFieldState? MaskedStars => Particles?.MaskedStars;
    public DirectionalDustTimeline? InverseDust => Particles?.InverseDust;
    public InputInstructionState? Instructions { get; }
    public SpriteDialogueState? Pictures { get; }
    public PriceDialogueState? Prices { get; }
    readonly Lazy<SpriteSelectionState?>? jacketSelection;
    public SpriteSelectionState? JacketSelection => jacketSelection?.Value;

    public NativeOfflineBehaviorState(GimmickTimeline timeline, Chart chart, double duration,
        bool customStarsEnabled = false,
        bool stagedParticles = false, bool particlesEnabled = true)
    {
        this.timeline = timeline;
        this.stagedParticles = stagedParticles;
        Events = NativeOfflineBehaviorEmitter.ToEffectEvents(timeline.Callbacks);
        var native = timeline.Native;
        var behaviors = native?.Data?.Behaviors;
        components = behaviors?.Where(static b => !NativeBehaviorDispatch.NeedsSceneBinding(b)).ToArray() ?? [];
        sceneBindings = behaviors?.Where(NativeBehaviorDispatch.NeedsSceneBinding).ToArray() ?? [];
        if (native?.HasBehavior("side-starfield") == true) SideStars = new(timeline, chart, duration);
        if (native?.HasBehavior("price-dialogue") == true) Prices = new(timeline, chart, native.Data!.DialogueTable.Count);
        if (native?.HasBehavior("sprite-dialogue") == true) Pictures = new(timeline);
        if (native?.HasBehavior("instruction-panel") == true) Instructions = new(timeline, duration);
        // A staged renderer may already own the expensive mask, star or jacket
        // simulation. Creating a component batch must not bake those streams twice.
        particles = new(() => NativeParticlePasses.Create(timeline, chart, duration, particlesEnabled));
        if (native?.Behavior("multiply-jacket") is { } jacket &&
            jacket.SpriteLists.TryGetValue("variants", out var variants))
            jacketSelection = new(() => new(timeline, jacket.Mod("frame"), variants.Length));
        if (native?.HasBehavior("lane-starfield") == true)
            stars = new(() => new(timeline, chart, duration, true, sourceStars: true));
        else if (timeline.IsCustomGimmick && customStarsEnabled)
            stars = new(() => new(timeline, chart, duration, true));
    }

    public uint CheckerTintBgr(double t) => timeline.Native?.HasBehavior("checker-tint") == true
        ? Color.HsvToBgr(timeline.Get("curcolor", t) / 255) : 0x0000ff;

    public static void EmitPriceDialogue(GimmickDefinition definition, PriceDialogueState state,
        GimmickTimeline timeline, double time, Func<string, double> mod, double offsetAndVisualMs,
        double noteAlignment, List<NativeSpriteCommand> sprites, List<NativeTextCommand> texts, ref int order)
    {
        var pose = PriceDialogueState.FallingPricePose(timeline, offsetAndVisualMs, noteAlignment, time);
        NativeBehaviorEmitter.EmitPriceDialogue(definition, mod, state.Fruits, state.Banana, state.BodyIndexAt(time),
            pose.Y, pose.Alpha, sprites, texts, ref order, bodyAbovePrices: true);
    }

    public enum Batch { All, Components, SceneBindings }

    /// <summary>Caller-owned scratch; keep one per seat or export worker. The frame
    /// remains valid until the next Evaluate on this same batch, including seeks.</summary>
    public sealed class ComponentBatch
    {
        readonly List<NativeSpriteCommand> sprites = [];
        public IReadOnlyList<NativeSpriteCommand> Sprites => sprites;

        static readonly HashSet<string> Stages = Enum.GetValues<GimmickComponentStage>()
            .Select(Effects.SceneComposition.ComponentPass).OfType<string>().ToHashSet(StringComparer.Ordinal);

        static void CheckStage(string stage, bool console)
        {
            if (Stages.Contains(stage) || console && stage is GimmickStages.BeforeNotes or StoryBackdrop) return;
            throw new NotSupportedException($"Native component emitted an unbound stage: {stage}");
        }
        readonly List<NativeTextCommand> texts = [];
        readonly List<NativeRectCommand> rects = [];
        readonly List<NativeLineCommand> lines = [];
        readonly List<NativeSurfaceCommand> surfaces = [];
        static readonly IReadOnlyDictionary<string, double> Empty = new Dictionary<string, double>();

        public SceneFrame Evaluate(NativeOfflineBehaviorState state, double time, Func<string,double> mod,
            double delay, double alignment, bool proxy, string device = "keyboard",
            IReadOnlyList<string>? labels = null, IReadOnlyList<int>? icons = null, bool tutorialCover = true)
        {
            sprites.Clear();
            texts.Clear();
            rects.Clear();
            lines.Clear();
            surfaces.Clear();
            double beat = state.timeline.Bpm.Beat(time);
            state.Append(time, beat, mod, delay, alignment, proxy, true, sprites, rects, lines,
                texts, surfaces, device, labels, icons, tutorialCover: tutorialCover, batch: Batch.Components);
            // Never silently discard a newly introduced command. Only a scene
            // pass can supply named render targets; the console has two extra sprite hooks.
            bool console = state.timeline.Native?.Data?.Console != null;
            foreach (var sprite in sprites) CheckStage(sprite.Stage, console);
            foreach (var text in texts) CheckStage(text.Stage, false);
            foreach (var rect in rects) CheckStage(rect.Stage, false);
            foreach (var line in lines) CheckStage(line.Stage, false);
            if (surfaces.Count != 0) throw new NotSupportedException("Surface commands require scene binding");
            return new SceneFrame(time * 1000, beat, false, false, [], Empty, sprites, [])
                { Rectangles = rects, Lines = lines, Text = texts, Surfaces = surfaces };
        }
    }

    /// <summary>Append in manifest order. The caller owns the command buffers, presentation
    /// inputs and mod sampler (which may include an interlude or a frozen note clock).</summary>
    public void Append(double t, double beat, Func<string, double> mod, double offsetAndVisualMs,
        double noteAlignment, bool transform, bool particlesEnabled, List<NativeSpriteCommand> sprites,
        List<NativeRectCommand> rects, List<NativeLineCommand> lines, List<NativeTextCommand> texts,
        List<NativeSurfaceCommand> surfaces, string inputDevice = "keyboard", IReadOnlyList<string>? inputLabels = null,
        IReadOnlyList<int>? inputIcons = null, float nativeFontLineHeight = 10, string? clockText = null, bool tutorialCover = true,
        Batch batch = Batch.All)
    {
        if (timeline.Native?.Data is not { } definition) return;
        int order = 0;
        if (batch != Batch.Components && definition.ParticleEmitter is { } emitter)
            EmitObjectParticles(emitter, timeline.ObjectParticles, t, sprites, ref order);
        IReadOnlyList<GimmickBehaviorDefinition> selected = batch switch
        {
            Batch.Components => components,
            Batch.SceneBindings => sceneBindings,
            Batch.All => definition.Behaviors,
            _ => throw new ArgumentOutOfRangeException(nameof(batch))
        };
        for (int i = 0; i < selected.Count; i++)
        {
            var behavior = selected[i];
            if (NativeBehaviorDispatch.AppendCommon(definition, behavior, mod, Events, t * 1000,
                sprites, rects, texts, ref order)) continue;
            switch (behavior.Type)
            {
                case "reset-animation":
                    ApplyResetAnimation(behavior, t, timeline.Bpm.Time(behavior.Number("resetBeat", 0)), sprites);
                    break;
                case "price-dialogue":
                    EmitPriceDialogue(definition, Prices!, timeline, t, mod, offsetAndVisualMs, noteAlignment,
                        sprites, texts, ref order);
                    break;
                case "sprite-dialogue":
                    var picture = Pictures!.PictureAt(t);
                    NativeOfflineBehaviorEmitter.EmitSpriteDialogueForeground(Pictures, definition, timeline, t, sprites);
                    if (picture.Visible) AddSprite(sprites, ref order, "sp_pictured_2_pics", 0, 0,
                        frame: picture.Frame, stage: GimmickStages.Background);
                    break;
                case "instruction-panel":
                    EmitInstructionPanel(Instructions!.BlipBirthAt(t), t, inputDevice, inputLabels ?? KeyboardLabels,
                        inputIcons ?? Array.Empty<int>(), !tutorialCover || t >= Instructions.CoverDestroyedAt,
                        sprites, rects, texts, ref order, GimmickStages.EarlyGui);
                    break;
                case "crt-console":
                    if (definition.Console == null) break;
                    EmitConsoleScene(definition, behavior, mod,
                        behavior.Flag("commands") ? OperationConsoleState.ActiveCommandIndices(timeline, t) : [],
                        Events, t * 1000, sprites, texts, ref order, GimmickStages.BeforePlayfield);
                    EmitConsoleHold(Events, t * 1000, mod, sprites, ref order);
                    EmitConsoleBackdrop(behavior, Events, t * 1000, sprites, ref order, StoryBackdrop);
                    break;
                case "desktop":
                    EmitDesktop(definition, beat, timeline.Difficulty, nativeFontLineHeight, mod,
                        clockText ?? DateTime.Now.ToString("HH:mm", CultureInfo.InvariantCulture),
                        sprites, rects, texts, surfaces, ref order);
                    break;
                case "palette-slash":
                case "duration-slash":
                    var births = timeline.LoreleiSlashes;
                    NativeLorelei.AppendLines(births, SortedSearch.LowerBound(births, t - 1, static b => b.Time),
                        SortedSearch.UpperBound(births, t, static b => b.Time), t, lines, ref order);
                    break;
                case "lane-starfield":
                    EmitCustomStars(Stars!.At(t, false), sprites, ref order);
                    EmitCustomStars(Stars.At(t, true), sprites, ref order);
                    break;
                case "side-starfield":
                    double height = definition.Sprites.TryGetValue("sp_stargazers_checkers", out var checker) ? checker.Height : 180;
                    EmitSideStarField(definition, mod("sg_bg_alpha"),
                        -60 * GimmickRoomLayerTimeline.IntegratedFrames(timeline, "sg_bg_speed", t), height,
                        SideStars!.At(t, true).Concat(SideStars.At(t, false)), transform,
                        SideStarFieldState.EndBlipBirth(timeline, t), t, sprites, rects, ref order);
                    break;
                case "masked-starfield":
                    if (!stagedParticles) Particles!.AppendMask(t, sprites, lines, ref order);
                    break;
                case "jacket-particles":
                    if (!stagedParticles) Particles!.AppendJacket(t, particlesEnabled, sprites, rects, lines);
                    break;
                case "multiply-jacket":
                    EmitMultiplyJacket(definition, behavior, JacketSelection?.At(t) ?? 0, mod, sprites, ref order);
                    break;
                case "checker-tint": // Read by the checker texture pass via CheckerTintBgr.
                    break;
                default:
                    throw new NotSupportedException("Unhandled native behavior: " + behavior.Type);
            }
        }
    }
}
