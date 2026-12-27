using System.Numerics;
using KenomaGMK.Core;
using KenomaGMK.Graphics;
using KenomaGMK.Graphics.Scene;
using KenomaGMK.Runtime.Behaviors;
using KenomaGMK.Runtime.Definitions;
using KenomaGMK.Runtime.Effects;
using KenomaGMK.Runtime.Events;
using KenomaGMK.Runtime.Particles;

namespace KenomaGMK.Runtime.Timeline;

/// <summary>
/// 统一将声明式 Background、MaskLayers、Overlays、RoomLayers、Callbacks、SideCallbacks 与 TextOverlays
/// 求值为公共绘制命令，供 K/G 离线预览与 NVS 实时宿主共同消费。
/// </summary>
public static class GimmickStageEmitter
{
    /// <summary>Rooms with a declared playfield boundary split on (min,max].
    /// Their front band is composited immediately after rails, not by generic depth cutoffs.</summary>
    public static string StageForRoomDepth(int depth, int? playfieldDepth) =>
        playfieldDepth is {} boundary
            ? depth > boundary ? GimmickStages.Background : GimmickStages.AfterRails
            : StageForRoomDepth(depth);

    public static string StageForRoomDepth(int depth) => depth switch
    {
        >= 701 => GimmickStages.Background,
        700 => GimmickStages.BehindMask,
        >= 300 => GimmickStages.BeforeRails,
        > 100 => GimmickStages.AfterRails,
        > -350 => GimmickStages.BeforeNotes,
        > -1000 => GimmickStages.Scene,
        _ => GimmickStages.Scene
    };

    // Solid room backgrounds at negative depth can be in front of the track.
    // A full-screen fill between the hold overlay and the notes belongs to the
    // field, not the initial room clear. Never move effects, sprites or GUI draws.
    internal static bool IsFieldFill(GimmickDefinition definition, GimmickRoomLayer layer) =>
        layer is { Depth: < 0, Visible: true, VisibleMod: null, Sprite: null, Effect: null,
                   FilterOnly: false, Drawings.Count: 0, Bindings.Count: 0 } &&
        StageForRoomDepth(layer.Depth) == GimmickStages.BeforeNotes &&
        definition.Sprites.TryGetValue("sp_pixel", out var pixel) &&
        pixel is { Width: 1, Height: 1, OriginX: 0, OriginY: 0 };

    internal static GimmickDrawing FieldFill(GimmickRoomLayer layer) => new()
    {
        Sprite = "sp_pixel", ScaleX = 320, ScaleY = 180,
        Depth = layer.Depth, Stage = StageForRoomDepth(layer.Depth),
        ColorBgr = layer.ColorBgr, Alpha = layer.Alpha, AlphaMod = layer.AlphaMod
    };

    public static bool IsLifecycleAlive(GimmickLifecycleDefinition? lifecycle, IEnumerable<NativeEffectEvent> events, double timeMs)
    {
        if (lifecycle == null) return true;
        bool alive = lifecycle.Initial;
        foreach (var e in events)
        {
            if (e.TimeMs > timeMs) break;
            if (lifecycle.Create.Contains(e.Name, StringComparer.Ordinal)) alive = true;
            if (lifecycle.Destroy.Contains(e.Name, StringComparer.Ordinal)) alive = false;
        }
        return alive;
    }

    public static int EvaluateResetAnimationFrame(GimmickBehaviorDefinition animation, double seconds, double resetSeconds)
    {
        double start = seconds > resetSeconds ? (Math.Floor(resetSeconds * 60 + 1e-8) + 1) / 60.0 : 0;
        return (int)Math.Clamp(
            Math.Floor((Math.Max(0, seconds - start) + 1.0 / 60) * animation.Number("fps", 1) - 1e-8),
            0,
            animation.Number("lastFrame", 0));
    }

