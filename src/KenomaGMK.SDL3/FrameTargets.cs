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
