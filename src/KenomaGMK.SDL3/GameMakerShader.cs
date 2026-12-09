using System;
using System.Collections.Generic;
using System.IO;
using System.Text.RegularExpressions;

namespace KenomaGMK.SDL3;

/// <summary>在加载期适配 KG 已支持的 GameMaker GLSL 片段源码。</summary>
public static class GameMakerShader
{
    /// <summary>发现 KG 使用的 .frag/.fsh 文件。GameMaker 同目录导出多语言变体时，仅跳过有 GLSL ES 对应件的 HLSL9_Fragment.frag。</summary>
    public static IEnumerable<string> EnumerateFragments(string directory)
    {
        foreach (string path in Directory.EnumerateFiles(directory, "*", SearchOption.AllDirectories))
        {
            string extension = Path.GetExtension(path);
            if (!extension.Equals(".frag", StringComparison.OrdinalIgnoreCase) &&
                !extension.Equals(".fsh", StringComparison.OrdinalIgnoreCase)) continue;
            if (Path.GetFileName(path) == "HLSL9_Fragment.frag" &&
                File.Exists(Path.Combine(Path.GetDirectoryName(path)!, "GLSL_ES_Fragment.frag"))) continue;
            yield return path;
        }
    }

    /// <summary>仅转换 GameMaker GLSL 接口及已存在的零除防护，不重写原滤镜公式。</summary>
    /// <param name="source">来源 GML shader 文本。</param>
    /// <returns>适配渲染后端的 shader 源码。</returns>
    public static string AdaptGml(string source)
    {
        // GameMaker ES shader 可将 sample 用作局部变量，桌面 GLSL 将其保留作插值限定符，改名时须保留表达式语义。
        if (Regex.IsMatch(source, @"\bvec[234]\s+sample\b")) source = Regex.Replace(source, @"\bsample\b", "kg_sample");
        source = Regex.Replace(source, @"(?m)^\s*#version[^\r\n]*", "");
        source = Regex.Replace(source, @"precision\s+\w+\s+\w+\s*;", "");
        source = source.Replace("#define LOWPREC lowp", "#define LOWPREC").Replace("varying ", "in ").Replace("texture2D(",
            "texture(").Replace("gl_FragColor", "fragColor");
        // 看着像魔改，实际必须保留：把这个除数取绝对值并夹到 1e-6 以上，
        // 否则 distort 滤镜会在其中一个后端产生 NaN（另一个后端不会）。
        source = source.Replace("((g_Distort1Amount + g_Distort2Amount) * 0.5)", "max(abs((g_Distort1Amount + g_Distort2Amount) * 0.5), 0.000001)");
        // 某些宿主随附的桌面 GLSL 已声明输出；重复声明会使原离线烘焙中止。
        string declarations = Regex.Replace(source, @"/\*[\s\S]*?\*/|//[^\r\n]*", "");
        // The stock stripes shader declares an unused varying with no matching vertex output.
        // Do not fabricate a binding for shaders which actually consume it.
        if (Regex.Matches(declarations,@"\bv_vPosition\b").Count == 1)
            source = Regex.Replace(source,@"\bin\s+vec2\s+v_vPosition\s*;","");
        bool hasOutput = Regex.IsMatch(declarations, @"\bout\s+vec4\s+fragColor\s*;");
        return (hasOutput ? "#version 450\n" : "#version 450\nout vec4 fragColor;\n") + source;
    }
}
