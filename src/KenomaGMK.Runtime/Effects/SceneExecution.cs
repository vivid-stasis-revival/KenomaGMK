using KenomaGMK.Runtime.Definitions;
using KenomaGMK.Runtime.Behaviors;
using static KenomaGMK.Graphics.Scene.RenderPipeline;
using static KenomaGMK.Runtime.Effects.SceneComposition;

namespace KenomaGMK.Runtime.Effects;

/// <summary>
/// A frame-scoped binding. The engine owns all pass transitions and component
/// boundaries. Hosts provide draw operations for their resource and target types.
/// No mutable state is shared between seats, and no command captures an individual note.
/// </summary>
public sealed class SceneExecution<T>(ScenePlan plan)
{
    readonly FrameComposition frame = plan.Frame;
    readonly PresentationPlan presentation = plan.Presentation;
    readonly GimmickDefinition? definition = plan.Definition;
    readonly SceneBackdrop backdrop = plan.Backdrop;

    public required Func<T,Attachment,T> Capture { get; init; }
    public required Func<T,T> Present { get; init; }
    public Func<T,T>? WritableWorld { get; init; }
    public required Func<T,T> RoomFilters { get; init; }
    public required Func<T,WriteGrid,T> Quantize { get; init; }
    public required Func<T,WriteGrid,T> ObjectShader { get; init; }
    public required Func<T,bool,T> Proxy { get; init; }
    public required Func<T,T,FrameImage,bool,T> Composite { get; init; }
    public required Func<T,T> Desktop { get; init; }
    public Action<FramePass,T>? Trace { get; init; }

    public required Action<T> Background { get; init; }
    public required Action<T> Mask { get; init; }
    public Func<FramePass,bool>? Inspect { get; init; }
    public required Action<T> Room { get; init; }
    public required BackdropTarget Backdrop { get; init; }
    public required Action<GimmickComponentStage> Components { get; init; }
    public required Action<double,double> Images { get; init; }
    public required Action<string> Stage { get; init; }
    public Action? FieldDecorations { get; init; }
    public required Action Slashes { get; init; }
    public required Action Fireworks { get; init; }
    public required Action<T> Playfield { get; init; }
    public required Action<T> Foreground { get; init; }
    public required Action<T> BindAfterEffects { get; init; }
    public required Action<T> BeginGui { get; init; }
    public required Action Artwork { get; init; }
    public required ScenePresentation Presentation { get; init; }
    public required PresentationTarget PresentationTarget { get; init; }
    public Action? EndGui { get; init; }
    public required Action<T> Feedback { get; init; }
    public required Action GuiFeedback { get; init; }

    public T Render(T world)
    {
        if (frame.BackgroundFilters || frame.ScreenFilter)
            throw new InvalidOperationException("Standalone filters are not part of a compiled scene.");
        return ExecuteFrame(frame,world,new FrameOperations<T>
        {
            Geometry = Draw, Trace = Trace, Capture = Capture, Present = Present, WritableWorld = WritableWorld,
            RoomFilters = RoomFilters, Quantize = Quantize, ObjectShader = ObjectShader, Proxy = Proxy,
            Composite = presentation.Desktop ? DesktopPass : Composite
        });
    }

    T DesktopPass(T world,T source,FrameImage kind,bool afterGui)
    {
        var application = WritableWorld == null ? world : WritableWorld(world);
        Feedback(application);
        return Desktop(application);
    }

    bool Draw(FramePass pass,T target)
    {
        switch (pass)
        {
            case FramePass.Background:
                Background(target);
                Components(GimmickComponentStage.BeforeMask);
                return Inspect?.Invoke(pass) ?? true;
            case FramePass.Mask:
                Mask(target);
                return Inspect?.Invoke(pass) ?? true;
            case FramePass.WorldGeometry:
                Room(target);
                Components(GimmickComponentStage.AfterRoom);
                backdrop.Draw(Backdrop,frame.Mask,Images,Components,Stage);
                foreach (var step in BeforeField)
                {
                    switch (step.Kind)
                    {
                        case Prelude.Images: Images(step.Low,step.High); break;
                        case Prelude.BeforeRails: Stage(GimmickStages.BeforeRails); break;
                        case Prelude.BeforePlayfield:
                            FieldDecorations?.Invoke();
                            if (definition?.Sequence?.SlashesBeforeJacket != true) Backdrop.SequenceSlashes?.Invoke();
                            Stage(GimmickStages.BeforePlayfield);
                            Components(GimmickComponentStage.BeforePlayfield);
                            break;
                        case Prelude.Slashes: Slashes(); break;
                        case Prelude.Fireworks: Fireworks(); break;
                        case Prelude.NeutralSlashes: Components(GimmickComponentStage.NeutralSlashes); break;
                        default: throw new InvalidOperationException($"Unbound image band {step.Kind}");
                    }
                }
                Playfield(target);
                break;
            case FramePass.WorldForeground:
                Foreground(target);
                Presentation.Background(PresentationTarget);
                Stage(GimmickStages.BeforePost);
                Components(GimmickComponentStage.BeforePost);
                break;
            case FramePass.AfterEffects:
                BindAfterEffects(target);
                Stage(GimmickStages.AfterEffects);
                break;
            case FramePass.DrawEndFeedback:
            case FramePass.FinalGui: Feedback(target); break;
            case FramePass.Gui:
                BeginGui(target);
                foreach (var band in Gui(frame,definition,presentation.Desktop))
                {
                    switch (band)
                    {
                        case GuiBand.Early: Components(GimmickComponentStage.EarlyGui); break;
                        case GuiBand.Feedback: GuiFeedback(); break;
                        case GuiBand.Artwork: Artwork(); break;
                        case GuiBand.Content:
                            Components(GimmickComponentStage.Gui);
                            Presentation.Content(PresentationTarget);
                            break;
                        case GuiBand.Ending:
                            Components(GimmickComponentStage.EndingGui);
                            Presentation.Ending(PresentationTarget);
                            break;
                        case GuiBand.Overlays: Presentation.Overlays(PresentationTarget); break;
                        case GuiBand.WhiteFlash: Presentation.WhiteFlash(PresentationTarget); break;
                        case GuiBand.Cover: Components(GimmickComponentStage.Cover); break;
                        default: throw new InvalidOperationException($"Unbound GUI band {band}");
                    }
                }
                EndGui?.Invoke();
                break;
            default: throw new InvalidOperationException($"Unbound geometry pass {pass}");
        }
        return true;
    }
}
