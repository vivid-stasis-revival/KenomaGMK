using System;
using System.Collections.Generic;
using Uniform = KenomaGMK.SDL3.ShaderUniform;
// 保留 GLSL 运算表达式，只改写 uniform、sampler 和输入输出声明。

using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using static KenomaGMK.SDL3.ShaderTools;

namespace KenomaGMK.SDL3;

public static unsafe partial class ShaderSourceCompiler
{
    public sealed record Translation(
        string Entry,
        ShaderUniform[] Uniforms,
        string[] Samplers,
        string NativeSource,
        byte[] SpirV);

    /// <summary>Compile one adapted stage using the requested SDL target; iOS MSL is an explicit bake target.</summary>
    public static PackedShader Compile(string source,bool vertex,PackedShaderFormat format,ShaderLibrary library,bool iosMsl=false)
    {
        if (format == PackedShaderFormat.Dxil || format == PackedShaderFormat.Msl && !iosMsl)
        {
            var portable = Translate(source,vertex,PackedShaderFormat.SpirV);
            var output = library.Prepare(portable.SpirV,vertex?0u:1u,(uint)format,string.Join(",",portable.Samplers)+"/"+portable.Uniforms.Length);
            bool msl = format == PackedShaderFormat.Msl;
            return new(output.ToArray(),msl?"main0":"main",portable.Uniforms,portable.Samplers,
                msl?Encoding.UTF8.GetString(output.Span[..^1]):"",format);
        }
        var translated = Translate(source, vertex, format, iosMsl);
        byte[] code = format switch
        {
            PackedShaderFormat.SpirV => translated.SpirV,
            PackedShaderFormat.Msl => Encoding.UTF8.GetBytes(translated.NativeSource + "\0"),
            PackedShaderFormat.Dxbc => CompileDxbc(translated.NativeSource, vertex),
            _ => throw new InvalidOperationException($"Unsupported Kuroaki shader format: {format}")
        };

        return new(code,translated.Entry,translated.Uniforms,translated.Samplers,translated.NativeSource,format);
    }

    /// <summary>
    /// 先让 shaderc 展开宏，再枚举 uniform。采样器使用 set 0/2，参数块使用 set 1/3。
    /// Vulkan 直接保留最终 SPIR-V；Metal/D3D12 再经 SPIRV-Cross 转译。
    /// </summary>
    public static Translation Translate(string source, bool vertex, PackedShaderFormat format, bool iosMsl=false)
    {
        if (format is not (PackedShaderFormat.SpirV or PackedShaderFormat.Dxbc or PackedShaderFormat.Msl))
        {
            throw new PlatformNotSupportedException($"Unsupported Kuroaki shader translation format: {format}");
        }

        nint compiler = shaderc_compiler_initialize();
        if (compiler == 0)
        {
            throw new InvalidOperationException("Cannot initialize shaderc.");
        }

        try
        {
            source = Regex.Replace(source, @"(?m)^\s*#version[^\r\n]*", "");
            source = Encoding.UTF8.GetString(RunShaderc(compiler, "#version 450\n" + source, vertex, true));
            source = Regex.Replace(source, @"(?m)^\s*#(?:version|line)[^\r\n]*", "");
            // 先删掉注释再枚举 uniform，被注释掉的声明不应进入参数块。
            source = Regex.Replace(source, @"/\*.*?\*/|//[^\r\n]*", "", RegexOptions.Singleline);

            var uniforms = new List<Uniform>();
            var samplers = new List<string>();
            var members = new List<string>();
            var declarations = new StringBuilder();

            source = Regex.Replace(source, @"\buniform\s+(\w+)\s+([^;]+);", m =>
            {
                string type = m.Groups[1].Value;
                foreach (string item in m.Groups[2].Value.Split(','))
                {
                    string name = item.Trim();
                    var array = Regex.Match(name, @"^(\w+)\s*\[\s*(\d+)\s*\]$");
                    if (!Regex.IsMatch(name, @"^\w+$") && !(array.Success && type != "sampler2D"))
                    {
                        throw new InvalidOperationException("Unsupported GPU uniform declaration: " + m.Value);
                    }

                    if (type == "sampler2D")
                    {
                        samplers.Add(name);
                    }
                    else
                    {
                        if (type is not ("float" or "int" or "bool" or "vec2" or "vec3" or "vec4"))
                        {
                            throw new InvalidOperationException("Unsupported GPU uniform type: " + type);
                        }

                        int offset=checked(uniforms.Count*16);
                        members.Add($"layout(offset={offset}) {type} {name};");
                        if (!array.Success) uniforms.Add(new(name,type,offset));
                        else
                        {
                            int length=int.Parse(array.Groups[2].Value,System.Globalization.CultureInfo.InvariantCulture);
                            if (length<1 || length>1024-uniforms.Count) throw new InvalidOperationException("Unsupported uniform array length: "+name);
                            for(int i=0;i<length;i++) uniforms.Add(new($"{array.Groups[1].Value}[{i}]",type,offset+i*16));
                        }
                    }
                }

                return "";
            });

            // 显式固定 location，保证各后端都对得上共享顶点布局：v_vColour 固定 1，其余固定 0。
            source = Regex.Replace(
                source,
                @"(?<!\w)(in|out)\s+(vec[234])\s+(v_vTexcoord|v_vColour|fragColor)\s*;",
                m => $"layout(location={(m.Groups[3].Value == "v_vColour" ? 1 : 0)}) {m.Value}");

            for (int i = 0; i < samplers.Count; i++)
            {
                declarations.AppendLine(
                    $"layout(set={(vertex ? 0 : 2)}, binding={i}) uniform sampler2D {samplers[i]};");
            }

            if (uniforms.Count > 0)
            {
                declarations.AppendLine(
                    $"layout(std140, set={(vertex ? 1 : 3)}, binding=0) uniform Parameters {{");

                foreach (string member in members) declarations.AppendLine(member);

                declarations.AppendLine("};");
            }

            string portableSource = "#version 450\n" + declarations + source;

            // Vulkan 直接使用这份 SPIR-V。shaderc 的默认设置相当于关闭优化，
            // 拿来做转译没问题，但老 Vulkan GPU 跑大块 GameMaker 片元特效时代价太高。
            // 因此只优化最终的 Vulkan 字节码；Metal/D3D12 仍走原来的路径，
            // 产物与旧版本逐位一致。
            nint spirvOptions = 0;
            try
            {
                if (format == PackedShaderFormat.SpirV)
                {
                    spirvOptions = shaderc_compile_options_initialize();
                    if (spirvOptions == 0)
                    {
                        throw new InvalidOperationException("Cannot initialize Vulkan shader optimization options.");
                    }
                    // shaderc_optimization_level_performance = 2
                    shaderc_compile_options_set_optimization_level(spirvOptions, 2);
                }

                byte[] spirv = RunShaderc(compiler, portableSource, vertex, false, spirvOptions);

                if (format == PackedShaderFormat.SpirV)
                {
                    return new Translation(
                        "main",
                        uniforms.ToArray(),
                        samplers.ToArray(),
                        portableSource,
                        spirv);
                }

                bool metal = format == PackedShaderFormat.Msl;
                var (native, entry) = CrossCompile(
                    spirv,
                    vertex,
                    metal,
                    samplers.Count,
                    uniforms.Count > 0, iosMsl);

                return new Translation(
                    entry,
                    uniforms.ToArray(),
                    samplers.ToArray(),
                    native,
                    spirv);
            }
            finally
            {
                if (spirvOptions != 0)
                {
                    shaderc_compile_options_release(spirvOptions);
                }
            }
        }
        finally
        {
            shaderc_compiler_release(compiler);
        }
    }

