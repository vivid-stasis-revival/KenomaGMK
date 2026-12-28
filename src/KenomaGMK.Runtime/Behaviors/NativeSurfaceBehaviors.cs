using System.Numerics;
using KenomaGMK.Graphics.Scene;
using KenomaGMK.Runtime.Definitions;
using KenomaGMK.Runtime.Timeline;

namespace KenomaGMK.Runtime.Behaviors;

/// <summary>Reusable scratch for special surface passes outside the regular component stages.
/// A returned frame borrows these lists until the next call. One instance per renderer.</summary>
public sealed class NativeSurfaceBehaviors
{
    public readonly record struct DesktopFrame(SceneFrame Commands, string? Title, GimmickShaderMode? WindowShader)
    {
        public const int TitleWidth = 324, TitleHeight = 196;
        public static Vector4 TitleRect => new(-2, -14, TitleWidth, TitleHeight);
    }

    static readonly IReadOnlyDictionary<string, double> Empty = new Dictionary<string, double>();
    readonly List<NativeSpriteCommand> sprites = [];
    readonly List<NativeTextCommand> texts = [];
    readonly List<NativeRectCommand> rects = [];
    readonly List<NativeSurfaceCommand> surfaces = [];

    // null means the ordinary jacket should be drawn. An empty list means an
    // authored skipIndex: the configured jacket deliberately draws nothing.
    public IReadOnlyList<NativeSpriteCommand>? Jacket(GimmickTimeline timeline,
        NativeOfflineBehaviorState state, double seconds)
    {
        var profile = timeline.Native;
        if (profile?.Behavior("multiply-jacket") is not { } component) return null;
        int? frames = null;
        var selection = state.JacketSelection;
        if (selection == null)
        {
            if (!profile.Sprites.TryGetValue(component.Sprite("atlas"), out var atlas) ||
                atlas.Frames.Count == 0 || !double.IsFinite(timeline.Get(component.Mod("frame"), seconds)))
                return null;
            frames = atlas.Frames.Count;
        }
        sprites.Clear();
        int order = 0;
        NativeBehaviorEmitter.EmitMultiplyJacket(profile.Data, component, selection?.At(seconds) ?? 0,
            name => timeline.Get(name, seconds), sprites, ref order, frames);
        return sprites;
    }

    public DesktopFrame? Desktop(GimmickTimeline timeline, double seconds, string clockText, float lineHeight)
    {
        if (timeline.Native?.Data is not { Desktop: { } spec } definition) return null;
        sprites.Clear();
        texts.Clear();
        rects.Clear();
        surfaces.Clear();
        double beat = timeline.Bpm.Beat(seconds);
        int order = 0;
        NativeBehaviorEmitter.EmitDesktop(definition, beat, timeline.Difficulty, lineHeight,
            name => timeline.Get(name, seconds), clockText, sprites, rects, texts, surfaces, ref order);
        foreach (var surface in surfaces)
            if (surface.Source != "application")
                throw new InvalidDataException("Unknown desktop surface: " + surface.Source);
        var frame = new SceneFrame(seconds * 1000, beat, false, false, [], Empty, sprites, [])
            { Text = texts, Rectangles = rects, Surfaces = surfaces };
        return new(frame, texts.Find(static t => t.Transform.HasValue)?.Text, spec.WindowShader);
    }
}
