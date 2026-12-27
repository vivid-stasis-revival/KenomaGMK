#nullable enable
using System;

namespace KenomaGMK.Graphics.Scene;

public static partial class RenderPipeline
{
    // Draw74 is the legacy CGMK path: room FX -> custom proxy -> object shader.
    // Keep it distinct from native AfterRoom, which may sample unfiltered input.
    public enum ProxyBoundary { None = 0, Field = 1, BeforeRoom = 2, AfterRoom = 3, Draw74 = 4 }

    public enum FramePass
    {
        Background, BackgroundFilters, Mask, WorldGeometry, EarlyProxy, WorldForeground,
        RoomFilters, Quantize, SaveProxySource, ObjectShader, AfterEffects, SaveApplication,
        LateProxy, WorldComposite, ScreenFilter, PresentWorld, Gui, GuiComposite, FinalGui,
        DrawEndFeedback
    }
    public enum FrameImage { Current, ProxySnapshot, ApplicationSnapshot }
    public enum WriteGrid { Output, InputScratch, OutputScratch }
    public readonly record struct FrameStep(FramePass Pass, FrameImage Input=FrameImage.Current, WriteGrid Grid=WriteGrid.Output);
    public readonly record struct FrameComposition
    {
        public bool WorldForeground {get;init;}
        public bool BackgroundFilters {get;init;}
        public bool Mask {get;init;}
        public bool EarlyProxy {get;init;}
        public bool LateProxy {get;init;}
        public bool RoomFilters {get;init;}
        public bool ObjectShader {get;init;}
        public bool PostAfterProxy {get;init;}
        public bool Quantize {get;init;}
        public bool UnfilteredProxy {get;init;}
        public bool AfterEffects {get;init;}
        public bool Composite {get;init;}
        public bool CompositeAfterGui {get;init;}
        public bool CompositeApplication {get;init;}
        public bool ScreenFilter {get;init;}
        public bool InspectApplication {get;init;}
        public bool FinalGui {get;init;}
        public bool HudBeforePost {get;init;}
        public float? FinalGuiOpacity {get;init;}
    }
    // PrepareFrame and BuildComposition are synchronous on each render worker.
    // Consume the sample once; the compiled frame can then execute on any worker.
    [ThreadStatic] static float? preparedFeedback;
    public static void PrepareFeedbackOpacity(double alpha) =>
        preparedFeedback = double.IsFinite(alpha) && alpha < 1 ? (float)Math.Max(0, alpha) : null;

    static float? TakeFeedbackOpacity()
    {
        var value = preparedFeedback;
        preparedFeedback = null;
        return value;
    }
    public const int MaxFrameSteps=24;

    /// <summary>Assemble a FrameComposition from evaluated scene policy in one shared place.</summary>
    public static FrameComposition BuildComposition(
        ProxyBoundary proxyBoundary,
        bool worldForeground = false,
        bool backgroundFilters = false,
        bool mask = false,
        bool roomFilters = false,
        bool objectShader = false,
        bool postAfterProxy = false,
        bool quantize = false,
        bool unfilteredProxy = false,
        bool afterEffects = false,
        bool composite = false,
        bool compositeAfterGui = false,
        string? compositeSource = null,
        bool screenFilter = false,
        bool inspectApplication = false,
        bool finalGui = false) => new()
    {
        WorldForeground = worldForeground,
        BackgroundFilters = backgroundFilters,
        Mask = mask,
        EarlyProxy = proxyBoundary == ProxyBoundary.BeforeRoom,
        LateProxy = proxyBoundary is ProxyBoundary.AfterRoom or ProxyBoundary.Draw74,
        RoomFilters = roomFilters,
        ObjectShader = objectShader,
        PostAfterProxy = proxyBoundary == ProxyBoundary.Draw74 || postAfterProxy,
        Quantize = quantize,
        UnfilteredProxy = proxyBoundary != ProxyBoundary.Draw74 && unfilteredProxy,
        AfterEffects = afterEffects,
        Composite = composite,
        CompositeAfterGui = compositeAfterGui,
        CompositeApplication = compositeSource == "application",
        ScreenFilter = screenFilter,
        InspectApplication = inspectApplication,
        // Even with FX disabled, keep fading feedback out of the portrait/text pass.
        FinalGui = finalGui || (compositeAfterGui && preparedFeedback.HasValue),
        FinalGuiOpacity = TakeFeedbackOpacity()
    };