    /// <summary>SPIRV-Cross 保留 shader 运算；返回前复制原生字符串，因为 finally 会销毁 context。</summary>
    static (string Source, string Entry) CrossCompile(byte[] spirv, bool vertex, bool metal, int samplers, bool uniforms,bool iosMsl)
    {
        if (spvc_context_create(out nint context) != 0)
        {
            throw new InvalidOperationException("Cannot initialize SPIRV-Cross.");
        }

        void Check(int result)
        {
            if (result != 0)
            {
                throw new InvalidOperationException(
                    "SPIRV-Cross: " + Marshal.PtrToStringUTF8(spvc_context_get_last_error_string(context)));
            }
        }

        try
        {
            // SAFETY: 固定 SPIR-V 数组，以 32 位字为单位传入解析器；context 管理解析结果的生命周期。
            fixed (byte* bytes = spirv)
            {
                Check(spvc_context_parse_spirv(context, (uint*)bytes, (nuint)spirv.Length / 4, out nint ir));
                // SPIRV-Cross 后端编号：3 = MSL，2 = HLSL。
                Check(spvc_context_create_compiler(context, metal ? 3 : 2, ir, 1, out nint compiler));
                Check(spvc_compiler_create_compiler_options(compiler, out nint options));
                // 选项键与取值：MSL_VERSION 定为 2.1.0（20100），HLSL_SHADER_MODEL 定为 5.1（51）。
                Check(spvc_compiler_options_set_uint(
                    options,
                    metal ? 0x8000011u : 0x400000du,
                    metal ? 20100u : 51u));
                if (metal && iosMsl)
                    Check(spvc_compiler_options_set_uint(options, 0x800001fu, 0)); // MSL_PLATFORM = iOS
                Check(spvc_compiler_install_compiler_options(compiler, options));

                if (metal)
                {
                    // SPIR-V 执行模型：0 = Vertex，4 = Fragment。
                    uint stage = vertex ? 0u : 4u;
                    for (uint i = 0; i < samplers; i++)
                    {
                        Check(spvc_compiler_msl_add_resource_binding(compiler, new MslBinding
                        {
                            stage = stage,
                            set = vertex ? 0u : 2u,
                            binding = i,
                            texture = i,
                            sampler = i
                        }));
                    }

                    if (uniforms)
                    {
                        Check(spvc_compiler_msl_add_resource_binding(compiler, new MslBinding
                        {
                            stage = stage,
                            set = vertex ? 1u : 3u,
                            buffer = 0
                        }));
                    }
                }

                Check(spvc_compiler_compile(compiler, out nint text));
                return (
                    Marshal.PtrToStringUTF8(text)!,
                    metal
                        ? Marshal.PtrToStringUTF8(
                            spvc_compiler_get_cleansed_entry_point_name(
                                compiler,
                                "main",
                                vertex ? 0u : 4u))!
                        : "main");
            }
        }
        finally
        {
            spvc_context_destroy(context);
        }
    }
}