    public static NativeSpriteCommand? EvaluateDrawing(
        GimmickDrawing drawing,
        double ageSeconds,
        double timeMs,
        int eventIndex,
        Func<string, double> mod,
        Func<GimmickScalar, double> scalar,
        string? stageOverride = null,
        int? depthOverride = null,
        GimmickBehaviorDefinition? resetAnimation = null,
        Func<double, double>? timeAtBeat = null,
        int? frameCount = null,
        double? resolvedAlpha = null)
    {
        double V(string property, double? initialOverride = null)
        {
            double initial = initialOverride ?? property switch
            {
                "x" => drawing.X + drawing.VelocityX * ageSeconds,
                "y" => drawing.Y + drawing.VelocityY * ageSeconds,
                "scaleX" => drawing.ScaleX,
                "scaleY" => drawing.ScaleY,
                "angle" => drawing.Angle,
                _ => drawing.Alpha
            };
            double value = DrawingTween.Value(drawing.Tweens, property, ageSeconds, initial, Easings.EvalOrLinear);
            return drawing.Bindings.TryGetValue(property, out var binding) ? scalar(binding) : value;
        }

        double x = V("x");
        double y = V("y");
        double packedColor = drawing.Bindings.TryGetValue("color", out var colorBinding) ? scalar(colorBinding) : drawing.ColorBgr;
        if (!double.IsFinite(packedColor) || packedColor < 0 || packedColor > 0xFFFFFF) return null;
        uint color = (uint)packedColor;

        if (drawing.HsvTint is { } tint)
        {
            uint hsv = Color.HsvToBgr(scalar(tint.Hue), tint.Saturation);
            color = (uint)Math.Clamp(Math.Round((hsv & 255) * tint.Brightness), 0, 255)
                | ((uint)Math.Clamp(Math.Round((hsv >> 8 & 255) * tint.Brightness), 0, 255) << 8)
                | ((uint)Math.Clamp(Math.Round((hsv >> 16 & 255) * tint.Brightness), 0, 255) << 16);
        }

        if (drawing.Random is { } random)
        {
            uint seed = unchecked((uint)Math.Max(0, eventIndex) * random.SeedMultiplier + random.SeedOffset);
            double RandomCoordinate(uint value, double maximum) => random.IntegerCoordinates
                ? Math.Min(maximum, MathF.Floor(ParticleMotion.Hash(value) * (float)(maximum + 1)))
                : ParticleMotion.Hash(value) * maximum;
            x += RandomCoordinate(seed, random.Width);
            y += RandomCoordinate(seed + 1, random.Height);
            if (random.RandomHue) color = Color.HsvToBgr(ParticleMotion.Hash(seed + 2));
        }

        double alpha = resolvedAlpha ?? V("alpha", drawing.Alpha * (drawing.AlphaMod == null ? 1 : mod(drawing.AlphaMod)));
        double scaleX = V("scaleX");
        double scaleY = V("scaleY");
        double angle = V("angle");
        if (!double.IsFinite(x) || !double.IsFinite(y) || !double.IsFinite(alpha)
            || !double.IsFinite(scaleX) || !double.IsFinite(scaleY) || !double.IsFinite(angle)
            || Math.Abs(x) > float.MaxValue || Math.Abs(y) > float.MaxValue
            || Math.Abs(scaleX) > float.MaxValue || Math.Abs(scaleY) > float.MaxValue
            || alpha <= drawing.MinimumAlpha
            || Math.Abs(scaleX) <= drawing.MinimumAbsScale
            || Math.Abs(scaleY) <= drawing.MinimumAbsScale)
            return null;

        double frameInitial = drawing.FrameMod != null
            ? mod(drawing.FrameMod)
            : drawing.Frame + Math.Floor(Math.Max(0, ageSeconds) * drawing.FramesPerSecond);
        double frameValue = V("frame", frameInitial);
        if (resetAnimation != null && timeAtBeat != null && drawing.Sprite == resetAnimation.Text("sprite", ""))
            frameValue = EvaluateResetAnimationFrame(resetAnimation, timeMs / 1000.0, timeAtBeat(resetAnimation.Number("resetBeat", 0)));
        if (!double.IsFinite(frameValue)) return null;

        // A host with resolved resources can wrap before narrowing: casting a large
        // time-derived frame to int first loses the frame at long offline seek positions.
        if (frameCount is { } count)
        {
            if (count <= 0) return null;
            frameValue = (frameValue % count + count) % count;
        }
        int depth = depthOverride ?? drawing.Depth;
        string stage = stageOverride ?? drawing.Stage;
        return new(drawing.Sprite, new((float)x, (float)y), new((float)scaleX, (float)scaleY), (float)(angle % 360), (float)alpha,
            (int)frameValue, color, stage, depth, drawing.SortOrder, drawing.NotesOnly)
        {
            DrawOrder = SceneFrame.DrawOrderFromDepth(depth, drawing.SortOrder)
        };
    }

