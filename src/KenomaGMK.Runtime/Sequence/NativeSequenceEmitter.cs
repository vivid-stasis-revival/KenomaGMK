using System.Numerics;
using KenomaGMK.Graphics.Scene;
using KenomaGMK.Runtime.Behaviors;
using KenomaGMK.Runtime.Definitions;
using KenomaGMK.Runtime.Effects;
using KenomaGMK.Runtime.Particles;
using KenomaGMK.Runtime.Profiles;

namespace KenomaGMK.Runtime.Sequence;

/// <summary>
/// 统一原版序列演出与对话框（Backgrounds、Slashes/Gun、HoldOverlay、HP Bar+Shake、CG、
/// 立绘 PortraitScene、StoryBox 对话框与 EndFade）的绘制命令与音频/跳转事件生成。
/// </summary>
public static class NativeSequenceEmitter
{
    public static void AppendSequence(
        NativeSequenceDefinition? sequence,
        IReadOnlyList<NativeEffectEvent> events,
        double timeMs,
        double beat,
        Func<string, double> mod,
        Func<GimmickScalar, double> scalar,
        Func<string?, double> triggerTimeMs,
        Func<double, string?, double> cueTimeMs,
        Func<string, float>? measureStoryWidth,
        NativeStoryContext? storyContext,
        List<NativeSpriteCommand> sprites,
        List<NativeRectCommand> rectangles,
        List<NativeLineCommand> lines,
        List<NativeTextCommand> text,
        Func<string, (double X, double Y)>? resolveHpShake = null,
        IReadOnlyList<NativeRoomLayerFrame>? backgroundEffects = null,
        bool resolveBuiltInRoomEffects = true,
        string? roomPresetOrName = null,
        bool customObject = false,
        GimmickDefinition? definition = null,
        bool includeHoldOverlay = true)
    {
        if (sequence == null) return;

        IReadOnlyList<NativeRoomLayerFrame> bgEffects = backgroundEffects ?? [];
        if (backgroundEffects == null && resolveBuiltInRoomEffects && !string.IsNullOrEmpty(roomPresetOrName))
        {
            var resolvedBg = new List<NativeRoomLayerFrame>();
            RoomEffectEvaluator.AppendRoomEffects(resolvedBg, roomPresetOrName, definition, customObject, timeMs, mod, out _, includeSequenceEffects: true);
            bgEffects = resolvedBg;
        }

        AppendWorld(sequence,events,timeMs,mod,resolveHpShake,bgEffects,sprites,lines);
        if (Cg(sequence, mod) is { } cg)
            sprites.Add(cg with { Effect = CgMaterial(definition,sequence.CgEffect,scalar) });
        if (includeHoldOverlay && HoldOverlay(sequence, mod) is { } overlay) sprites.Add(overlay);

        AppendPortraits(sequence.SceneActions, cueTimeMs, timeMs, sprites, rectangles);

        float Width(string value) => measureStoryWidth?.Invoke(value) ?? value.Length * 5;
        var story = NativeStoryState.Sample(sequence, timeMs / 1000.0, trigger => triggerTimeMs(trigger) <= timeMs, Width, storyContext);
        AppendStoryBox(story, Width, sprites, text);

        if (EndFade(sequence, timeMs, triggerTimeMs) is { } fade) rectangles.Add(fade);
    }

    /// <summary>World-only commands. The GUI and authored fade belong to ScenePresentation.</summary>
    public static void AppendWorld(NativeSequenceDefinition sequence, IReadOnlyList<NativeEffectEvent> events,
        double timeMs, Func<string,double> mod, Func<string,(double X,double Y)>? resolveHpShake,
        IReadOnlyList<NativeRoomLayerFrame> bgEffects, List<NativeSpriteCommand> sprites, List<NativeLineCommand> lines)
    {
        foreach (var (layerName, cmd) in Backgrounds(sequence, mod))
            sprites.Add(cmd with { Effect = bgEffects.FirstOrDefault(l => l.Name == layerName)?.Effect });
        AppendSlashes(sequence, events, timeMs, lines);
        AppendHealthBar(sequence, mod, resolveHpShake, sprites);
    }

