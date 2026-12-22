using System.Collections.ObjectModel;
using System.Numerics;
using KenomaGMK.Graphics;
using KenomaGMK.Graphics.Scene;
using KenomaGMK.Runtime.Definitions;
using KenomaGMK.Runtime.Profiles;

namespace KenomaGMK.Runtime.Effects;

/// <summary>统一构造 NativeShaderPass、房间 FX 图层链及合成渲染策略，供离线与实时宿主共用。</summary>
public static class RoomEffectEvaluator
{
    public static void PopulateNoiseSamplerMetadata(MaterialUniforms uniforms, IReadOnlyDictionary<string, string> samplers)
    {
        foreach (var sampler in samplers)
        {
            double extent = sampler.Value switch
            {
                "_filter_heathaze_noise_sprite" => 64,
                "_filter_underwater_noise_sprite" => 256,
                "_filter_old_film_texture" => 64,
                "_filter_large_blur_noise" => 32,
                "_filter_zoom_blur_noise" => 64,
                _ => 0
            };
            if (extent > 0)
            {
                uniforms[sampler.Key + "TexelSize"] = [1 / extent, 1 / extent];
                uniforms[sampler.Key + "Dimensions"] = [extent, extent];
            }
        }
    }

    public static NativeShaderPass ToShaderPass(EvaluatedMaterial material) =>
        new(material.Shader,
            new ReadOnlyDictionary<string, double[]>(material.Uniforms),
            new ReadOnlyDictionary<string, string>(new Dictionary<string, string>(material.Samplers, StringComparer.Ordinal)),
            material.LinearSamplers.Count == 0 ? material.Samplers.Keys.ToArray() : material.LinearSamplers,
            material.ClampSamplers);

    public static NativeShaderPass ToShaderPass(GimmickShaderMode mode, Func<GimmickScalar, double> scalar)
    {
        var material = FrameBinding.EvaluateMaterial(mode, scalar);
        return new(material.Shader, material.Uniforms, material.Samplers, material.LinearSamplers, material.ClampSamplers);
    }

    /// <summary>Evaluate uniforms with one source color convention. The recolor script passes
    /// GameMaker color_get_* byte components, not normalized shader vertex tint channels.</summary>
    public static RoomMaterial EvaluateLayer(GameFxProfile.Layer layer, double seconds, bool customObject,
        bool nonBaseEffects, bool nativeColors, bool useRecolorTint, Func<string,double> readMod)
    {
        Vector4? tint = null;
        if (layer.Name == "FX_red" && (customObject || useRecolorTint))
        {
            var c = Color.Hsv((float)readMod("curcolor") / 255, 1);
            tint = new(c.R * 255, c.G * 255, c.B * 255, c.A);
        }
        return RoomMaterial.Evaluate(layer, seconds, new(customObject, nonBaseEffects, nativeColors, tint),
            (name, fallback) => { double value=readMod(name); return double.IsFinite(value)?value:fallback; });
    }

    /// <summary>根据房间 FX 目录求值内置房间层与终止 Posterize pass；返回是否找到对应房间配置。</summary>
    public static bool AppendRoomEffects(
        List<NativeRoomLayerFrame> output,
        string roomPresetOrName,
        GimmickDefinition? definition,
        bool customObject,
        double timeMs,
        Func<string, double> readMod,
        out NativeShaderPass? terminal,
        bool includeSequenceEffects = false, bool nonBaseEffects = true)
    {
        terminal = null;
        string roomName = GameFxProfile.ResolveRoomProfileName(roomPresetOrName);
        bool resolved = GameFxProfile.TryFindBuiltInRoom(roomName, out var profile);
        var declared = profile?.Layers.FirstOrDefault(l => l.Name == CommonPostOrder.PosterizeLayer);
        if (definition?.UseCommonPostProcessing != false && declared == null &&
            CommonPostOrder.ResolvePosterize(customObject, null, readMod("fx_posterize_vis")) == CommonPostOrder.PosterizePass.AfterShaderFallback)
        {
            terminal = BuiltinMaterial.Quantize(readMod("fx_posterize"));
        }
        // An explicit empty room profile is a resolved choice, not a missing catalog that should run stock filters.
        if (roomPresetOrName == "none") return true;
        if (!resolved || profile == null) return false;

        double seconds = timeMs / 1000.0;
        bool nativeColors = definition?.UseNativeColorControls ?? definition?.CompleteObject == true;
        foreach (var layer in profile.Layers.OrderByDescending(l => l.Depth))
        {
            if (!includeSequenceEffects && definition?.Sequence is { } sequence
                && sequence.BackgroundLayers.Any(p => p.Value == layer.Name && sequence.Sprites.ContainsKey(p.Key)))
                continue;
            if (!layer.Enabled || output.Any(l => l.Name == layer.Name)
                || layer.Depth < 0 && definition?.UseCommonPostProcessing == false)
                continue;

            bool active = RoomVisibility.Active(layer.Name, layer.Enabled, layer.Visible, layer.Depth,
                layer.VisibilityMod, customObject, nonBaseEffects, nativeColors, false, readMod, tolerance: 0);
            if (!active) continue;

            var material = EvaluateLayer(layer, seconds, customObject, nonBaseEffects, nativeColors,
                definition?.UseRecolorTint == true, readMod);
            PopulateNoiseSamplerMetadata(material.Uniforms, material.Samplers);
            var pass = new NativeShaderPass(
                material.Shader,
                new ReadOnlyDictionary<string, double[]>(material.Uniforms),
                new ReadOnlyDictionary<string, string>(material.Samplers),
                material.Samplers.Keys.ToArray(),
                []);

            if (layer == declared && CommonPostOrder.ResolvePosterize(customObject, layer.Depth < 0 && active, 0) == CommonPostOrder.PosterizePass.AfterShaderRoom)
            {
                terminal = pass;
                continue;
            }
            output.Add(new(layer.Name, null, layer.Depth, Vector2.Zero, 1, 0, 0xFFFFFF, false, false, false, true, pass){FilterBand=RoomFilterOrder.Band(layer.Name,layer.Depth)});
        }
        return true;
    }