    public static void AppendOverlaysAndMaskLayers(
        GimmickDefinition? definition,
        IReadOnlyList<NativeEffectEvent> events,
        double timeMs,
        Func<string, double> mod,
        Func<GimmickScalar, double> scalar,
        Func<double, double>? timeAtBeat,
        List<NativeSpriteCommand> sprites,
        bool includeMaskLayers = true,
        bool includeBackground = true,
        bool mapRoomLayerStages = false)
    {
        if (definition == null) return;
        double seconds = timeMs / 1000.0;
        var resetAnim = definition.Behavior("reset-animation");

        if (includeBackground && definition.Background is { } bg)
        {
            if (IsLifecycleAlive(bg.Drawing.Lifecycle, events, timeMs)
                && EvaluateDrawing(bg.Drawing, seconds, timeMs, -1, mod, scalar, GimmickStages.Background, 10000, resetAnim, timeAtBeat) is { } cmd)
            {
                sprites.Add(cmd with
                {
                    Effect = bg.Effect is { } effect ? RoomEffectEvaluator.ToShaderPass(effect, scalar) : null,
                    EffectSurfaceSize = bg.Effect != null ? new Vector2(320, 180) : null,
                    EffectOpaqueBlack = bg.Effect != null,
                    DrawOrder = int.MinValue / 2
                });
            }
        }

        foreach (var drawing in definition.Overlays)
        {
            if (!IsLifecycleAlive(drawing.Lifecycle, events, timeMs)) continue;
            if (EvaluateDrawing(drawing, seconds, timeMs, -1, mod, scalar, drawing.Stage, drawing.Depth, resetAnim, timeAtBeat) is { } cmd)
                sprites.Add(cmd);
        }

        if (includeMaskLayers)
        {
            foreach (var drawing in definition.MaskLayers)
            {
                if (!IsLifecycleAlive(drawing.Lifecycle, events, timeMs)) continue;
                if (EvaluateDrawing(drawing, seconds, timeMs, -1, mod, scalar, GimmickStages.Mask, -1, resetAnim, timeAtBeat) is { } cmd)
                    sprites.Add(cmd);
            }
        }

        foreach (var layer in definition.RoomLayers)
        {
            if (IsFieldFill(definition, layer))
            {
                var fill = FieldFill(layer);
                if (EvaluateDrawing(fill, seconds, timeMs, -1, mod, scalar, fill.Stage, layer.Depth, resetAnim, timeAtBeat) is { } command)
                    sprites.Add(command);
                continue;
            }
            string stage = mapRoomLayerStages ? StageForRoomDepth(layer.Depth,(int?)definition.PlayfieldLayerDepth) : GimmickStages.BeforeRails;
            foreach (var drawing in layer.Drawings)
            {
                if (!IsLifecycleAlive(drawing.Lifecycle, events, timeMs)) continue;
                if (EvaluateDrawing(drawing, seconds, timeMs, -1, mod, scalar, stage, layer.Depth, resetAnim, timeAtBeat) is { } cmd)
                    sprites.Add(cmd);
            }
        }
    }

