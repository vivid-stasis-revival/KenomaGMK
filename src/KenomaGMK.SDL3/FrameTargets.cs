#nullable enable
using System;
using KenomaGMK.Graphics.Scene;

namespace KenomaGMK.SDL3;

/// <summary>Render-thread owner of lazily allocated frame attachments. Changing the application
/// grid does not discard logically sized proxy history. Failed replacement keeps the old slot.</summary>
public sealed class FrameTargets<T> : IDisposable
{
    readonly SurfaceGroup<T>?[] slots=new SurfaceGroup<T>[Enum.GetValues<RenderPipeline.Attachment>().Length];
    readonly Func<RenderPipeline.Attachment,int,int,T> create;
    readonly Action<T> release;
    readonly Action<T>? beforeRelease;
    bool disposed;
    public RenderPipeline.Extent Application {get; private set;}=RenderPipeline.LogicalExtent;
    public FrameTargets(Func<RenderPipeline.Attachment,int,int,T> create,Action<T> release,Action<T>? beforeRelease=null)
        => (this.create,this.release,this.beforeRelease)=(create,release,beforeRelease);
    public bool SetApplication(RenderPipeline.Extent size)
    {
        ObjectDisposedException.ThrowIf(disposed,this);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(size.Width);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(size.Height);
        if(Application==size)return false;
        Application=size;
        return true;
    }
    public T this[RenderPipeline.Attachment image] => !RenderPipeline.NeedsPassExtent(image)
        ? Acquire(image,RenderPipeline.AttachmentExtent(image,Application))
        : throw new ArgumentException("This attachment needs its consumer's pass extent.",nameof(image));

    public T ForPass(RenderPipeline.Attachment image,RenderPipeline.Extent extent) => RenderPipeline.NeedsPassExtent(image)
        ? Acquire(image,extent)
        : throw new ArgumentException("Frame-domain attachment must use its declared grid.",nameof(image));

    public delegate bool LayerFilter(T source, T destination, out T sample);

    /// <summary>Accumulate one isolated layer on a freshly cleared surface, optionally run
    /// its material, then blend the resulting image into the existing world exactly once.
    /// Firework masks have a fixed logical grid; filtered room layers use the application grid.</summary>
    public bool ExecuteLayer(RenderPipeline.Attachment sourceSlot, T world, Action<T> drawCleared,
        Action<T,T> composite, LayerFilter? filter = null)
    {
        if (sourceSlot != RenderPipeline.Attachment.IsolatedLayer && (sourceSlot != RenderPipeline.Attachment.FireworkMask || filter != null))
            throw new ArgumentException("Invalid scratch role for layer pass.",nameof(sourceSlot));
        var equal = System.Collections.Generic.EqualityComparer<T>.Default;
        var source = this[sourceSlot];
        if (equal.Equals(world,source)) throw new InvalidOperationException("Layer cannot overwrite its world input.");
        T sample = source;
        if (filter != null)
        {
            var result = this[RenderPipeline.Attachment.IsolatedResult];
            if (equal.Equals(result,world) || equal.Equals(result,source)) throw new InvalidOperationException("Isolated material targets alias.");
            drawCleared(source);
            if (!filter(source,result,out sample)) return false;
        }
        else drawCleared(source);
        if (equal.Equals(sample,world)) throw new InvalidOperationException("Layer cannot composite onto itself.");
        composite(world,sample);
        return true;
    }

    T Acquire(RenderPipeline.Attachment image,RenderPipeline.Extent extent)
    {
        ObjectDisposedException.ThrowIf(disposed,this);
        var group=slots[(int)image]??=new((w,h)=>create(image,w,h),release,beforeRelease);
        group.Ensure(extent.Width,extent.Height,1);
        return group[0];
    }

    public void Dispose()
    {
        if(disposed)return;
        foreach(var slot in slots)slot?.Dispose();
        disposed=true;
    }
}
