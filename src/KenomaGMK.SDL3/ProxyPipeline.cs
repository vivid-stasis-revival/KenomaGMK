using System;
using System.Numerics;
using static KenomaGMK.SDL3.PipelineTypes;
using System.Runtime.InteropServices;
using KenomaGMK.Graphics;

namespace KenomaGMK.SDL3;

/// <summary>管线缓存键包含混合方程及独立 alpha 策略。</summary>
/// <param name="TextureFormat">宿主颜色附件的 SDL_GPUTextureFormat 数值。</param>
/// <param name="VertexStride">顶点步长，字节。前 32 字节依次为位置 float2、UV float2 和颜色 float4。</param>
/// <param name="Source">源 RGB 混合因子。</param>
/// <param name="Destination">目标 RGB 混合因子。</param>
public readonly record struct ProxyPipelineDescription(uint TextureFormat, uint VertexStride = 32,
    BlendFactor Source = BlendFactor.SourceAlpha, BlendFactor Destination = BlendFactor.InverseSourceAlpha)
{
    public BlendEquation Equation { get; init; } = BlendEquation.Add;
    public bool MatchAlpha { get; init; }
}

/// <summary>Proxy 片段程序使用的四个连续 vec4。</summary>
/// <param name="WaveX">频率、周期、横向振幅（像素）和谱面时间参数。</param>
/// <param name="WaveY">频率、周期、纵向振幅（像素）和反预乘开关。</param>
/// <param name="MaskStart">上、下、左、右归一化遮罩边界。</param>
/// <param name="MaskFade">各边对应的归一化淡化距离。</param>
[StructLayout(LayoutKind.Sequential)]
public readonly record struct ProxyUniforms(Vector4 WaveX, Vector4 WaveY, Vector4 MaskStart, Vector4 MaskFade);

/// <summary>齐次投影顶点程序使用的三行 4×4 变换向量（X、Y、W）。</summary>
[StructLayout(LayoutKind.Sequential)]
public readonly record struct ProxyProjectionUniforms(Vector4 RowX, Vector4 RowY, Vector4 RowW)
{
    public static ProxyProjectionUniforms FromMatrix(in Matrix4x4 m) => new(
        new(m.M11, m.M21, m.M31, m.M41),
        new(m.M12, m.M22, m.M32, m.M42),
        new(m.M14, m.M24, m.M34, m.M44));
}

public sealed unsafe partial class ProxyShaders
{
    /// <summary>为 Proxy 预建或复用与目标描述匹配的管线，句柄由本对象释放。</summary>
    public nint PreparePipeline(ProxyPipelineDescription description) { EnsureReady(); return pipelines.Prepare(description); }

    /// <summary>为齐次透视 Proxy 预建或复用与目标描述匹配的管线，句柄由本对象释放。</summary>
    public nint PrepareProjectivePipeline(ProxyPipelineDescription description) { EnsureReady(); return projectivePipelines.Prepare(description); }

    /// <summary>向宿主已开启的渲染通道写入单次绘制，保留现有 viewport 与 scissor。宿主负责结束通道和提交命令。</summary>
    /// <param name="command">拥有该通道的 SDL_GPUCommandBuffer。</param>
    /// <param name="pass">目标格式及采样数与管线匹配的 SDL_GPURenderPass。</param>
    /// <param name="pipeline">用于该批次的管线描述。</param>
    /// <param name="vertices">宿主上传的 SDL_GPUBuffer，至少容纳所选顶点范围。</param>
    /// <param name="texture">以 SAMPLER 用途创建的输入纹理；不能是正在写入的附件。</param>
    /// <param name="sampler">宿主选定的 SDL_GPUSampler。</param>
    /// <param name="uniforms">当前批次的片段常量，在调用期间按值推入。</param>
    /// <param name="firstVertex">首顶点索引。</param>
    /// <param name="vertexCount">三角形列表的顶点数。</param>
    /// <param name="vertexOffset">顶点缓冲起始字节偏移。</param>
    public void Draw(nint command, nint pass, ProxyPipelineDescription pipeline, nint vertices,
        nint texture, nint sampler, in ProxyUniforms uniforms, uint firstVertex, uint vertexCount, uint vertexOffset = 0)
    {
        Bind(pass, pipeline, vertices, texture, sampler, vertexOffset);
        DrawBound(command, pass, uniforms, firstVertex, vertexCount);
    }

    /// <summary>向已开启的渲染通道写入单次齐次透视 Proxy 绘制，保留 W 分量至光栅化与透视 UV 插值。</summary>
    public void DrawProjective(nint command, nint pass, ProxyPipelineDescription pipeline, nint vertices,
        nint texture, nint sampler, in ProxyProjectionUniforms projection, in ProxyUniforms uniforms,
        uint firstVertex, uint vertexCount, uint vertexOffset = 0)
    {
        BindProjective(pass, pipeline, vertices, texture, sampler, vertexOffset);
        DrawProjectiveBound(command, pass, projection, uniforms, firstVertex, vertexCount);
    }