    public static void AppendCallbacks(
        GimmickDefinition? definition,
        IReadOnlyList<NativeEffectEvent> events,
        double timeMs,
        Func<string, double> mod,
        Func<GimmickScalar, double> scalar,
        List<NativeSpriteCommand> sprites,
        Func<double, double>? timeAtBeat = null)
    {
        if (definition == null) return;
        var cancelled = new CallbackCancellation();
        if (definition.CallbackCancels.Count != 0)
        {
            foreach (var signal in events)
            {
                if (signal.TimeMs <= timeMs)
                    cancelled.Record(signal.Name, signal.TimeMs, signal.SourceOrder, definition.CallbackCancels);
            }
        }

        var resetAnim = definition.Behavior("reset-animation");
        foreach (var channel in definition.Callbacks)
        {
            foreach (var drawing in channel.Value)
            {
                NativeEffectEvent? latest = null;
                List<NativeEffectEvent>? all = drawing.LatestOnly ? null : [];
                foreach (var e in events)
                {
                    if (e.Name != channel.Key || e.TimeMs > timeMs) continue;
                    if (drawing.EventValue != null && drawing.EventValue != e.Value) continue;
                    if (drawing.LatestOnly) latest = e;
                    else all!.Add(e);
                }

                IEnumerable<NativeEffectEvent> selected = drawing.LatestOnly
                    ? (latest == null ? Array.Empty<NativeEffectEvent>() : [latest])
                    : all!;

                foreach (var e in selected)
                {
                    double age = (timeMs - e.TimeMs) / 1000.0;
                    if (age < 0 || age >= drawing.Lifetime) continue;
                    if (cancelled.IsCancelled(e.Name, e.TimeMs, e.SourceOrder)) continue;
                    if (drawing.SuppressRanges.Any(r => e.TimeMs / 1000.0 >= r.Start && e.TimeMs / 1000.0 <= r.End)) continue;
                    if (EvaluateDrawing(drawing, age, timeMs, e.SourceOrder, mod, scalar, drawing.Stage, drawing.Depth, resetAnim, timeAtBeat) is { } cmd)
                        sprites.Add(cmd);
                }
            }
        }
        AppendSideCallbacks(definition, events, timeMs, sprites);
    }

    public static void AppendSideCallbacks(
        GimmickDefinition? definition,
        IReadOnlyList<NativeEffectEvent> events,
        double timeMs,
        List<NativeSpriteCommand> sprites)
    {
        bool custom = definition?.ObjectName == "obj_custom_gimmick";
        if (!custom && definition?.SideCallbacks.Count is null or 0) return;
        foreach (var e in events)
            AppendSideEvent(definition,custom,e.Name,e.Value,(timeMs-e.TimeMs)/1000,e.SourceOrder,sprites);
    }

    /// <summary>Offline hosts can seek directly to the visible callback window instead of replaying the live event buffer.</summary>
    public static void AppendSideCallbacks(GimmickDefinition? definition, bool custom,
        IReadOnlyList<CustomTimeline.Callback> callbacks, double time, List<NativeSpriteCommand> sprites)
    {
        if (!custom && definition?.SideCallbacks.Count is null or 0) return;
        for (int i=SortedSearch.LowerBound(callbacks,time-1,static cb=>cb.Time);i<callbacks.Count&&callbacks[i].Time<=time;i++)
        {
            var cb=callbacks[i];
            AppendSideEvent(definition,custom,cb.Name,cb.Value,time-cb.Time,cb.SourceOrder>=0?cb.SourceOrder:cb.Index,sprites);
        }
    }

    static void AppendSideEvent(GimmickDefinition? definition,bool custom,string name,double value,double age,
        int sourceOrder,List<NativeSpriteCommand> sprites)
    {
        string? kind=custom ? CustomScope.SideKind(name) : definition?.SideCallbacks.GetValueOrDefault(name);
        if(kind!=null && (custom || definition?.PositiveSideCallbacks.Contains(name)!=true || value>0))
            AppendSideInstance(kind,age,sourceOrder,sprites);
    }

