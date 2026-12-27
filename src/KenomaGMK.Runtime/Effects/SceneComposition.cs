using KenomaGMK.Graphics.Scene;
using KenomaGMK.Runtime.Definitions;
using KenomaGMK.Runtime.Behaviors;
using static KenomaGMK.Graphics.Scene.RenderPipeline;

namespace KenomaGMK.Runtime.Effects;

/// <summary>One schedule for live, preview and offline frames. Only availability of
/// material passes, diagnostics and the requested output grid come from the backend.</summary>
public static class SceneComposition
{
    public static FrameComposition Build(GimmickDefinition? definition, ProxyBoundary boundary,
        string? composite, bool roomFilters, bool objectShader, bool quantize, bool afterEffects,
        bool feedbackBeforePost, bool separateFeedback = false, bool inspect = false, bool probeMask = false)
    {
        bool desktop = composite == "desktop";
        bool guiComposite = definition?.CompositeAfterGui == true;
        return BuildComposition(boundary,
            worldForeground: true,
            mask: probeMask || definition?.MaskLayers.Count > 0 || definition?.HasBehavior("masked-starfield") == true,
            roomFilters: roomFilters, objectShader: objectShader, quantize: quantize,
            postAfterProxy: definition?.PostAfterApplicationProxy == true,
            unfilteredProxy: definition?.ApplicationProxyUsesUnfilteredSource == true,
            afterEffects: afterEffects, composite: composite != null, compositeAfterGui: guiComposite,
            compositeSource: definition?.CompositeSource, inspectApplication: inspect,
            finalGui: !desktop && (separateFeedback || composite != null && guiComposite)) with
        {
            // The desktop window owns its feedback, before sampling/splitting the application.
            HudBeforePost = !desktop && feedbackBeforePost
        };
    }

    public static bool IsGuiComponent(GimmickComponentStage stage) => stage is
        GimmickComponentStage.EarlyGui or GimmickComponentStage.Gui or GimmickComponentStage.EndingGui or GimmickComponentStage.Cover;

    // Components issued in a separate batch must not replay the other commands
    // sharing the same stage in a combined frame.
    public static string? ComponentPass(GimmickComponentStage stage) => stage switch
    {
        GimmickComponentStage.BeforePlayfield => GimmickStages.BeforePlayfield,
        GimmickComponentStage.Cover => GimmickStages.Cover,
        GimmickComponentStage.AfterRoom => GimmickStages.Background,
        GimmickComponentStage.AfterJacket => GimmickStages.AfterJacket,
        GimmickComponentStage.BeforePost => GimmickStages.Scene,
        GimmickComponentStage.EarlyGui => GimmickStages.EarlyGui,
        GimmickComponentStage.Gui => GimmickStages.Gui,
        _ => null
    };

    public static bool FixedHudInWorld(ProxyBoundary boundary) => boundary != ProxyBoundary.BeforeRoom;

    // The half-open image ranges partition [BeforeRailsPriority, PreFieldMaxPriority).
    public enum Prelude { BeforeRails, Images, BeforePlayfield, Slashes, Fireworks, NeutralSlashes }
    public readonly record struct Step(Prelude Kind, double Low = 0, double High = 0);
    static readonly Step[] steps =
    [
        new(Prelude.BeforeRails),
        new(Prelude.Images, RoomFilterOrder.BeforeRailsPriority, -260),
        new(Prelude.BeforePlayfield),
        new(Prelude.Images, -260, -255),
        new(Prelude.Slashes),
        new(Prelude.Images, -255, -250),
        new(Prelude.Fireworks),
        new(Prelude.NeutralSlashes),
        new(Prelude.Images, -250, PlayfieldLayerBands.PreFieldMaxPriority)
    ];
    public static ReadOnlySpan<Step> BeforeField => steps;

    public enum GuiBand { Early, Feedback, Artwork, Content, Ending, Overlays, WhiteFlash, Cover }

    // The trigger moves feedback in front of the object's fade. Dedicated feedback
    // passes and desktop composition must never emit a second copy here.
    public static ReadOnlySpan<GuiBand> Gui(in FrameComposition frame, GimmickDefinition? definition, bool desktop)
    {
        if (frame.HudBeforePost || frame.FinalGui || desktop)
            return [GuiBand.Early, GuiBand.Artwork, GuiBand.Content, GuiBand.Ending, GuiBand.Overlays, GuiBand.WhiteFlash, GuiBand.Cover];
        if (definition is { HudBeforePost: true, HudAfterPostWhenPositive: not null })
            return [GuiBand.Early, GuiBand.Artwork, GuiBand.Feedback, GuiBand.Content, GuiBand.Ending, GuiBand.Overlays, GuiBand.WhiteFlash, GuiBand.Cover];
        return [GuiBand.Early, GuiBand.Feedback, GuiBand.Artwork, GuiBand.Content, GuiBand.Ending, GuiBand.Overlays, GuiBand.WhiteFlash, GuiBand.Cover];
    }
}
