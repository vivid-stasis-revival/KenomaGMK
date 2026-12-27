using KenomaGMK.Graphics.Scene;
using KenomaGMK.Runtime.Definitions;
using KenomaGMK.Runtime.Profiles;
using KenomaGMK.Runtime.Sequence;
using KenomaGMK.Runtime.Timeline;
using static KenomaGMK.Graphics.Scene.RenderPipeline;

namespace KenomaGMK.Runtime.Effects;

/// <summary>Separate absolute music, beat/control and room-FX clocks. A render
/// can seek, so no sampled value is inferred from an earlier frame or seat.</summary>
public readonly record struct SceneSample(GimmickTimeline Timeline, double SongSeconds, double ControlSeconds,
    double RoomSeconds, double DelayMs = 0)
{
    public double Mod(string name)
    {
        var map = Timeline;
        double t = ControlSeconds;
        if (DelayMs == 0 || map.Native?.Data?.Sequence is not { ModWrites.Count: > 0 } sequence)
            return map.Get(name,t);

        // Only the authored track has a calibration delay; narrative writes are
        // in song time. Compare them in one clock, including trigger-gated writes.
        double latest = double.NegativeInfinity, value = 0;
        bool scripted = false;
        foreach (var write in sequence.ModWrites)
        {
            if (write.Mod != name) continue;
            scripted = true;
            double at = Math.Max(write.Time * 1000, map.SequenceTriggerMs(write.Trigger,DelayMs));
            if (at > SongSeconds * 1000 || at < latest) continue;
            latest = at;
            value = write.Value;
        }
        if (!scripted) return map.Get(name,t);
        if (double.IsNegativeInfinity(latest) || latest < map.NativeTrackWriteTime(name,-1,t)*1000 + DelayMs)
            value = map.NativeRawValue(name,t);
        return ModDefaults.VisibleValue(name,value);
    }

    public double Scalar(GimmickScalar scalar)
    {
        var map = Timeline;
        if (DelayMs == 0 && SongSeconds == ControlSeconds)
            return map.EvaluateScalar(scalar,ControlSeconds);
        double sample = ControlSeconds + scalar.TimeOffset;
        return scalar.Evaluate(SongSeconds,map.Bpm.Beat(sample),name=>map.Get(name,sample),map.Difficulty,
            (name,index)=>map.Native?.ParameterNumber(name,index)
                ?? throw new InvalidDataException("No resource parameters are loaded."));
    }
}

/// <summary>Capabilities and player inputs, not a list of requested render passes.</summary>
public readonly record struct SceneView(string ObjectName, GameFxProfile Fx, ProxyBoundary Proxy,
    Extent Drawable, int SourceWidth)
{
    public bool Effects { get; init; } = true;
    public bool DynamicResolution { get; init; } = true;
    public bool Maximize { get; init; }
    public bool AllowUnfilteredDesktop { get; init; }
    public bool InspectApplication { get; init; }
    public bool ProbeMask { get; init; }
    public bool SeparateFeedback { get; init; }
    public bool KeepNeutralMain { get; init; }
    public bool HasProxyEvents { get; init; }
    public bool HasFixedJudgment { get; init; }
    public bool HasAfterEffects { get; init; }
    public bool LegacyAvailable { get; init; }
    public bool Notes { get; init; } = true;
    public double LaneBeamOpacity { get; init; }
    public bool NonBaseEffects { get; init; }
    public bool DistortBackground { get; init; }
    // The chart chooses depth 700 vs 490. Disabling particle glow as a player
    // must not also move the jacket across depth 698 (background blur).
    public bool JacketGlow { get; init; }
    public bool GameplayGlow { get; init; } = true;
    public bool KeepBackdropHistory { get; init; }
    public bool KeepForegroundHistory { get; init; }
}

public readonly record struct RoomProgram(CommonPostOrder.PosterizePass Placement, NativeShaderPass[] Passes,
    NativeShaderPass? TerminalPass)
{
    public bool Terminal => TerminalPass != null;
}

/// <summary>CPU plan. GPU backends resolve targets, textures and the device program
/// for each mode; neither host re-selects an effect or a grid from chart state.</summary>
public readonly record struct ScenePlan(
    GimmickDefinition? Definition, NativeRenderPolicy Policy,
    FrameComposition Frame, PresentationPlan Presentation, Extent Application,
    string? Composite, PlayfieldLayerBands.PlayfieldOverlayPlan Playfield,
    ApplicationProxyPlan ApplicationProxy, FrameBinding.ProxyPassPolicy ProxyPass,
    RoomProgram Room, ScenePostProgram Post, SceneBackdrop Backdrop)
{
    public Extent PostExtent => Presentation.PostToOutput ? Presentation.Output : Presentation.World;
    public bool FixedHudInWorld => SceneComposition.FixedHudInWorld(Policy.ProxyBoundary);
}