    public static IEnumerable<(string? Layer, NativeSpriteCommand Command)> Backgrounds(NativeSequenceDefinition sequence, Func<string, double> mod)
    {
        foreach (string role in new[] { "chorus", "enddrop" })
        {
            double alpha = Read(sequence, mod, role + "Alpha");
            if (alpha > 0 && sequence.Sprites.TryGetValue(role, out var background))
                yield return (sequence.BackgroundLayers.GetValueOrDefault(role), new NativeSpriteCommand(background,
                    Vector2.Zero, Vector2.One, 0, (float)alpha, 0, 0xFFFFFF, GimmickStages.Background, 800, 0, false)
                { StretchToScreen = true, EffectSurfaceSize = new(320, 180), TintAfterShader = true,
                    EffectOpaqueBlack = true, DrawOrder = role == "chorus" ? 0 : 1 });
        }
    }

    static double Read(NativeSequenceDefinition sequence, Func<string, double> mod, string role, double fallback = 0) =>
        sequence.Mods.TryGetValue(role, out var name) ? mod(name) : fallback;

    // 6222 CreateChartCallback passes duration in milliseconds. Only the slash
    // callback repeats (1 + arg1 / 10); the gun callback emits exactly once.
    public static double? SlashCount(NativeSequenceDefinition? sequence, string name, double durationMs) =>
        sequence == null ? null :
        name == sequence.Mod("slash") ? Math.Max(0, Math.Round(1 + durationMs / 10, MidpointRounding.ToEven)) :
        name == sequence.Mod("gun") ? 1 : null;

    public static void AppendSlashes(NativeSequenceDefinition sequence, IReadOnlyList<NativeEffectEvent> events,
        double timeMs, List<NativeLineCommand> lines)
    {
        string? slashMod = sequence.Mods.GetValueOrDefault("slash");
        string? gunMod = sequence.Mods.GetValueOrDefault("gun");
        foreach (var e in events)
        {
            double age = (timeMs - e.TimeMs) / 1000.0;
            if (age < 0 || age >= 1 || !(e.Name == slashMod || e.Name == gunMod)) continue;
            float width = (float)(12 * (1 - age) * (1 - age));
            uint color = e.Name == slashMod ? 0xDC00FFu : 0xFF0048u;
            int count = (int)Math.Min(50000, Math.Max(0, e.Value));
            for (int i = 0; i < count; i++)
            {
                uint seed = unchecked((uint)e.VisualSeed * 65537 + (uint)i * 127 + 3127);
                Vector2 a, b;
                if (ParticleMotion.Hash(seed) < .5)
                {
                    a = new((float)(ParticleMotion.Hash(seed + 1) * 320), -6);
                    b = new((float)(ParticleMotion.Hash(seed + 2) * 320), 186);
                }
                else
                {
                    a = new(-6, (float)(ParticleMotion.Hash(seed + 1) * 180));
                    b = new(326, (float)(ParticleMotion.Hash(seed + 2) * 180));
                }
                lines.Add(new(a, b, width, color, 1,
                    sequence.SlashesBeforeJacket ? Definitions.GimmickStages.BeforeJacket : Definitions.GimmickStages.BeforePlayfield,
                    "inverse-destination-zero"));
            }
        }
    }

    public static void AppendHealthBar(NativeSequenceDefinition sequence, Func<string, double> mod,
        Func<string, (double X, double Y)>? resolveHpShake, List<NativeSpriteCommand> sprites)
    {
        double hpAlpha = Read(sequence, mod, "hpAlpha");
        if (sequence.Sprites.TryGetValue("hpBar", out var bar))
            sprites.Add(new(bar, new(0, 165), Vector2.One, 0, (float)hpAlpha, 0, 0xFFFFFF, Definitions.GimmickStages.Gui, 0, 0, false));
        if (sequence.Sprites.TryGetValue("hpFill", out var fill))
        {
            var shake = hpAlpha > 0 && resolveHpShake != null && sequence.Mods.TryGetValue("hpShake", out var shakeMod)
                ? resolveHpShake(shakeMod)
                : (X: 0.0, Y: 0.0);
            sprites.Add(new(fill, new((float)(56 + shake.X), (float)(169 + shake.Y)),
                new((float)(Read(sequence, mod, "hpAmount") / 100), 1), 0, (float)hpAlpha, 0, 0xFFFFFF, Definitions.GimmickStages.Gui, 0, 1, false));
        }
    }

