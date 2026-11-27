using System.Runtime.InteropServices;

namespace KenomaGMK.SDL3;

internal static class PipelineTypes
{
    // SDL_gpu.h 顺序布局，包含原生枚举宽度与保留字节。
    [StructLayout(LayoutKind.Sequential)]
    internal struct GPUVertexBufferDescription
    {
        /// <summary>顶点缓冲区绑定槽位。</summary>
        public uint slot;
        /// <summary>相邻元素起点间隔的字节数。</summary>
        public uint pitch;
        /// <summary>按顶点索引或实例索引推进。</summary>
        public uint input_rate;
        /// <summary>SDL 保留字段，须为 0。</summary>
        public uint instance_step_rate;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct GPUVertexAttribute
    {
        /// <summary>shader 输入位置索引。</summary>
        public uint location;
        /// <summary>存放本属性的顶点缓冲区槽位。</summary>
        public uint buffer_slot;
        /// <summary>属性元素的大小和数据类型。</summary>
        public uint format;
        /// <summary>属性相对于顶点元素起点的字节偏移。</summary>
        public uint offset;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct GPUVertexInputState
    {
        /// <summary>顶点缓冲区描述数组的首地址。</summary>
        public nint vertex_buffer_descriptions;
        /// <summary>缓冲区描述的元素数。</summary>
        public uint num_vertex_buffers;
        /// <summary>顶点属性描述数组的首地址。</summary>
        public nint vertex_attributes;
        /// <summary>属性描述的元素数。</summary>
        public uint num_vertex_attributes;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct GPUStencilOpState
    {
        /// <summary>模板测试失败时执行的操作。</summary>
        public uint fail_op;
        /// <summary>模板和深度测试均通过时执行的操作。</summary>
        public uint pass_op;
        /// <summary>模板通过而深度测试失败时执行的操作。</summary>
        public uint depth_fail_op;
        /// <summary>模板测试使用的比较运算。</summary>
        public uint compare_op;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct GPUColorTargetBlendState
    {
        /// <summary>源 RGB 分量的混合因子。</summary>
        public uint src_color_blendfactor;
        /// <summary>目标 RGB 分量的混合因子。</summary>
        public uint dst_color_blendfactor;
        /// <summary>RGB 分量的合并运算。</summary>
        public uint color_blend_op;
        /// <summary>源 alpha 的混合因子。</summary>
        public uint src_alpha_blendfactor;
        /// <summary>目标 alpha 的混合因子。</summary>
        public uint dst_alpha_blendfactor;
        /// <summary>alpha 分量的合并运算。</summary>
        public uint alpha_blend_op;
        /// <summary>允许写入的 RGBA 通道位掩码。</summary>
        public byte color_write_mask;
        /// <summary>是否启用颜色混合。</summary>
        public byte enable_blend;
        /// <summary>是否应用通道写入掩码。</summary>
        public byte enable_color_write_mask;
        /// <summary>维持原生结构布局的填充字节。</summary>
        public byte padding1;
        /// <summary>维持原生结构布局的填充字节。</summary>
        public byte padding2;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct GPURasterizerState
    {
        /// <summary>多边形的填充或线框模式。</summary>
        public uint fill_mode;
        /// <summary>按三角形朝向选择的剔除模式。</summary>
        public uint cull_mode;
        /// <summary>用于判定正面的顶点绕序。</summary>
        public uint front_face;
        /// <summary>片元深度偏移的常量系数。</summary>
        public float depth_bias_constant_factor;
        /// <summary>片元深度偏移的限幅值。</summary>
        public float depth_bias_clamp;
        /// <summary>按斜率计算深度偏移的系数。</summary>
        public float depth_bias_slope_factor;
        /// <summary>是否启用片元深度偏移。</summary>
        public byte enable_depth_bias;
        /// <summary>启用时裁剪深度，禁用时钳制深度。</summary>
        public byte enable_depth_clip;
        /// <summary>维持原生结构布局的填充字节。</summary>
        public byte padding1;
        /// <summary>维持原生结构布局的填充字节。</summary>
        public byte padding2;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct GPUMultisampleState
    {
        /// <summary>光栅化使用的多重采样数枚举。</summary>
        public uint sample_count;
        /// <summary>SDL 保留字段，须为 0。</summary>
        public uint sample_mask;
        /// <summary>SDL 保留开关，须为 0。</summary>
        public byte enable_mask;
        /// <summary>是否根据 alpha 生成采样覆盖掩码。</summary>
        public byte enable_alpha_to_coverage;
        /// <summary>维持原生结构布局的填充字节。</summary>
        public byte padding2;
        /// <summary>维持原生结构布局的填充字节。</summary>
        public byte padding3;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct GPUDepthStencilState
    {
        /// <summary>深度测试使用的比较运算。</summary>
        public uint compare_op;
        /// <summary>背面三角形的模板操作。</summary>
        public GPUStencilOpState back_stencil_state;
        /// <summary>正面三角形的模板操作。</summary>
        public GPUStencilOpState front_stencil_state;
        /// <summary>参与模板比较的位。</summary>
        public byte compare_mask;
        /// <summary>模板更新允许写入的位。</summary>
        public byte write_mask;
        /// <summary>是否执行深度测试。</summary>
        public byte enable_depth_test;
        /// <summary>是否在启用深度测试时写入深度。</summary>
        public byte enable_depth_write;
        /// <summary>是否执行模板测试。</summary>
        public byte enable_stencil_test;
        /// <summary>维持原生结构布局的填充字节。</summary>
        public byte padding1;
        /// <summary>维持原生结构布局的填充字节。</summary>
        public byte padding2;
        /// <summary>维持原生结构布局的填充字节。</summary>
        public byte padding3;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct GPUColorTargetDescription
    {
        /// <summary>作为颜色附件的纹理像素格式。</summary>
        public uint format;
        /// <summary>该附件的颜色混合配置。</summary>
        public GPUColorTargetBlendState blend_state;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct GPUGraphicsPipelineTargetInfo
    {
        /// <summary>颜色附件描述数组的首地址。</summary>
        public nint color_target_descriptions;
        /// <summary>颜色附件描述的元素数。</summary>
        public uint num_color_targets;
        /// <summary>使用深度模板附件时的像素格式。</summary>
        public uint depth_stencil_format;
        /// <summary>管线是否使用深度模板附件。</summary>
        public byte has_depth_stencil_target;
        /// <summary>维持原生结构布局的填充字节。</summary>
        public byte padding1;
        /// <summary>维持原生结构布局的填充字节。</summary>
        public byte padding2;
        /// <summary>维持原生结构布局的填充字节。</summary>
        public byte padding3;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct GPUGraphicsPipelineCreateInfo
    {
        /// <summary>管线使用的顶点 shader。</summary>
        public nint vertex_shader;
        /// <summary>管线使用的片元 shader。</summary>
        public nint fragment_shader;
        /// <summary>顶点缓冲区和属性布局。</summary>
        public GPUVertexInputState vertex_input_state;
        /// <summary>顶点构成图元的拓扑类型。</summary>
        public uint primitive_type;
        /// <summary>剔除、填充和深度偏移配置。</summary>
        public GPURasterizerState rasterizer_state;
        /// <summary>多重采样配置。</summary>
        public GPUMultisampleState multisample_state;
        /// <summary>深度与模板测试配置。</summary>
        public GPUDepthStencilState depth_stencil_state;
        /// <summary>渲染附件的格式与混合规则。</summary>
        public GPUGraphicsPipelineTargetInfo target_info;
        /// <summary>扩展属性的 SDL_PropertiesID，无扩展时为 0。</summary>
        public uint props;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct GPUBufferBinding
    {
        /// <summary>要绑定的 GPU 缓冲区。</summary>
        public nint buffer;
        /// <summary>绑定区间首字节在缓冲区内的偏移。</summary>
        public uint offset;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct GPUTextureSamplerBinding
    {
        /// <summary>以 SAMPLER 用途创建的纹理。</summary>
        public nint texture;
        /// <summary>与纹理配对的采样器。</summary>
        public nint sampler;
    }
}