    // Draw End samples the live switch (Starcrashers), not just the Create value.
    public static bool FeedbackBeforePost(GimmickDefinition? definition, Func<string, double> readMod) =>
        definition is { HudBeforePost: true } &&
        (definition.HudAfterPostWhenPositive is not { } gate || readMod(gate) <= 0);

    // 6222: drawInGui controls placement only. The paired track/UI intro
    // clears global.fade_in_track at the first callback's scheduled end.
    internal static (bool Enabled, GimmickCallbackFade? Intro) FeedbackFade(
        GimmickDefinition? definition, string? room, bool packLoaded)
    {
        if (definition == null || definition.FadeInTrack == false) return (false, null);
        if (definition.CallbackFades.TryGetValue("uialpha", out var ui)
            && definition.CallbackFades.TryGetValue("bgalph", out var track)
            && ui.Callback == track.Callback && ui.RestartUntilInitialCompletion
            && (!ui.RequireResourcePack || packLoaded)
            && (ui.RequireResourceRoom == null || ui.RequireResourceRoom == room))
            return (true, ui);
        return (definition.FadeInTrack ?? definition.HasBehavior("crt-console"), null);
    }

    public static NativeRenderPolicy BuildPolicy(
        GimmickDefinition? definition,
        string objectName,
        string resolvedRoom,
        KenomaGMK.Graphics.Scene.RenderPipeline.ProxyBoundary placement,
        bool roomFxResolved,
        Func<string, double> readMod)
    {
        if (definition == null)
        {
            return new()
            {
                RoomFxProfileResolved = roomFxResolved,
                ProxyBoundary = placement
            };
        }
        var (fadeFeedback, intro) = FeedbackFade(definition, resolvedRoom, packLoaded: false);
        return new()
        {
            ApplyMask = definition.HasBehavior("masked-starfield"),
            RoomFxProfileResolved = roomFxResolved,
            SceneComposite = definition.SceneComposite,
            CompositeAfterGui = definition.CompositeAfterGui,
            CompositeSource = definition.CompositeSource,
            ProxyBoundary = placement,
            AmbientParticles = definition.AmbientParticles,
            DisableJacketMultiply = definition.DisableJacketMultiply,
            FadeFeedbackWithUiAlpha = fadeFeedback,
            FeedbackFadeEnd = intro == null ? null : (intro.Callback, intro.Duration * 1000),
            HudBeforePost = FeedbackBeforePost(definition, readMod),
            UseCommonPostProcessing = definition.UseCommonPostProcessing,
            UseNativeColorControls = definition.UseNativeColorControls ?? true,
            UseCommonWhiteFlash = definition.UseCommonWhiteFlash,
            ClearProxyFooter = definition.ClearProxyFooter,
            ApplicationProxyUsesUnfilteredSource = definition.ApplicationProxyUsesUnfilteredSource,
            PostAfterApplicationProxy = definition.PostAfterApplicationProxy,
            BurstAfterJacket = definition.BurstAfterJacket,
            UseRecolorTint = definition.UseRecolorTint,
            ReplaceJudgmentOverlay = definition.ReplaceJudgmentOverlay
        };
    }
}