    /// <summary>GameMaker sets only a subset of the post program's uniforms for
    /// the CG. Resolve inherited fields from this frame, never a previous draw or
    /// another seat. A different program cannot inherit this shader's state.</summary>
    public static NativeShaderPass? CgMaterial(GimmickDefinition? definition, GimmickShaderMode? local,
        Func<GimmickScalar,double> scalar)
    {
        var post = definition?.PostModes.GetValueOrDefault(0);
        if (local == null) return post == null ? null : RoomEffectEvaluator.ToShaderPass(post,scalar);
        var pass = RoomEffectEvaluator.ToShaderPass(local,scalar);
        if (post == null || post.Shader != local.Shader || ReferenceEquals(post,local)) return pass;
        var basis = FrameBinding.EvaluateMaterial(post,scalar);
        foreach (var (name,value) in pass.Uniforms) basis.Uniforms[name] = value;
        return pass with { Uniforms = basis.Uniforms };
    }

    public static NativeSpriteCommand? Cg(NativeSequenceDefinition sequence, Func<string, double> mod)
    {
        if (!sequence.Sprites.TryGetValue("cg", out var cg)) return null;
        float sx = (float)(Read(sequence, mod, "cgScale") / 4);
        float alpha = (float)Read(sequence, mod, "cgAlpha", 1);
        // A collapsed quad generates no fragments. In particular, a shader that
        // writes opaque alpha must never turn an empty surface into a black frame.
        if (sx == 0 || !float.IsFinite(sx) || !(alpha > 0) || !float.IsFinite(alpha)) return null;
        return new(cg, new(160, 0), new(sx, .25f), 0,
            alpha, (int)Math.Floor(Read(sequence, mod, "cgFrame")),
            0xFFFFFF, GimmickStages.Gui, 0, 0, false) { FilterSourceTexture = true };
    }

    static float ClampOpacity(double value) =>
        double.IsFinite(value) ? (float)Math.Clamp(value, 0.0, 1.0) : 0f;

    public static bool DrawDefaultHoldOverlay(GimmickDefinition? definition,bool sequenceReplacesOverlay) =>
        definition?.ReplaceJudgmentOverlay!=true && definition?.Console==null && !sequenceReplacesOverlay;

    public static NativeSpriteCommand? HoldOverlay(NativeSequenceDefinition sequence, Func<string, double> mod) =>
        Read(sequence, mod, "whiteOverlay") >= .5 && sequence.Sprites.TryGetValue("holdOverlay", out var sprite)
            ? new(sprite, Vector2.Zero, Vector2.One, 0, ClampOpacity(mod("holdoverlayalpha")), 3, 0xFFFFFF, GimmickStages.BeforeHoldOverlay, 0, 0, false) : null;

    /// <summary>
    /// 统一求值游玩场默认轨道、固定判定装饰的 Proxy 拆分边界及 Hold Overlay 的精灵与透明度。
    /// 原版默认轨道（sp_laneOverlay）已包含两侧竖线；不独立叠加 sp_overlaynew。
    /// </summary>
    public static PlayfieldLayerBands.PlayfieldOverlayPlan EvaluatePlayfieldOverlays(
        GimmickDefinition? definition,
        RenderPipeline.ProxyBoundary proxyBoundary,
        bool drawNotes,
        bool legacyUi,
        bool hasFixedJudgmentStage,
        Func<string, double> mod) =>
        EvaluatePlayfieldOverlays(
            definition?.ObjectName ?? "",
            definition,
            proxyBoundary,
            hasProxyEvents: proxyBoundary != RenderPipeline.ProxyBoundary.None,
            drawNotes,
            legacyUi,
            hasFixedJudgmentStage,
            laneBeamOpacity: 0,
            mod);

