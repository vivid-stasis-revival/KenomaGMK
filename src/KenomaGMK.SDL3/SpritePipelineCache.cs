#nullable enable
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using KenomaGMK.Graphics;
using static KenomaGMK.SDL3.PipelineTypes;

namespace KenomaGMK.SDL3;

/// <summary>为指定 shader 对缓存单采样三角形管线。设备及 shader 均为借用；请在渲染线程先释放缓存，再释放它们。</summary>
public sealed unsafe class SpritePipelineCache : IDisposable
{
    private readonly nint device, vertex, fragment;
    private readonly VertexLayout layout;
    private readonly bool depthClip;
    private readonly ShaderLibrary? library;
    private readonly bool builtIn;
    private readonly Func<bool>? startupComplete;
    private readonly Dictionary<ProxyPipelineDescription, nint> cache = new();
    private bool disposed;

    /// <summary>当前缓存中已创建的唯一管线数量。</summary>
    public int Count => cache.Count;

    /// <summary>绑定已有 shader 对和固定的顶点布局。此步骤不创建管线。</summary>
    /// <param name="device">宿主创建的 SDL_GPUDevice。</param>
    /// <param name="vertex">属于同一设备的顶点 shader。</param>
    /// <param name="fragment">属于同一设备的片段 shader。</param>
    /// <param name="instanceLayout">启用 KG 的四组 float4 实例属性；否则为 position、uv、color 三个顶点属性。</param>
    /// <param name="depthClip">SDL 管线的深度裁剪开关。</param>
    public SpritePipelineCache(nint device, nint vertex, nint fragment, bool instanceLayout, bool depthClip,
        ShaderLibrary? library = null, bool builtIn = true, Func<bool>? startupComplete = null,bool procedural = false)
    {
        if (device == 0 || vertex == 0 || fragment == 0) throw new ArgumentException("设备和两个 shader 句柄必须有效。");
        this.device = device;
        this.vertex = vertex;
        this.fragment = fragment;
        layout = procedural ? VertexLayout.Procedural : instanceLayout ? VertexLayout.InstanceQuads : VertexLayout.Sprite;
        this.depthClip = depthClip;
        this.library = library;
        this.builtIn = builtIn;
        this.startupComplete = startupComplete;
    }

    /// <summary>返回借用的管线句柄；相同描述复用同一管线直到缓存释放。</summary>
    public nint Prepare(ProxyPipelineDescription description)
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        if (description.TextureFormat == 0)
            throw new ArgumentOutOfRangeException(nameof(description));
        if (cache.TryGetValue(description, out var pipeline))
        {
            library?.RecordPipelineCacheHit();
            return pipeline;
        }

        pipeline=DrawPipeline.Create(device,vertex,fragment,layout,description.VertexStride,
            description.TextureFormat,new(true,description.Source,description.Destination)
            { Equation = description.Equation, MatchAlpha = description.MatchAlpha },depthClip);
        cache.Add(description, pipeline);
        library?.RecordPipelineCreation(library.Options.Mode == ShaderCompilationMode.OnDemand,
            builtIn: builtIn, unexpected: startupComplete?.Invoke() == true);
        return pipeline;
    }

    /// <summary>释放缓存创建的所有管线，允许重复调用。</summary>
    public void Dispose()
    {
        if (disposed) return;
        foreach (var pipeline in cache.Values) SDL_ReleaseGPUGraphicsPipeline(device, pipeline);
        cache.Clear();
        disposed = true;
    }

    [DllImport(SdlLibrary.Name, CallingConvention = CallingConvention.Cdecl)]
    private static extern void SDL_ReleaseGPUGraphicsPipeline(nint device, nint pipeline);
}