    public static void AppendSideInstance(string kind, double age, int seedIndex, List<NativeSpriteCommand> sprites)
    {
        if (age < 0 || age > 1) return;
        bool apocalypse = kind == "apocalypse", astellion = kind == "astellion";
        double life = apocalypse ? 1d / 3 : .3875;
        double Distance(double t) => 800 * t - (apocalypse ? 900 * t * t : 0);
        foreach (int direction in new[] { 1, -1 })
        {
            double start = direction == 1 ? 150 : 170;
            if (astellion && age < .25)
            {
                uint seed = unchecked((uint)seedIndex * 47 + (direction == 1 ? 9127u : 19213u));
                float x = (direction == 1 ? 0 : 200) + (float)Math.Floor(ParticleMotion.Hash(seed) * 121);
                float y = (float)Math.Floor(ParticleMotion.Hash(seed + 1) * 181);
                float scale = (float)Math.Min(1, age / .125);
                sprites.Add(new("sp_ast_particle", new(x, y), new(scale, scale), 0,
                    (float)(age <= .125 ? 1 : 1 - (age - .125) / .125), 0,
                    Color.HsvToBgr(ParticleMotion.Hash(seed + 2)), GimmickStages.BeforeRails, 260, 0, false));
            }
            if (!astellion)
            {
                for (int i = 0; i * .0067 < life && i * .0067 <= age; i++)
                {
                    double birth = i * .0067, elapsed = age - birth;
                    if (elapsed >= .6) continue;
                    uint seed = unchecked((uint)seedIndex * 65537 + (uint)i * 41 + (direction == 1 ? 7301u : 9413u));
                    float x = (float)(start - Distance(birth) * direction);
                    float y = (float)(Math.Min(160, Math.Floor(ParticleMotion.Hash(seed) * 141) + 20) - elapsed * 30);
                    float scale = (float)((.3 + .2 * ParticleMotion.Hash(seed + 1)) * (1 - .5 * elapsed / .6));
                    double hue = (direction == 1
                        ? (apocalypse ? 16 : 128) + Math.Floor(ParticleMotion.Hash(seed + 2) * (apocalypse ? 25 : 43))
                        : 192 + Math.Floor(ParticleMotion.Hash(seed + 2) * 33)) / 255.0;
                    double alpha = .6 * Math.Min(elapsed / .06, (1 - elapsed / .6) / .9);
                    sprites.Add(new("sp_particle", new(x, y), new(scale, scale), (float)(540 * elapsed * direction),
                        (float)alpha, 0, Color.HsvToBgr(hue), GimmickStages.BeforeRails, 260, 0, false));
                }
            }
            if (age <= life)
            {
                sprites.Add(new(astellion ? "sp_sidebar4" : "sp_sidebar3",
                    new((float)(start - Distance(age) * direction), 90), new(direction, 1), 0,
                    (float)(apocalypse ? Math.Max(0, 1 - 3 * age) : .4), 0, 0xFFFFFF,
                    GimmickStages.BeforeRails, 260, 1, false));
            }
        }
    }

    public static void AppendTextOverlays(
        GimmickDefinition? definition,
        Func<string, double> mod,
        List<NativeTextCommand> text,
        string font = "default")
    {
        if (definition == null) return;
        foreach (var overlay in definition.TextOverlays)
            if (EvaluateTextOverlay(overlay, mod, font) is { } command) text.Add(command);
    }

    /// <summary>Evaluate one already depth-sorted text overlay without emitting its neighbours again.</summary>
    public static NativeTextCommand? EvaluateTextOverlay(GimmickTextOverlay overlay, Func<string, double> mod,
        string font = "default")
    {
        double selector = overlay.IndexMod == null ? 0 : mod(overlay.IndexMod);
        if (!double.IsFinite(selector) || selector < 0 || selector >= overlay.Frames.Length || overlay.Alpha <= 0) return null;
        double alpha = overlay.Alpha * (overlay.AlphaMod == null ? 1 : mod(overlay.AlphaMod));
        if (!double.IsFinite(alpha) || alpha <= 0) return null;
        return new(overlay.Frames[(int)selector], (float)overlay.X, (float)overlay.Y, font, (float)overlay.Scale,
            overlay.ColorBgr, (float)alpha, overlay.Center ? 1 : 0, GimmickStages.Gui)
        {
            BottomColorBgr = overlay.BottomColorBgr,
            Outline = overlay.Outline,
            OutlineColorBgr = overlay.OutlineColorBgr,
            DrawOrder = SceneFrame.DrawOrderFromDepth(overlay.Depth, overlay.SortOrder)
        };
    }