    /// <summary>
    /// 统一求值游玩场完整渲染计划：包含轨道、Hold Overlay、固定判定拆分、按住长条与轨道光效时机、
    /// Legacy 深度 -1000 光效与粒子、PlayfieldLayerDepth 房间层分界及 Custom/Native 对象分支。
    /// </summary>
    public static PlayfieldLayerBands.PlayfieldOverlayPlan EvaluatePlayfieldOverlays(
        string objectName,
        GimmickDefinition? definition,
        RenderPipeline.ProxyBoundary proxyBoundary,
        bool hasProxyEvents,
        bool drawNotes,
        bool legacyUi,
        bool hasFixedJudgmentStage,
        double laneBeamOpacity,
        Func<string, double> mod)
    {
        float railsAlpha = drawNotes ? ClampOpacity(mod("bgalph")) : 0f;
        bool drawRails = drawNotes && railsAlpha > 0f;
        string railsSprite = legacyUi
            ? PlayfieldLayerBands.LegacyRailsFrameSprite
            : PlayfieldLayerBands.DefaultRailsSprite;

        bool hasFixedJudgment = definition?.ReplaceJudgmentOverlay == true || hasFixedJudgmentStage;
        bool splitFixedJudgment = hasFixedJudgment
            && definition?.ApplicationProxy != true
            && proxyBoundary != RenderPipeline.ProxyBoundary.AfterRoom;
        bool splitUsesProxy = hasProxyEvents && definition?.DisableProxy != true;

        float holdAlpha = drawNotes ? ClampOpacity(mod("holdoverlayalpha")) : 0f;
        bool canDrawHold = drawNotes && DrawDefaultHoldOverlay(definition, sequenceReplacesOverlay: false);
        string? seqSprite = null;
        bool hasSeqOverlay = canDrawHold && definition?.Sequence is { } seq
            && Read(seq, mod, "whiteOverlay") >= .5
            && seq.Sprites.TryGetValue("holdOverlay", out seqSprite);
        string holdSprite = hasSeqOverlay
            ? seqSprite!
            : (legacyUi ? PlayfieldLayerBands.LegacyHoldOverlaySprite : PlayfieldLayerBands.DefaultHoldOverlaySprite);
        int holdFrame = hasSeqOverlay ? 3 : 0;
        bool drawHold = canDrawHold && holdAlpha > 0f;

        bool isCustom = objectName == "obj_custom_gimmick";
        bool hasTargetTrack = definition?.HasBehavior("target-track") == true;
        int? playfieldDepth = definition?.PlayfieldLayerDepth is { } depth ? (int)depth : null;

        return new PlayfieldLayerBands.PlayfieldOverlayPlan(
            DrawRails: drawRails,
            LegacyRails: legacyUi,
            RailsSprite: railsSprite,
            RailsAlpha: railsAlpha,
            SplitFieldForFixedJudgment: splitFixedJudgment,
            DrawHoldOverlay: drawHold,
            HoldOverlaySprite: holdSprite,
            HoldOverlayFrame: holdFrame,
            HoldOverlayFromSequence: hasSeqOverlay,
            HoldOverlayAlpha: holdAlpha)
        {
            DrawNotes = drawNotes,
            DrawPressedHolds = drawNotes,
            DrawModernLaneBeams = !legacyUi && drawNotes && laneBeamOpacity > 0,
            DrawLegacyLaneBeams = legacyUi && drawNotes,
            DrawLegacyHitParticles = legacyUi && drawNotes,
            DrawFixedJudgmentStage = hasFixedJudgment,
            SplitFixedJudgmentUsesProxy = splitUsesProxy,
            AfterRailsRoomLayerMaxDepth = playfieldDepth,
            WorldBackgroundRoomLayerMinDepth = playfieldDepth ?? int.MinValue,
            DrawFixedJudgmentStars = !hasTargetTrack,
            DrawWorldBackgroundStars = hasTargetTrack,
            DrawCustomDfFlashes = isCustom,
            DrawOperationConsoleHoldOverlay = drawNotes,
            DrawPlayfieldSubtitles = isCustom,
            DrawWorldSubtitles = !isCustom,
            DrawHitFeedback = drawNotes,
            HitFeedbackOnApplication = drawNotes && RenderPipeline.UsesCustomSurfaceProxy(isCustom, proxyBoundary),
            DrawCommonWhiteFlash = !isCustom && definition?.UseCommonWhiteFlash != false
        };
    }

