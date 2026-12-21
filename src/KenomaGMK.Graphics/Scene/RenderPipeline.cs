#nullable enable
namespace KenomaGMK.Graphics.Scene;

/// <summary>Composition boundary after room processing. Capture precedes proxy mutation.
/// The same ordering is used for interactive gameplay and offline render frames.</summary>
public static partial class RenderPipeline
{
    public readonly record struct Extent(int Width,int Height);

    /// <summary>Never downsample an explicitly larger source before presentation.</summary>
    public static Extent DrawableExtent(Extent source, Extent presentation) =>
        presentation.Width >= source.Width && presentation.Height >= source.Height ? presentation : source;

    // Retained for existing hosts that explicitly request a distortion-only pass.
    public static Extent ApplicationExtent(Extent source, Extent presentation, bool distorted, bool sourceConsumer)
        => distorted && !sourceConsumer ? DrawableExtent(source, presentation) : source;

    public readonly record struct PresentationPlan(Extent World, Extent Output, bool Desktop)
    {
        // The desktop reads the application even when both grids happen to be identical.
        public bool SeparateWorld => Desktop || World != Output;
        // A GUI Begin shader can follow a source-sized proxy in the same frame.
        public bool PostToOutput { get; init; }
    }

    // 6222: obj_resolution_handler sets application_surface size and GUI coordinates
    // independently. Draw_73 still writes the application; after unbinding a surface,
    // Draw_74/64/75 rasterize on the drawable, even between two visible GUI draws.
    public static PresentationPlan PlanPresentation(Extent source, Extent presentation,
        in FrameComposition frame, string? activeComposite)
    {
        bool desktop = activeComposite == "desktop";
        var output = frame.InspectApplication ? source : DrawableExtent(source, presentation);
        bool postToOutput = frame.ObjectShader && !desktop && PostTargetsGui(frame);
        // Quantize, snapshots and late proxies preceding a terminal shader still use the source.
        var world = postToOutput && !frame.LateProxy ? output : source;
        return new(world, output, desktop) { PostToOutput = postToOutput };
    }

    // Compatibility entry point for hosts without a compiled frame. Dialogue is not a render target.
    public static PresentationPlan PlanPresentation(Extent source, Extent presentation, bool distorted,
        string? activeComposite, bool storyGui) =>
        PlanPresentation(source, presentation, new FrameComposition { ObjectShader = distorted }, activeComposite);

    public static bool DistortsPresentation(NativeShaderPass pass)
    {
        return Active("uHDistortAmp") || Active("uVDistortAmp") || Active("uFishAmp") || Active("fish")
            || Active("uBarrelAmp") || Active("uHnoise") || Active("glitchAmp")
            || Active("aberrationx") || Active("aberrationy") || Active("abX") || Active("abY");
        bool Active(string name) => pass.Uniforms.TryGetValue(name,out var values) && values.Length != 0 &&
            double.IsFinite(values[0]) && values[0] != 0;
    }

    static bool PostTargetsGui(in FrameComposition frame)
    {
        if (frame.InspectApplication || frame.ScreenFilter || frame.Composite && !frame.CompositeAfterGui)
            return false;
        if (frame.LateProxy && frame.PostAfterProxy) return true;
        return !frame.LateProxy && !frame.AfterEffects && !(frame.Composite && frame.CompositeApplication);
    }

    /// <summary>The last shader's destination is determined by its consumer, not its uniforms.</summary>
    public static Extent PostPassExtent(in FrameComposition frame, Extent source, Extent presentation,
        System.Collections.Generic.IReadOnlyList<NativeShaderPass> postPasses) =>
        postPasses.Count != 0 && PostTargetsGui(frame) ? DrawableExtent(source, presentation) : source;

    /// <summary>Execute an ordered filter chain. Allocate scratch slots only when needed,
    /// never sample the destination, and feed the actual result (including a bypassed
    /// input or an internal accumulation texture) into the next pass.</summary>
    public static TImage ExecuteChain<TImage,TTarget>(TImage input, int count,
        System.Func<int,TTarget> scratch, System.Func<TTarget,TImage> image,
        System.Func<int,TImage,TTarget,TImage> draw, System.Func<TTarget>? final = null)
    {
        var equality = System.Collections.Generic.EqualityComparer<TImage>.Default;
        for (int i=0;i<count;i++)
        {
            TTarget target;
            if (i==count-1 && final!=null) target=final();
            else
            {
                target=scratch(0);
                if (equality.Equals(input,image(target))) target=scratch(1);
            }
            if (equality.Equals(input,image(target)))
                throw new System.InvalidOperationException("Filter cannot sample its output attachment.");
            input=draw(i,input,target);
        }
        return input;
    }

}