public readonly record struct ScenePostProgram(
    NativeShaderPass[] Passes, GimmickShaderMode? Selected, string? InvalidSelector,
    bool Native, bool Pixelized, bool Crt)
{
    /// <summary>Pitch intermediate passes at the input size, and direct only the
    /// last pass to the presentation target. Invalid selectors never reuse stale pixels.</summary>
    public void DrawNative<TImage,TTarget>(GimmickDefinition definition, TImage source, TTarget output,
        Func<int,TTarget> scratch, Func<TTarget,TImage> image, Action<TTarget,TImage> copy,
        Action<TTarget,TImage,GimmickShaderMode,NativeShaderPass> apply)
    {
        if (InvalidSelector != null || Passes.Length == 0) { copy(output,source); return; }
        var selected = Selected;
        var passes = Passes;
        ExecuteChain(source,passes.Length,scratch,image,(index,input,destination)=>
        {
            var mode = selected == null ? definition.PostPasses[index]
                : index == 0 ? selected : definition.PostPasses[index-1];
            apply(destination,input,mode,passes[index]);
            return image(destination);
        },()=>output);
    }

    /// <summary>CGMK's pixelization affects the main material only. CRT consumes
    /// the resolved image, in the destination grid, with distinct ping-pong targets.</summary>
    public void DrawMain<TImage,TTarget>(TImage source, TTarget output, Extent grid, Func<string,double> mod,
        Func<TTarget,TImage> image, Func<TTarget> logical, Func<Attachment,TTarget> filter,
        Action<TTarget,TImage> copy, Action<TTarget,TImage,NativeShaderPass> main,
        Action<TTarget,TImage,NativeShaderPass> crt)
    {
        var capture = Crt ? filter(Attachment.FilterA) : output;
        if (Pixelized)
        {
            var pixel = logical();
            main(pixel,source,Passes[0]);
            copy(capture,image(pixel));
        }
        else main(capture,source,Passes[0]);
        if (!Crt) return;
        var other = filter(Attachment.FilterB);
        foreach (var pass in CustomMaterial.CrtPasses(grid.Width,grid.Height,mod))
        {
            crt(other,image(capture),pass);
            (capture,other)=(other,capture);
        }
        copy(output,image(capture));
    }
}

public static class ScenePlanner
{
    public static ScenePlan Evaluate(SceneSample sample, SceneView view)
    {
        var timeline = sample.Timeline;
        var definition = timeline.Native?.Data;
        Func<string,double> mod = sample.Mod;
        var policy = RoomEffectEvaluator.BuildPolicy(definition, view.ObjectName, view.Fx.Room ?? "",
            view.Proxy, view.Fx.Room != null, mod);
        var source = SourceGrid(view.DynamicResolution
            ? timeline.CustomResolutionAt(sample.ControlSeconds,view.SourceWidth) : view.SourceWidth);
        if (view.Maximize) source = DrawableExtent(source,view.Drawable);
        var (grid,composite) = FrameBinding.ResolveSurfaces(source,view.Drawable,definition,
            timeline.Callbacks,sample.ControlSeconds,view.Proxy,
            view.Effects || (view.AllowUnfilteredDesktop && definition?.SceneComposite == "desktop"));
        var playfield = NativeSequenceEmitter.EvaluatePlayfieldOverlays(view.ObjectName,definition,
            view.Proxy,view.HasProxyEvents,view.Notes,
            view.LegacyAvailable && timeline.LegacyUiAt(sample.ControlSeconds),view.HasFixedJudgment,
            view.LaneBeamOpacity,mod);

        bool common = view.Effects && policy.UseCommonPostProcessing;
        var room = common
            ? Foreground(sample,view.Fx,view.NonBaseEffects,view.KeepForegroundHistory)
            : new RoomProgram(CommonPostOrder.PosterizePass.None,[],null);
        var post = Post(sample,view);
        var frame = SceneComposition.Build(definition,view.Proxy,composite,common,
            post.Passes.Length != 0 || post.InvalidSelector != null,room.Terminal,view.HasAfterEffects,
            policy.HudBeforePost,view.SeparateFeedback,view.InspectApplication,view.ProbeMask);
        return new(definition,policy,frame,PlanPresentation(grid,view.Drawable,frame,composite),
            grid,composite,playfield,PlanApplicationProxy(timeline.IsCustomGimmick,view.Proxy),
            FrameBinding.EvaluateProxyPass(view.ObjectName,definition),room,post,new(sample,view));
    }

    public static RoomProgram Foreground(SceneSample sample, GameFxProfile fx, bool nonBase, bool keepHistory)
    {
        var timeline = sample.Timeline;
        var output = new List<NativeShaderPass>();
        var placement = RoomEffectEvaluator.PlanForegroundRoom(fx,sample.RoomSeconds,timeline.IsCustomGimmick,
            nonBase,timeline.Native?.UseNativeColorControls == true,timeline.Native?.Data?.UseRecolorTint == true,
            true,sample.Mod,output,out var terminal,keepHistory);
        return new(placement,output.ToArray(),terminal);
    }

    public static ScenePostProgram Post(SceneSample sample, SceneView view)
    {
        var timeline = sample.Timeline;
        var definition = timeline.Native?.Data;
        var materials = FrameBinding.EvaluatePostMaterials(view.ObjectName,definition,view.Effects,
            sample.SongSeconds,sample.Mod,sample.Scalar,out var invalid,out var selected,view.KeepNeutralMain);
        bool native = selected != null || invalid != null ||
            (!timeline.IsCustomGimmick && definition is { PostPasses.Count: > 0 });
        bool customMain = !native && materials.Length > 0;
        return new(Array.ConvertAll(materials,RoomEffectEvaluator.ToShaderPass),selected,invalid,native,
            customMain && timeline.PixelizedCustomShader,
            customMain && view.NonBaseEffects && sample.Mod("fx_crt") >= 1);
    }
}