    public static NativeRectCommand? EndFade(NativeSequenceDefinition sequence, double timeMs, Func<string?,double> triggerTimeMs) =>
        sequence.EndFadeTime is { } fade && timeMs >= fade * 1000 && triggerTimeMs(sequence.EndFadeTrigger) <= timeMs
            ? new(new(-1,-1,322,182), 0xFFFFFF, (float)Math.Clamp((timeMs / 1000.0 - fade) / sequence.EndFadeDuration, 0, 1),
                GimmickStages.AfterEffects) : null;


    public static void AppendPortraits(
        IEnumerable<NativeSequenceDefinition.SceneAction> actions,
        Func<double, string?, double> cueTimeMs,
        double timeMs,
        List<NativeSpriteCommand> sprites,
        List<NativeRectCommand> rectangles,
        string? initialBackground = null)
    {
        var scene = new PortraitScene(initialBackground);
        foreach (var item in actions
            .Select(a => (Time: cueTimeMs(a.Time, a.Trigger), a.Action))
            .Where(a => double.IsFinite(a.Time) && a.Time <= timeMs)
            .OrderBy(a => a.Time))
        {
            scene.Apply(item.Action, item.Time / 1000.0);
        }
        if (scene.Background is { } background)
        {
            sprites.Add(new(background, Vector2.Zero, Vector2.One, 0, 1, 0, 0xFFFFFF,
                Definitions.GimmickStages.BeforeRails, 850, 0, false)
            { StretchToScreen = true });
        }
        double seconds = timeMs / 1000.0;
        foreach (var p in scene.At(seconds))
        {
            sprites.Add(new(p.Sprite, new((float)p.X, (float)p.Y), new((float)(p.Scale * (p.Mirror ? -1 : 1)), (float)p.Scale),
                0, (float)p.Alpha, p.Frame, 0xFFFFFF, Definitions.GimmickStages.Gui, -2000, 0, false)
            { DrawOrder = 900000, LinearSampling=true });
        }
        double tint = scene.TintAt(seconds);
        if (tint > 0)
            rectangles.Add(new(new(0, 0, 320, 180), scene.TintColor, (float)tint, Definitions.GimmickStages.Gui) { DrawOrder = 910000 });
    }

