#nullable enable
namespace KenomaGMK.Graphics.Scene;

/// <summary>Composition boundary after room processing. Capture precedes proxy mutation.
/// The same ordering is used for interactive gameplay and offline render frames.</summary>
public static partial class RenderPipeline
{
    public readonly record struct Extent(int Width,int Height);

    /// <summary>Keep the sampled scene at source resolution. A terminal application draw
    /// with row- or position-dependent distortion rasterizes onto its presentation grid.
    /// Passes feeding a source-sized consumer retain that consumer's domain.</summary>
    public static Extent ApplicationExtent(Extent source, Extent presentation, bool distorted, bool sourceConsumer)
        => distorted && !sourceConsumer && presentation.Width >= source.Width && presentation.Height >= source.Height
            ? presentation : source;

    public readonly record struct PresentationPlan(Extent World, Extent Output, bool Desktop)
    {
        // The desktop reads the application even when both grids happen to be identical.
        public bool SeparateWorld => Desktop || World != Output;
    }

    /// <summary>Draw GUI uses 320x180 coordinates, not necessarily a 320x180 raster.
    /// Times reads an intact application surface (including Draw End feedback) in GUI Begin.
    /// Story portraits and text use the drawable grid without changing ordinary Draw backgrounds.</summary>
    public static PresentationPlan PlanPresentation(Extent source, Extent presentation, bool distorted,
        string? activeComposite, bool storyGui)
    {
        bool desktop = activeComposite == "desktop";
        var world = ApplicationExtent(source, presentation, distorted, desktop);
        var output = desktop || storyGui ? ApplicationExtent(world, presentation, true, false) : world;
        return new(world, output, desktop);
    }

    public static bool DistortsPresentation(NativeShaderPass pass)
    {
        return Active("uHDistortAmp") || Active("uVDistortAmp") || Active("uFishAmp") || Active("fish")
            || Active("uBarrelAmp") || Active("uHnoise") || Active("glitchAmp")
            || Active("aberrationx") || Active("aberrationy") || Active("abX") || Active("abY");
        bool Active(string name) => pass.Uniforms.TryGetValue(name,out var values) && values.Length != 0 &&
            double.IsFinite(values[0]) && values[0] != 0;
    }

    /// <summary>Resolve the target grid for the object post-processing chain from the compiled
    /// frame topology and evaluated passes, rather than letting each host guess separately.</summary>
    public static Extent PostPassExtent(in FrameComposition frame, Extent source, Extent presentation,
        System.Collections.Generic.IReadOnlyList<NativeShaderPass> postPasses)
    {
        bool preProxy = !(frame.LateProxy && frame.PostAfterProxy);
        bool sourceConsumer = frame.ScreenFilter
            || frame.Composite && (!frame.CompositeAfterGui || preProxy && frame.CompositeApplication)
            || preProxy && (frame.LateProxy || frame.AfterEffects);
        bool distorted = false;
        for (int i = 0; i < postPasses.Count; i++)
        {
            if (DistortsPresentation(postPasses[i])) { distorted = true; break; }
        }
        return ApplicationExtent(source, presentation, distorted, sourceConsumer);
    }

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
