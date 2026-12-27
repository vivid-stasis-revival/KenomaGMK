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

    static readonly IReadOnlyDictionary<string, string> EmptySamplers =
        new ReadOnlyDictionary<string, string>(new Dictionary<string, string>(StringComparer.Ordinal));
    static readonly IReadOnlyDictionary<string, string> LargeBlurSamplers =
        new ReadOnlyDictionary<string, string>(new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["g_NoiseTexture"] = "_filter_large_blur_noise"
        });
    static readonly IReadOnlyDictionary<string, string> UnderwaterSamplers =
        new ReadOnlyDictionary<string, string>(new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["g_DistortTexture"] = "_filter_underwater_noise_sprite"
        });
    static readonly string[] UnderwaterLinearSamplers = ["g_DistortTexture"];
    static readonly string[] LargeBlurLinearSamplers = ["g_NoiseTexture"];

    public static NativeShaderPass ToShaderPass(EvaluatedMaterial material) =>
        new(material.Shader,
            new ReadOnlyDictionary<string, double[]>(material.Uniforms),
            new ReadOnlyDictionary<string, string>(new Dictionary<string, string>(material.Samplers, StringComparer.Ordinal)),
            material.LinearSamplers,
            material.ClampSamplers);

    public static NativeShaderPass ToShaderPass(GimmickShaderMode mode, Func<GimmickScalar, double> scalar)
    {
        var material = FrameBinding.EvaluateMaterial(mode, scalar);
        return new(material.Shader, material.Uniforms, material.Samplers, material.LinearSamplers, material.ClampSamplers);
    }

    public static NativeShaderPass BuildLayerPass(GameFxProfile.Layer layer, double seconds, bool customObject,
        bool nonBaseEffects, bool nativeColors, bool useRecolorTint, Func<string, double> readMod,
        bool scalarHeatScale = false)
    {
        var material = EvaluateLayer(layer, seconds, customObject, nonBaseEffects, nativeColors, useRecolorTint, readMod);
        PopulateNoiseSamplerMetadata(material.Uniforms, material.Samplers);
        if (scalarHeatScale && layer.Name == "LBG" && layer.Filter == "_filter_heathaze")
        {
            // CGMK 1.15 writes scalars to both vec2 scales. On the 6222 Mac runner
            // both uniforms stay zero, and the invalid UV samples the repeat seam.
            // Reproduce that sample at (0,0) explicitly, without NaN/Inf on other GPUs.
            material.Uniforms["g_Distort1Scale"] = [1,1];
            material.Uniforms["g_Distort2Scale"] = [1,1];
            material.Uniforms["g_DistortTextureTexelSize"] = [0,0];
            material.Uniforms["g_Distort1Speed"] = [0];
            material.Uniforms["g_Distort2Speed"] = [0];
        }
        return new(
            material.Shader,
            new ReadOnlyDictionary<string, double[]>(material.Uniforms),
            new ReadOnlyDictionary<string, string>(material.Samplers),
            material.Samplers.Keys.ToArray(),
            []);
    }

    public enum BackgroundStage { All, JacketHeatHaze, Blur698 }

    /// <summary>HeatHaze 随 LBG，Blur 固定在深度 698。分段绘制时只求当前阶段。</summary>
    public static void EvaluateBackgroundPasses(
        GameFxProfile fx,
        double seconds,
        bool customObject,
        bool nonBaseEffects,
        bool nativeColors,
        bool useRecolorTint,
        bool distortBgEnabled,
        Func<string, double> readMod,
        List<NativeShaderPass> output,
        BackgroundStage stage = BackgroundStage.All)
    {
        output.Clear();
        if (!distortBgEnabled) return;
        var layer = fx.Find("LBG");
        bool scalarHeatScale = customObject && fx.DynamicDefinitions != null;
        if (stage != BackgroundStage.Blur698 && layer is { Enabled: true, Visible: true }
            && readMod("BG_ditortAmount") != 0 && (scalarHeatScale || readMod("BG_ditortScale") != 0))
            output.Add(BuildLayerPass(layer, seconds, customObject, nonBaseEffects, nativeColors, useRecolorTint, readMod,
                scalarHeatScale: scalarHeatScale));

        if (stage == BackgroundStage.JacketHeatHaze) return;
        double radius = readMod("BG_blurRadius");
        if (radius != 0)
        {
            var uniforms = new MaterialUniforms
            {
                ["gm_pSurfaceDimensions"] = [320, 180],
                ["g_Radius"] = [radius]
            };
            PopulateNoiseSamplerMetadata(uniforms, LargeBlurSamplers);
            output.Insert(layer is { Depth: < 698 } ? 0 : output.Count,
                new(BuiltinMaterial.LargeBlur, new ReadOnlyDictionary<string, double[]>(uniforms), LargeBlurSamplers, LargeBlurLinearSamplers, []));
        }
    }

    /// <summary>求值轨道后方（深度 >= 0 或序列背景层）的单个房间滤镜层；未激活或零发光强度时返回 null。</summary>
    public static NativeShaderPass? EvaluateBackdropPass(
        GameFxProfile.Layer layer,
        double seconds,
        bool customObject,
        bool nonBaseEffects,
        bool nativeColors,
        bool useRecolorTint,
        bool jacketGlow,
        Func<string, double> readMod, bool keepGlowHistory = false)
    {
        if (!layer.Enabled || layer.Name == "glow" && !jacketGlow || customObject && !nonBaseEffects && layer.Name == "FX_zoom") return null;
        bool visible = layer.VisibilityMod != null && !customObject
            ? RoomVisibility.Enabled(readMod(layer.VisibilityMod))
            : layer.Visible;
        if (!visible) return null;
        var pass = BuildLayerPass(layer, seconds, customObject, nonBaseEffects, nativeColors, useRecolorTint, readMod);
        if (layer.Filter == "_effect_glow" && !(keepGlowHistory && pass.Shader == BuiltinMaterial.OptimizedGlow)
            && (!pass.Uniforms.TryGetValue("g_GlowIntensity", out var glow) || glow.Length == 0 || glow[0] <= 0))
            return null;
        return pass;
    }

    /// <summary>
    /// 统一求值前景公共房间滤镜链（独立 underwater、&lt; -2400 染色插入点、负深度房间滤镜、
    /// 无房间配置时的 FX_red / FX_hue 回退）以及终止 Posterize 阶段。
    /// </summary>
    public static CommonPostOrder.PosterizePass PlanForegroundRoom(
        GameFxProfile fx,
        double seconds,
        bool customObject,
        bool nonBaseEffects,
        bool nativeColors,
        bool useRecolorTint,
        bool useCommonPostProcessing,
        Func<string, double> readMod,
        List<NativeShaderPass> output,
        out NativeShaderPass? terminalQuantize, bool keepGlowHistory = false)
    {
        output.Clear();
        terminalQuantize = null;
        if (!useCommonPostProcessing) return CommonPostOrder.PosterizePass.None;

        var roomPoster = fx.Find(CommonPostOrder.PosterizeLayer);
        bool? roomPosterActive = roomPoster == null
            ? null
            : roomPoster.Depth < 0 && RoomVisibility.IsForegroundActive(roomPoster, customObject, nonBaseEffects, nativeColors, readMod);
        var placement = CommonPostOrder.ResolvePosterize(
            customObject,
            roomPosterActive,
            roomPoster == null && (!customObject || nonBaseEffects) ? readMod("fx_posterize_vis") : 0);

        terminalQuantize = placement switch
        {
            CommonPostOrder.PosterizePass.AfterShaderRoom => BuildLayerPass(roomPoster!, seconds, customObject, nonBaseEffects, nativeColors, useRecolorTint, readMod),
            CommonPostOrder.PosterizePass.AfterShaderFallback => BuiltinMaterial.Quantize(readMod("fx_posterize")),
            _ => null
        };

        double underwater = readMod("fx_underwater");
        if ((!customObject || nonBaseEffects) && fx.Find("FX_underwater") == null && Math.Abs(underwater) > .02)
        {
            var uniforms = new MaterialUniforms
            {
                ["gm_pSurfaceDimensions"] = [320, 180],
                ["gm_pSurfaceTexelSize"] = [1.0 / 320, 1.0 / 180],
                ["gm_pPreMultiplyAlpha"] = [1],
                ["gm_pCamOffset"] = [0, 0],
                ["gm_pTime"] = [seconds],
                ["g_Distort1Scale"] = [20, 20],
                ["g_Distort2Scale"] = [100, 100],
                ["g_Distort1Speed"] = [seconds * .036 % 1],
                ["g_Distort2Speed"] = [seconds * .011 % 1],
                ["g_Distort1Amount"] = [underwater],
                ["g_Distort2Amount"] = [underwater],
                ["g_ChromaSpreadAmount"] = [0],
                ["g_CamOffsetScale"] = [1],
                ["g_GlintCol"] = [0, 0, 0, 1],
                ["g_TintCol"] = [1, 1, 1, 1],
                ["g_AddCol"] = [0, 0, 0, 1]
            };
            PopulateNoiseSamplerMetadata(uniforms, UnderwaterSamplers);
            output.Add(new("_filter_underwater_shader", new ReadOnlyDictionary<string, double[]>(uniforms),
                UnderwaterSamplers, UnderwaterLinearSamplers, []));
        }

        // The CSM + CGMK profile carries a real, shifted tint layer; retain KG's
        // historical insertion point only for profiles without that layer.
        bool tintDrawn = fx.Find("tintLayer") != null;
        void EmitColoriseTint()
        {
            tintDrawn = true;
            double intensity = readMod("fx_colorise_intensity");
            if (!nonBaseEffects || intensity == 0) return;
            var tint = Color.Hex((uint)Math.Clamp(readMod("fx_colorise_col_rgb"), 0, 16777215))
                .Alpha(readMod("fx_colorise_col_alpha"));
            var uniforms = new MaterialUniforms
            {
                ["gm_pPreMultiplyAlpha"] = [0],
                ["g_Intensity"] = [intensity],
                ["g_TintCol"] = [tint.R, tint.G, tint.B, tint.A]
            };
            output.Add(new("_filter_colourise_shader", new ReadOnlyDictionary<string, double[]>(uniforms),
                EmptySamplers, [], []));
        }

        foreach (var layer in fx.Layers)
        {
            if (!layer.Enabled || layer.Depth >= 0) continue;
            if (!tintDrawn && layer.Depth < -2400) EmitColoriseTint();
            bool active = layer == roomPoster
                ? placement == CommonPostOrder.PosterizePass.AtRoomDepth
                : RoomVisibility.IsForegroundActive(layer, customObject, nonBaseEffects, nativeColors, readMod);
            if (!active) continue;
            var pass = BuildLayerPass(layer, seconds, customObject, nonBaseEffects, nativeColors, useRecolorTint, readMod);
            if (layer.Filter == "_effect_glow" && !(keepGlowHistory && pass.Shader == BuiltinMaterial.OptimizedGlow)
                && (!pass.Uniforms.TryGetValue("g_GlowIntensity", out var glow) || glow.Length == 0 || glow[0] <= 0))
                continue;
            output.Add(pass);
        }

        if (nonBaseEffects && (fx.Source == "none" || fx.AutoFallback))
        {
            if (fx.Find("FX_red") == null && RoomVisibility.Enabled(readMod("fx_red")))
            {
                var c = Color.Hsv((float)readMod("curcolor") / 255, 1);
                var uniforms = new MaterialUniforms
                {
                    ["gm_pPreMultiplyAlpha"] = [0],
                    ["g_Intensity"] = [readMod("fx_red_intensity")],
                    ["g_TintCol"] = [c.R * 255f, c.G * 255f, c.B * 255f, c.A]
                };
                output.Add(new("_filter_colourise_shader", new ReadOnlyDictionary<string, double[]>(uniforms),
                    EmptySamplers, [], []));
            }
            if (fx.Find("FX_hue") == null && (readMod("fx_hue_hue") != 0 || readMod("fx_hue_saturation") != 1))
            {
                var uniforms = new MaterialUniforms
                {
                    ["g_HueShift"] = [readMod("fx_hue_hue")],
                    ["g_HueSaturation"] = [readMod("fx_hue_saturation")]
                };
                output.Add(new("_filter_hue_shader", new ReadOnlyDictionary<string, double[]>(uniforms),
                    EmptySamplers, [], []));
            }
        }

        if (!tintDrawn) EmitColoriseTint();
        return placement;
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
        IReadOnlyList<GameFxProfile.Layer>? layers = customObject && roomName == "scene_gameplay" && profile != null
            ? profile.CustomGameplay : profile?.Layers;
        var declared = layers?.FirstOrDefault(l => l.Name == CommonPostOrder.PosterizeLayer);
        if (definition?.UseCommonPostProcessing != false && (!customObject || nonBaseEffects) && declared == null &&
            CommonPostOrder.ResolvePosterize(customObject, null, readMod("fx_posterize_vis")) == CommonPostOrder.PosterizePass.AfterShaderFallback)
        {
            terminal = BuiltinMaterial.Quantize(readMod("fx_posterize"));
        }
        // An explicit empty room profile is a resolved choice, not a missing catalog that should run stock filters.
        if (roomPresetOrName == "none") return true;
        if (!resolved || layers == null) return false;

        double seconds = timeMs / 1000.0;
        bool nativeColors = definition?.UseNativeColorControls ?? definition?.CompleteObject == true;
        foreach (var layer in layers.OrderByDescending(l => l.Depth))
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
        Func<string, double> readMod,
        bool resourcePackLoaded = false)
    {
        var proxyPolicy = FrameBinding.EvaluateProxyPass(objectName, definition);
        if (definition == null)
        {
            return new()
            {
                RoomFxProfileResolved = roomFxResolved,
                ProxyBoundary = placement,
                ClearProxyFooter = proxyPolicy.ClearFooter
            };
        }
        var (fadeFeedback, intro) = FeedbackFade(definition, resolvedRoom, packLoaded: resourcePackLoaded);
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
            ClearProxyFooter = proxyPolicy.ClearFooter,
            ApplicationProxyUsesUnfilteredSource = definition.ApplicationProxyUsesUnfilteredSource,
            PostAfterApplicationProxy = definition.PostAfterApplicationProxy,
            BurstAfterJacket = definition.BurstAfterJacket,
            UseRecolorTint = definition.UseRecolorTint,
            ReplaceJudgmentOverlay = definition.ReplaceJudgmentOverlay
        };
    }
}