    /// <summary>Stable descending room depth, using the half-open band (minimumDepth, maximumDepth].</summary>
    public static IEnumerable<GimmickRoomLayer> RoomLayersInRange(GimmickDefinition definition,
        int minimumDepth, int maximumDepth)
    {
        var range = LayerRange.FromDescendingDepth(minimumDepth, maximumDepth);
        return definition.RoomLayers.Where(layer => range.Includes(-(double)layer.Depth))
            .OrderByDescending(static layer => layer.Depth);
    }

    public static void AppendRoomLayers(
        GimmickDefinition? definition,
        IReadOnlyList<NativeEffectEvent> events,
        double timeMs,
        Func<string, double> mod,
        Func<GimmickScalar, double> scalar,
        Func<string, double> animationFrameForSpeedMod,
        List<NativeRoomLayerFrame> rooms)
    {
        if (definition == null) return;
        foreach (var layer in definition.RoomLayers)
            if (EvaluateRoomLayer(definition, layer, events, timeMs, mod, scalar, animationFrameForSpeedMod) is { } frame)
                rooms.Add(frame);
    }

    public static NativeRoomLayerFrame? EvaluateRoomLayer(GimmickDefinition definition, GimmickRoomLayer layer,
        IReadOnlyList<NativeEffectEvent> events, double timeMs, Func<string,double> mod, Func<GimmickScalar,double> scalar,
        Func<string,double> animationFrameForSpeedMod, int frameCount = 0, bool evaluateHiddenEffect = true)
    {
        if (IsFieldFill(definition, layer)) return null; // emitted once in the field pass
        // The drawing list has its own emission path. A drawing-only container must
        // never acquire an implicit opaque room fill when its sprite is absent.
        if (layer.Drawings.Count > 0 && string.IsNullOrEmpty(layer.Sprite) && !layer.FilterOnly) return null;
        double seconds = Math.Max(0, timeMs / 1000.0);
        double Bind(string key, double fallback) => layer.Bindings.TryGetValue(key, out var b) ? scalar(b) : fallback;
        double visibility = layer.VisibleMod is { } vm ? mod(vm) : layer.Visible ? 1 : 0;
        double opacity = double.IsFinite(visibility) && visibility >= .5
            ? layer.Alpha * (layer.AlphaMod is { } am ? mod(am) : 1) * Bind("alpha", 1) : 0;
        float alpha = double.IsFinite(opacity) ? (float)Math.Clamp(opacity, 0, 1) : 0;
        double frame = Bind("frame", layer.FrameMod is { } fm ? mod(fm)
            : layer.FrameSpeedMod is { } fs ? animationFrameForSpeedMod(fs) : seconds * layer.FramesPerSecond);
        if (!double.IsFinite(frame)) frame = 0;
        if (frameCount > 0) frame = (Math.Floor(frame) % frameCount + frameCount) % frameCount;
        string? layerSprite = layer.Sprite;
        if (layer.FrameSelectionEvent is { } selector && definition.Console is { AreaBackgrounds.Length: > 0 } console)
        {
            var bg = OperationConsoleState.Background(console, layerSprite ?? "", double.IsFinite(frame) ? (int)Math.Floor(frame) : 0,
                selector, events, timeMs, layer.FrameSelectionSeed);
            layerSprite = bg.Sprite;
            frame = bg.Frame;
        }
        double x = Bind("x", layer.OffsetX + seconds * layer.ScrollX);
        double y = Bind("y", layer.OffsetY + seconds * layer.ScrollY);
        if (!double.IsFinite(x) || !double.IsFinite(y) || Math.Abs(x) > float.MaxValue || Math.Abs(y) > float.MaxValue) return null;
        return new(layer.Name, layerSprite, layer.Depth, new((float)x, (float)y), alpha, (int)Math.Floor(frame),
            layer.ColorBgr, layer.Stretch, layer.TileHorizontal, layer.TileVertical, layer.FilterOnly,
            layer.Effect is { } effect && (alpha > 0 || evaluateHiddenEffect) ? RoomEffectEvaluator.ToShaderPass(effect, scalar) : null);
    }
}