    // Application-source composites run on the captured surface before presentation.
    // Final-source composites include drawable-resolution GUI, excluding letterbox bars.
    public static Extent CompositeExtent(FrameImage source,Extent application,Extent presentation) =>
        source==FrameImage.ApplicationSnapshot ? application : presentation;


    /// <summary>Compile a frame from world clear to the last visible GUI group. A snapshot is
    /// produced before any subscriber mutates its source. The input on a read is authoritative;
    /// backends do not decide whether to sample the current texture or an earlier capture.</summary>
    public static ReadOnlySpan<FrameStep> CompileFrame(in FrameComposition frame, Span<FrameStep> steps)
    {
        if(steps.Length<MaxFrameSteps)throw new ArgumentException("Insufficient frame command storage.",nameof(steps));
        if(frame.EarlyProxy&&frame.LateProxy)throw new ArgumentException("One application proxy cannot occupy both boundaries.");
        int i=0;
        steps[i++]=new(FramePass.Background);
        if(frame.BackgroundFilters)steps[i++]=new(FramePass.BackgroundFilters);
        if(frame.Mask)steps[i++]=new(FramePass.Mask);
        steps[i++]=new(FramePass.WorldGeometry);
        if(frame.EarlyProxy)steps[i++]=new(FramePass.EarlyProxy);
        if(frame.WorldForeground)steps[i++]=new(FramePass.WorldForeground);
        if(frame.RoomFilters)steps[i++]=new(FramePass.RoomFilters);
        // With only room effects, the foreground above those effects is still
        // regular Draw (e.g. o_lastwish_cover at -1700), not a GUI overlay.
        bool roomCover = frame.AfterEffects && !frame.ObjectShader && !frame.Quantize;
        if(roomCover)steps[i++]=new(FramePass.AfterEffects);
        // 6222 Draw_73: the application surface includes feedback before Draw_74
        // or any GUI Begin shader/proxy takes a snapshot.
        if(frame.HudBeforePost)steps[i++]=new(FramePass.DrawEndFeedback);
        bool fork=frame.LateProxy&&frame.UnfilteredProxy;
        bool latePost=frame.LateProxy&&frame.PostAfterProxy;
        if(frame.Quantize&&(fork||latePost))steps[i++]=new(FramePass.Quantize,Grid:fork&&!latePost&&frame.ObjectShader?WriteGrid.InputScratch:WriteGrid.Output);
        if(fork)steps[i++]=new(FramePass.SaveProxySource);
        if(frame.ObjectShader&&!latePost)steps[i++]=new(FramePass.ObjectShader,Grid:frame.Quantize&&!fork?WriteGrid.OutputScratch:WriteGrid.Output);
        if(frame.Quantize&&!fork&&!latePost)steps[i++]=new(FramePass.Quantize);
        if(frame.AfterEffects&&!roomCover)steps[i++]=new(FramePass.AfterEffects);
        if(frame.Composite&&frame.CompositeApplication)steps[i++]=new(FramePass.SaveApplication);
        if(frame.LateProxy)steps[i++]=new(FramePass.LateProxy,fork?FrameImage.ProxySnapshot:FrameImage.Current);
        if(frame.ObjectShader&&latePost)steps[i++]=new(FramePass.ObjectShader);
        FrameImage compositeSource=frame.CompositeApplication?FrameImage.ApplicationSnapshot:FrameImage.Current;
        if(frame.Composite&&!frame.CompositeAfterGui)steps[i++]=new(FramePass.WorldComposite,compositeSource);
        if(frame.ScreenFilter)steps[i++]=new(FramePass.ScreenFilter);
        steps[i++]=new(FramePass.PresentWorld);
        if(!frame.InspectApplication)
        {
            steps[i++]=new(FramePass.Gui);
            if(frame.Composite&&frame.CompositeAfterGui)steps[i++]=new(FramePass.GuiComposite,compositeSource);
            if(frame.FinalGui&&!frame.HudBeforePost)steps[i++]=new(FramePass.FinalGui);
        }
        return steps[..i];
    }
}