    /// <summary>为连续使用同一份顶点、纹理及采样器的 Proxy 批次绑定一次资源。</summary>
    /// <param name="pass">宿主已开启、与描述匹配的 render pass。</param>
    /// <param name="pipeline">已预热或将按需创建的单采样绘制管线。</param>
    /// <param name="vertices">同设备的顶点缓冲。</param>
    /// <param name="texture">源采样纹理；生命周期覆盖本次提交。</param>
    /// <param name="sampler">宿主提供的采样与寻址规则。</param>
    /// <param name="vertexOffset">顶点缓冲绑定字节偏移。</param>
    public void Bind(nint pass, ProxyPipelineDescription pipeline, nint vertices, nint texture, nint sampler, uint vertexOffset = 0)
    {
        BindCore(pass, PreparePipeline(pipeline), vertices, texture, sampler, vertexOffset);
    }

    /// <summary>绑定齐次透视 Proxy 管线、顶点缓冲及源采样器。</summary>
    public void BindProjective(nint pass, ProxyPipelineDescription pipeline, nint vertices, nint texture, nint sampler, uint vertexOffset = 0)
    {
        BindCore(pass, PrepareProjectivePipeline(pipeline), vertices, texture, sampler, vertexOffset);
    }

    private static void BindCore(nint pass, nint graphicsPipeline, nint vertices, nint texture, nint sampler, uint vertexOffset)
    {
        if (pass == 0 || vertices == 0 || texture == 0 || sampler == 0)
            throw new ArgumentException("绘制句柄必须有效且属于同一设备。");
        SDL_BindGPUGraphicsPipeline(pass, graphicsPipeline);
        GPUBufferBinding vb = new() { buffer = vertices, offset = vertexOffset };
        GPUTextureSamplerBinding image = new() { texture = texture, sampler = sampler };
        SDL_BindGPUVertexBuffers(pass, 0, &vb, 1);
        SDL_BindGPUFragmentSamplers(pass, 0, &image, 1);
    }

    /// <summary>在已 Bind 的宿主通道内更新 uniform 并追加绘制。仅将原始零周期替换为 0.0001，避免除零破坏纹理采样。</summary>
    /// <param name="command">包含当前通道的命令缓冲。</param>
    /// <param name="pass">已绑定 Proxy 管线、顶点及纹理的通道。</param>
    /// <param name="uniforms">本次绘制的片段 uniform 快照。</param>
    /// <param name="firstVertex">顶点缓冲中的起始索引。</param>
    /// <param name="vertexCount">本次读取的顶点数量。</param>
    public static void DrawBound(nint command, nint pass, in ProxyUniforms uniforms, uint firstVertex, uint vertexCount)
    {
        if (command == 0 || pass == 0) throw new ArgumentException("命令及通道句柄必须有效。");
        var waveX = uniforms.WaveX;
        var waveY = uniforms.WaveY;
        if (waveX.Y == 0) waveX.Y = .0001f;
        if (waveY.Y == 0) waveY.Y = .0001f;
        var parameters = new ProxyUniforms(waveX, waveY, uniforms.MaskStart, uniforms.MaskFade);
        SDL_PushGPUFragmentUniformData(command, 0, &parameters, (uint)sizeof(ProxyUniforms));
        SDL_DrawGPUPrimitives(pass, vertexCount, 1, firstVertex, 0);
    }

    /// <summary>在已 BindProjective 的通道内推入齐次投影矩阵与片段参数并绘制。</summary>
    public static void DrawProjectiveBound(nint command, nint pass, in ProxyProjectionUniforms projection,
        in ProxyUniforms uniforms, uint firstVertex, uint vertexCount)
    {
        if (command == 0 || pass == 0) throw new ArgumentException("命令及通道句柄必须有效。");
        var matrix = projection;
        SDL_PushGPUVertexUniformData(command, 0, &matrix, (uint)sizeof(ProxyProjectionUniforms));
        DrawBound(command, pass, uniforms, firstVertex, vertexCount);
    }

    [DllImport(SdlLibrary.Name, CallingConvention = CallingConvention.Cdecl)]
    private static extern void SDL_BindGPUGraphicsPipeline(nint pass, nint pipeline);
    [DllImport(SdlLibrary.Name, CallingConvention = CallingConvention.Cdecl)]
    private static extern void SDL_BindGPUVertexBuffers(nint pass, uint slot, GPUBufferBinding* bindings, uint count);
    [DllImport(SdlLibrary.Name, CallingConvention = CallingConvention.Cdecl)]
    private static extern void SDL_BindGPUFragmentSamplers(nint pass, uint slot, GPUTextureSamplerBinding* bindings, uint count);
    [DllImport(SdlLibrary.Name, CallingConvention = CallingConvention.Cdecl)]
    private static extern void SDL_PushGPUVertexUniformData(nint command, uint slot, void* data, uint size);
    [DllImport(SdlLibrary.Name, CallingConvention = CallingConvention.Cdecl)]
    private static extern void SDL_PushGPUFragmentUniformData(nint command, uint slot, void* data, uint size);
    [DllImport(SdlLibrary.Name, CallingConvention = CallingConvention.Cdecl)]
    private static extern void SDL_DrawGPUPrimitives(nint pass, uint vertices, uint instances, uint firstVertex, uint firstInstance);
}