    /// <summary>生成原版对话框背景、说话人名条及逐字/特效正文命令，供 Sequence、Interlude 及 Custom Episode 共用。</summary>
    public static void AppendStoryBox(
        NativeStoryState? state,
        Func<string, float> width,
        List<NativeSpriteCommand> sprites,
        List<NativeTextCommand> texts,
        string font = "default",
        int baseOrder = 920000)
    {
        if (state == null) return;
        float y = (float)state.Y;
        sprites.Add(new("sp_dialogue", new(0, y), Vector2.One, 0, 1, 0, 0xFFFFFF, Definitions.GimmickStages.Gui, -3000, 0, false) { DrawOrder = baseOrder });
        int gradient = state.Speaker switch
        {
            "Saturday" => 1,
            "Allison" => 2,
            "Kotomi" => 3,
            "Eri" => 4,
            "Chiyo" => 5,
            "Tsuki" => 6,
            "Dawn" => 7,
            "Storyteller" => 8,
            "Kanshi" => 9,
            "Aoi" => 10,
            _ => 0
        };
        sprites.Add(new("sp_dialogue_grads", new(0, y + 9), Vector2.One, 0, 1, gradient, 0xFFFFFF, Definitions.GimmickStages.Gui, -3000, 1, false) { DrawOrder = baseOrder + 1 });
        if (state.Speaker.Length > 0)
        {
            sprites.Add(new("sp_namebox_new", new(0, y), Vector2.One, 0, 1, 0, 0xFFFFFF, Definitions.GimmickStages.Gui, -3000, 2, false) { DrawOrder = baseOrder + 2 });
            int align = state.SpeakerLeftAligned ? 0 : 1;
            texts.Add(new(state.Speaker, 43, y + 2, font, 1, 0, 1, align, Definitions.GimmickStages.Gui) { DrawOrder = baseOrder + 10000 + texts.Count });
            texts.Add(new(state.Speaker, 43, y + 1, font, 1, 0xFFFFFF, 1, align, Definitions.GimmickStages.Gui) { DrawOrder = baseOrder + 10000 + texts.Count });
        }

        float textY = state.Lines.Count == 1 ? 162 : 177 - state.Lines.Count * 10;
        uint color = state.Thinking ? 0xFFCD00u : 0xFFFFFFu;
        bool hasEffects = state.JitterCharacters is { Count: > 0 } || state.RColorCharacters is { Count: > 0 };
        int remaining = state.VisibleCharacters, offset = 0;
        for (int row = 0; row < state.Lines.Count && remaining > 0; row++)
        {
            string line = state.Lines[row];
            int count = Math.Min(remaining, line.Length);
            if (!hasEffects)
            {
                texts.Add(new(line[..count], 6, textY + row * 10, font, 1, color, 1, 0, Definitions.GimmickStages.Gui)
                { DrawOrder = baseOrder + 10000 + texts.Count });
            }
            else
            {
                float x = 6;
                for (int j = 0; j < count; j++)
                {
                    string glyph = line[j].ToString();
                    uint seed = unchecked((uint)(long)Math.Floor(state.EffectTime * 15) * 65537u + (uint)(offset + j));
                    float dy = state.JitterCharacters?.Contains(offset + j) == true ? ParticleMotion.Hash(seed) - 1 : 0;
                    uint tint = state.RColorCharacters?.Contains(offset + j) == true ? NativeStoryState.RColorAt(state.EffectTime, offset + j) : color;
                    texts.Add(new(glyph, x, textY + row * 10 + dy, font, 1, tint, 1, 0, Definitions.GimmickStages.Gui)
                    { DrawOrder = baseOrder + 10000 + texts.Count });
                    x += width(glyph);
                }
            }
            remaining -= count;
            offset += line.Length;
        }
    }

    public static NativeAudioCue[] CollectAudioCues(NativeSequenceDefinition? sequence, double timeMs, Func<double, string?, double> cueTimeMs) =>
        (sequence?.AudioCues ?? []).Select(c => new NativeAudioCue(cueTimeMs(c.Time, c.Trigger), c.Path, (float)c.Gain))
            .Where(c => c.TimeMs <= timeMs).ToArray();

    public static NativeMusicFade[] CollectMusicFades(NativeSequenceDefinition? sequence, double timeMs, Func<double, string?, double> cueTimeMs) =>
        (sequence?.MusicFades ?? []).Select(c => new NativeMusicFade(cueTimeMs(c.Time, c.Trigger), c.Duration * 1000, (float)c.From, (float)c.To))
            .Where(c => c.TimeMs <= timeMs).ToArray();

    public static NativeSongSeek[] CollectSongSeeks(NativeSequenceDefinition? sequence, double timeMs, Func<string?, double> triggerTimeMs) =>
        (sequence?.SongSeeks ?? []).Select(c => new NativeSongSeek(triggerTimeMs(c.Trigger), c.Time * 1000, c.FadeInSeconds * 1000))
            .Where(c => c.TimeMs <= timeMs).ToArray();
}
