#nullable enable
using System;

namespace KenomaGMK.Graphics.Scene;

public static partial class RenderPipeline
{
    // Host operations encode device work, never schedule the next pass. In particular a
    // snapshot is a copy, not a second reference to a mutable attachment.
    public readonly struct FrameOperations<T>
    {
        public required Func<FramePass,T,bool> Geometry { get; init; } // false: a requested inspection was delivered
        public required Func<T,Attachment,T> Capture { get; init; }
        public required Func<T,T> Present { get; init; }
        public Func<T,T>? WritableWorld { get; init; }
        public Func<T,T>? BackgroundFilters { get; init; }
        public Func<T,T>? RoomFilters { get; init; }
        public Func<T,WriteGrid,T>? Quantize { get; init; }
        public Func<T,WriteGrid,T>? ObjectShader { get; init; }
        public Func<T,bool,T>? Proxy { get; init; }
        public Func<T,T,FrameImage,bool,T>? Composite { get; init; }
        public Func<T,T>? ScreenFilter { get; init; }
        /// <summary>Optional diagnostic readback of the actual surviving image, after the production pass executed.</summary>
        public Action<FramePass,T>? Trace { get; init; }
    }

    public static T ExecuteFrame<T>(in FrameComposition frame, T world, in FrameOperations<T> gpu)
    {
        T proxyCopy = default!, applicationCopy = default!;
        Span<FrameStep> storage = stackalloc FrameStep[MaxFrameSteps];
        foreach (var step in CompileFrame(frame, storage))
        {
            T source = step.Input switch
            {
                FrameImage.ProxySnapshot => proxyCopy,
                FrameImage.ApplicationSnapshot => applicationCopy,
                _ => world
            };
            switch (step.Pass)
            {
                case FramePass.SaveProxySource: proxyCopy = gpu.Capture(world, Attachment.UnfilteredProxySource); break;
                case FramePass.SaveApplication: applicationCopy = gpu.Capture(world, Attachment.CompositeApplication); break;
                case FramePass.BackgroundFilters: world = gpu.BackgroundFilters!(world); break;
                case FramePass.RoomFilters: world = gpu.RoomFilters!(world); break;
                case FramePass.Quantize: world = gpu.Quantize!(world,step.Grid); break;
                case FramePass.ObjectShader: world = gpu.ObjectShader!(world,step.Grid); break;
                case FramePass.EarlyProxy:
                case FramePass.LateProxy: world = gpu.Proxy!(source,step.Pass == FramePass.LateProxy); break;
                case FramePass.WorldComposite:
                case FramePass.GuiComposite: world = gpu.Composite!(world,source,step.Input,step.Pass == FramePass.GuiComposite); break;
                case FramePass.ScreenFilter: world = gpu.ScreenFilter!(world); break;
                case FramePass.PresentWorld: world = gpu.Present(world); break;
                case FramePass.AfterEffects:
                    if (gpu.WritableWorld != null) world = gpu.WritableWorld(world);
                    goto case FramePass.WorldGeometry;
                case FramePass.Background:
                case FramePass.Mask:
                case FramePass.WorldGeometry:
                case FramePass.WorldForeground:
                case FramePass.Gui:
                    if (!gpu.Geometry(step.Pass,world)) return world;
                    break;
                case FramePass.DrawEndFeedback:
                case FramePass.FinalGui:
                    // Feedback is a separate draw group, not part of the story GUI.
                    if (frame.FinalGuiOpacity is <= 0) break;
                    var previous = Color.DrawOpacity;
                    Color.DrawOpacity = frame.FinalGuiOpacity;
                    try { if (!gpu.Geometry(step.Pass, world)) return world; }
                    finally { Color.DrawOpacity = previous; }
                    break;
                default: throw new InvalidOperationException("Unknown frame pass: " + step.Pass);
            }
            gpu.Trace?.Invoke(step.Pass, world);
        }
        return world;
    }
}
