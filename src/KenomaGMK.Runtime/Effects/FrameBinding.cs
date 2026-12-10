using ProxyBoundary = KenomaGMK.Graphics.Scene.RenderPipeline.ProxyBoundary;
using System.Collections.ObjectModel;
using KenomaGMK.Runtime.Definitions;

namespace KenomaGMK.Runtime.Effects;

/// <summary>已求值但尚未绑定 GPU 句柄的公共全屏材质描述。</summary>
public sealed record EvaluatedMaterial(
    string Shader,
    MaterialUniforms Uniforms,
    IReadOnlyDictionary<string, string> Samplers,
    IReadOnlyList<string> LinearSamplers,
    IReadOnlyList<string> ClampSamplers);

public static class FrameBinding
{
    static readonly IReadOnlyDictionary<string, string> CustomMainSamplers =
        new ReadOnlyDictionary<string, string>(new Dictionary<string, string>(StringComparer.Ordinal)
        {
            [CustomMaterial.NoiseSampler] = CustomMaterial.NoiseSprite
        });

    public static ProxyBoundary PlaceProxy(string objectName, int proxyCount, bool hasEvents, GimmickDefinition? definition)
    {
        if (definition?.DisableProxy == true) return ProxyBoundary.None;
        if (definition?.ApplicationProxy == true && (definition.AlwaysApplicationProxy || proxyCount > 0 && hasEvents))
            return ProxyBoundary.AfterRoom;
        if (!hasEvents || proxyCount <= 0) return ProxyBoundary.None;
        return objectName is "obj_base_gimmick" or "obj_custom_gimmick" ? ProxyBoundary.BeforeRoom : ProxyBoundary.Field;
    }

    // GameMaker switch compares the selector value, not its truncated integer.
    public static bool SelectMode(GimmickDefinition definition, double selector, out GimmickShaderMode? mode)
    {
        mode = null;
        return definition.PostModes.Count == 0 || double.IsFinite(selector) && selector == Math.Truncate(selector) &&
            selector >= int.MinValue && selector <= int.MaxValue && definition.PostModes.TryGetValue((int)selector, out mode);
    }

    public static MaterialUniforms Evaluate(GimmickShaderMode mode, Func<GimmickScalar, double> scalar)
    {
        var uniforms = new MaterialUniforms();
        foreach (var (name, lanes) in mode.Uniforms) uniforms[name] = Array.ConvertAll(lanes, x => scalar(x));
        return uniforms;
    }

    public static EvaluatedMaterial EvaluateMaterial(GimmickShaderMode mode, Func<GimmickScalar, double> scalar) =>
        new(mode.Shader, Evaluate(mode, scalar), new ReadOnlyDictionary<string, string>(mode.Samplers),
            mode.LinearSamplers, mode.ClampSamplers);

    public static EvaluatedMaterial EvaluateCustomMain(double seconds, Func<string, double> mod)
    {
        var uniforms = new MaterialUniforms();
        CustomMaterial.Evaluate(seconds, mod, uniforms);
        return new(CustomMaterial.Shader, uniforms, CustomMainSamplers, [], []);
    }

    /// <summary>统一求值对象后处理材质链（原生 PostModes + PostPasses 或自制谱/编辑器主材质）。</summary>
    public static EvaluatedMaterial[] EvaluatePostMaterials(
        string objectName,
        GimmickDefinition? definition,
        bool effectsEnabled,
        double seconds,
        Func<string, double> mod,
        Func<GimmickScalar, double> scalar,
        out string? invalidModeMod,
        bool includeCustomWhenNeutral = false)
    {
        invalidModeMod = null;
        if (!effectsEnabled) return [];
        if (objectName == "obj_custom_gimmick")
            return [EvaluateCustomMain(seconds, mod)];
        if (definition is { } d && (d.PostModes.Count != 0 || d.PostPasses.Count != 0))
        {
            if (!SelectMode(d, mod(d.PostModeMod), out var selectedMode))
            {
                invalidModeMod = d.PostModeMod;
                return [];
            }
            var list = new List<EvaluatedMaterial>(d.PostPasses.Count + (selectedMode != null ? 1 : 0));
            if (selectedMode != null) list.Add(EvaluateMaterial(selectedMode, scalar));
            foreach (var pass in d.PostPasses) list.Add(EvaluateMaterial(pass, scalar));
            return list.ToArray();
        }
        bool common = definition?.UseCommonPostProcessing ?? true;
        if (common && (definition == null || objectName == "obj_base_gimmick")
            && (includeCustomWhenNeutral || CustomMaterial.IsActive(mod)))
            return [EvaluateCustomMain(seconds, mod)];
        return [];
    }

    /// <summary>统一求值应用合成阶段（如 OLDTV 滤镜链）的材质序列。</summary>
    public static EvaluatedMaterial[] EvaluateCompositeMaterials(
        GimmickDefinition? definition,
        Func<GimmickScalar, double> scalar)
    {
        if (definition == null || definition.CompositePasses.Count == 0) return [];
        var result = new EvaluatedMaterial[definition.CompositePasses.Count];
        for (int i = 0; i < result.Length; i++)
            result[i] = EvaluateMaterial(definition.CompositePasses[i], scalar);
        return result;
    }
}
