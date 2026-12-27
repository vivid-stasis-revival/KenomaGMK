using ProxyBoundary = KenomaGMK.Graphics.Scene.RenderPipeline.ProxyBoundary;
using Extent = KenomaGMK.Graphics.Scene.RenderPipeline.Extent;
using System.Collections.ObjectModel;
using KenomaGMK.Runtime.Behaviors;
using KenomaGMK.Runtime.Definitions;
using KenomaGMK.Runtime.Timeline;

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
    /// <summary>单个 Proxy Pass 所需的对象语义策略（自定义扩展、00 模式及底栏清除）。</summary>
    public readonly record struct ProxyPassPolicy(bool Custom, bool Mode00, bool ClearFooter);

    /// <summary>统一求值 Proxy Pass 的对象类别、mode00 与底栏遮罩策略。</summary>
    public static ProxyPassPolicy EvaluateProxyPass(string objectName, GimmickDefinition? definition) => new(
        Custom: objectName == "obj_custom_gimmick",
        Mode00: definition?.ProxyMode00 == true,
        ClearFooter: objectName is "obj_base_gimmick" or "obj_custom_gimmick"
            || definition is { ApplicationProxy: true, ClearProxyFooter: true });

    static readonly IReadOnlyDictionary<string, string> CustomMainSamplers =
        new ReadOnlyDictionary<string, string>(new Dictionary<string, string>(StringComparer.Ordinal)
        {
            [CustomMaterial.NoiseSampler] = CustomMaterial.NoiseSprite
        });

    public const bool DefaultDraw74Proxy = true;

    // A CGMK proxy with no HOM track still needs exact subframe presentation.
    public static bool UsesTemporalProxy(GimmickTimeline timeline, double seconds) =>
        !timeline.IsCustomGimmick || timeline.Tracks.ContainsKey(("hom", -1)) || timeline.Get("hom", seconds) != 0;

    public static ProxyBoundary PlaceProxy(string objectName, int proxyCount, bool hasEvents, GimmickDefinition? definition) =>
        PlaceProxy(objectName, proxyCount, hasEvents, definition, DefaultDraw74Proxy);

    public static ProxyBoundary PlaceProxy(string objectName, int proxyCount, bool hasEvents, GimmickDefinition? definition, bool draw74Proxy)
    {
        if (definition?.DisableProxy == true) return ProxyBoundary.None;
        if (definition?.ApplicationProxy == true && (definition.AlwaysApplicationProxy || proxyCount > 0 && hasEvents))
            return ProxyBoundary.AfterRoom;
        if (!hasEvents || proxyCount <= 0) return ProxyBoundary.None;
        if (objectName == "obj_custom_gimmick")
            return draw74Proxy ? ProxyBoundary.Draw74 : ProxyBoundary.BeforeRoom;
        return objectName == "obj_base_gimmick" ? ProxyBoundary.BeforeRoom : ProxyBoundary.Field;
    }

    /// <summary>Resolve the application surface before room drawing, independently of GUI presentation.</summary>
    public static (Extent Application, string? Composite) ResolveSurfaces(Extent source, Extent drawable,
        GimmickDefinition? definition, IReadOnlyList<CustomTimeline.Callback> events, double time,
        ProxyBoundary proxy, bool effects) =>
        ResolveSurfaces(
            source,
            drawable,
            definition,
            compositeLifecycleAlive: definition != null && GimmickLifecycle.At(definition.CompositeLifecycle, events, time),
            proxy,
            effects);

    /// <summary>按已求值的合成生命周期布尔值解析应用层网格与活动合成模式（供实时步进宿主与离线宿主共用）。</summary>
    public static (Extent Application, string? Composite) ResolveSurfaces(
        Extent source,
        Extent drawable,
        GimmickDefinition? definition,
        bool compositeLifecycleAlive,
        ProxyBoundary proxy,
        bool effects) =>
        ResolveSurfaces(
            source,
            drawable,
            definition?.SceneComposite,
            definition?.CompositeAfterGui == true,
            definition?.CompositeSource ?? "final",
            compositeLifecycleAlive,
            proxy,
            effects);

    /// <summary>无 <see cref="GimmickDefinition"/> 对象依赖的底层合成网格解析重载（供渲染后端直接消费已编译策略）。</summary>
    public static (Extent Application, string? Composite) ResolveSurfaces(
        Extent source,
        Extent drawable,
        string? sceneComposite,
        bool compositeAfterGui,
        string? compositeSource,
        bool compositeLifecycleAlive,
        ProxyBoundary proxy,
        bool effects)
    {
        if (!effects || sceneComposite is not { } composite ||
            (composite == "desktop" && KenomaGMK.Graphics.Scene.RenderPipeline.UsesApplicationProxy(proxy)) ||
            !compositeLifecycleAlive)
            return (source, null);

        // 6222 scr_OLDTVFilter_Setup calls maximize_resolution before allocating its
        // application-sized buffers. Shader CleanUp resets it; seeking must do the same.
        if (composite == "filter-chain" && compositeAfterGui && compositeSource == "application")
            return (KenomaGMK.Graphics.Scene.RenderPipeline.DrawableExtent(source, drawable), composite);
        return (source, composite);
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
        new(mode.Shader, Evaluate(mode, scalar), new ReadOnlyDictionary<string, string>(mode.ResolvedSamplers ?? mode.Samplers),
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
        bool includeCustomWhenNeutral = false) =>
        EvaluatePostMaterials(objectName, definition, effectsEnabled, seconds, mod, scalar,
            out invalidModeMod, out _, includeCustomWhenNeutral);

    internal static EvaluatedMaterial[] EvaluatePostMaterials(string objectName,
        GimmickDefinition? definition, bool effectsEnabled, double seconds,
        Func<string,double> mod, Func<GimmickScalar,double> scalar, out string? invalidModeMod,
        out GimmickShaderMode? selectedMode, bool includeCustomWhenNeutral)
    {
        selectedMode = null;
        invalidModeMod = null;
        if (!effectsEnabled) return [];
        if (objectName == "obj_custom_gimmick")
            return [EvaluateCustomMain(seconds, mod)];
        if (definition is { } d && (d.PostModes.Count != 0 || d.PostPasses.Count != 0))
        {
            if (!SelectMode(d, mod(d.PostModeMod), out selectedMode))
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
