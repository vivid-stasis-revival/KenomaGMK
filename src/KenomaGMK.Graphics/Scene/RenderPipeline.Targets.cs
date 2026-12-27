using System;

namespace KenomaGMK.Graphics.Scene;

public static partial class RenderPipeline
{
    // Named images represent distinct simultaneous lifetimes, not interchangeable buffers.
    public enum Attachment
    {
        World,Field,FilteredWorld,PassA,PassB,BlurA,BlurB,AccumA,AccumB,
        LayerBlurA,LayerBlurB,LayerAccumA,LayerAccumB,UnfilteredProxySource,
        ApplicationCapture,WindowFiltered,Mask,IsolatedLayer,IsolatedResult,CompositeApplication,
        ProxyHistory,ProxyWorking,FeedbackSample,MenuSource,BackgroundA,BackgroundB,UnderwaterInput,PreQuantize,PostA,PostB,FilterA,FilterB,ContentCapture,
        PostBlurA,PostBlurB,PostAccumA,PostAccumB,FireworkMask,PreGuiWorld,ProxyPrevious
    }

    /// <summary>The source width is an evaluated chart/project setting, not the window width.
    /// Keep logical coordinates at 320x180; only attachment pixels scale.</summary>
    public static Extent SourceGrid(int width)
    {
        if(width<=0 || width%16!=0)throw new ArgumentOutOfRangeException(nameof(width));
        return new(width,checked(width/16*9));
    }

    public static bool NeedsPassExtent(Attachment slot) => slot is Attachment.PreGuiWorld or Attachment.PreQuantize or Attachment.PostA or Attachment.PostB
        or Attachment.FilterA or Attachment.FilterB or Attachment.ContentCapture or Attachment.PostBlurA or Attachment.PostBlurB
        or Attachment.PostAccumA or Attachment.PostAccumB;
    public static bool LinearSampling(Attachment slot) => slot is Attachment.FilterA or Attachment.FilterB;

    public static Extent LogicalExtent => new(320,180);
    public static Extent AttachmentExtent(Attachment image,Extent application) => image switch
    {
        Attachment.ProxyPrevious or Attachment.ProxyHistory or Attachment.ProxyWorking or Attachment.FeedbackSample or Attachment.MenuSource or Attachment.Mask or Attachment.FireworkMask => LogicalExtent,
        _ => application
    };
}
