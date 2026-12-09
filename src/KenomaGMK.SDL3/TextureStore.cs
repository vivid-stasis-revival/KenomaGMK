using System;
using System.Collections.Generic;
using KenomaGMK.Graphics.Scene;

namespace KenomaGMK.SDL3;

/// <summary>Owns textures for an SDL device and records physical extents for blits and texel
/// uniforms. Swapchain and externally owned textures must never be inserted or released here.</summary>
public sealed class TextureStore(nint device,uint format) : IDisposable
{
    readonly Dictionary<nint,(Texture2D Texture,RenderPipeline.Extent Extent)> images=[];
    bool disposed;
    public nint Create(int width,int height,bool target)
    {
        ObjectDisposedException.ThrowIf(disposed,this);
        var texture=new Texture2D(device,width,height,format,target);
        try {images.Add(texture.Handle,(texture,new(width,height)));return texture.Handle;}
        catch {texture.Dispose();throw;}
    }
    public RenderPipeline.Extent ExtentOf(nint image)=>images[image].Extent;
    public void Release(nint image)
    {
        if(!images.Remove(image,out var owned))throw new InvalidOperationException("Texture is not owned by this device store.");
        owned.Texture.Dispose();
    }
    public void Dispose()
    {
        if(disposed)return;
        foreach(var owned in images.Values)owned.Texture.Dispose();
        images.Clear();disposed=true;
    }
}
