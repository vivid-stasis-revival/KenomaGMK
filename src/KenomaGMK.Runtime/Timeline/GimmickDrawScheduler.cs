using KenomaGMK.Core;
using KenomaGMK.Graphics.Scene;
using KenomaGMK.Runtime.Behaviors;
using KenomaGMK.Runtime.Definitions;
using KenomaGMK.Runtime.Events;

namespace KenomaGMK.Runtime.Timeline;

/// <summary>将已排序的回调转换为指定合成阶段的绘制命令。</summary>
public sealed class GimmickDrawScheduler
{
    private readonly GimmickDefinition definition;
    private readonly GimmickDrawing[] fieldFills;
    private readonly double maximumLifetime;
    readonly GimmickTextOverlay[] guiText;

    public GimmickDrawScheduler(GimmickDefinition definition)
    {
        this.definition = definition;
        guiText = definition.TextOverlays.OrderByDescending(t => t.Depth).ThenBy(t => t.SortOrder).ToArray();
        fieldFills = definition.RoomLayers.Where(l => GimmickStageEmitter.IsFieldFill(definition, l))
            .Select(GimmickStageEmitter.FieldFill).ToArray();
        maximumLifetime = definition.Callbacks.Values.SelectMany(items => items).Select(drawing => drawing.Lifetime).DefaultIfEmpty(0).Max();
    }

    public IReadOnlyList<GimmickDrawCommand> At(GimmickTimeline timeline, double time, string stage, bool notes)
    {
        var commands = new List<GimmickDrawCommand>();
        var latest = new Dictionary<GimmickDrawing, int>();
        foreach (var drawing in definition.Overlays)
            if (Visible(drawing, stage, notes))
                commands.Add(new(drawing, time, -1));
        foreach (var drawing in fieldFills)
            if (Visible(drawing, stage, notes))
                commands.Add(new(drawing, time, -1));

        var callbacks = timeline.Callbacks;
        var cancelled = new CallbackCancellation();
        if (definition.CallbackCancels.Count != 0)
            foreach (var signal in callbacks)
            {
                if (signal.Time > time) break;
                cancelled.Record(signal.Name, signal.Time, signal.Index, definition.CallbackCancels);
            }

        for (int index = SortedSearch.LowerBound(callbacks, time - maximumLifetime, static item => item.Time); index < callbacks.Count
            && callbacks[index].Time <= time; index++)
        {
            var callback = callbacks[index];
            if (cancelled.IsCancelled(callback.Name, callback.Time, callback.Index)) continue;
            if (!definition.Callbacks.TryGetValue(callback.Name, out var drawings)) continue;
            double age = time - callback.Time;
            foreach (var drawing in drawings)
            {
                if (!Visible(drawing, stage, notes) || age >= drawing.Lifetime || drawing.EventValue is { } value && value != callback.Value
                    || drawing.SuppressRanges.Any(range => range.Contains(callback.Time)))
                    continue;
                commands.Add(new(drawing, age, callback.Index));
                if (drawing.LatestOnly) latest[drawing] = callback.Index;
            }
        }
        return commands.Where(command => !command.Drawing.LatestOnly || command.EventIndex < 0
                || latest.GetValueOrDefault(command.Drawing, -1) == command.EventIndex)
            .OrderByDescending(command => command.Drawing.Depth)
            .ThenBy(command => command.Drawing.SortOrder)
            .ToArray();
    }

    /// <summary>Resolve lifecycle, alpha and frame wrapping for a sprite in the
    /// offline timeline. Resource availability is supplied by the current atlas.</summary>
    public NativeSpriteCommand? Evaluate(GimmickTimeline timeline, double time, GimmickDrawing drawing,
        double age, int eventIndex, int frameCount)
    {
        if (frameCount <= 0 || !GimmickLifecycle.At(drawing.Lifecycle, timeline.Callbacks, time)) return null;
        double Mod(string name) => timeline.Get(name, time);
        // The external track multiplies the tween/binding result, not its initial value.
        double alpha = timeline.EvaluateDrawing(drawing, "alpha", age, time)
            * (drawing.AlphaMod == null ? 1 : Mod(drawing.AlphaMod));
        return GimmickStageEmitter.EvaluateDrawing(drawing, age, time * 1000, eventIndex, Mod,
            scalar => timeline.EvaluateScalar(scalar, time), resetAnimation: definition.Behavior("reset-animation"),
            timeAtBeat: timeline.Bpm.Time, frameCount: frameCount, resolvedAlpha: alpha);
    }

    /// <summary>Merge text with callback and overlay sprites. Equal keys preserve
    /// declaration order and sprites precede text on exact ties, as in SceneFrame.</summary>
    public void Execute<T>(GimmickTimeline timeline, double time, string stage, bool notes,
        Func<string,int> frames, T sink) where T : ISceneStageSink
    {
        var text = stage == GimmickStages.Gui ? guiText : Array.Empty<GimmickTextOverlay>();
        int index = 0;
        double Mod(string name) => timeline.Get(name,time);
        foreach (var command in At(timeline,time,stage,notes))
        {
            var drawing = command.Drawing;
            while (index < text.Length && (text[index].Depth > drawing.Depth ||
                text[index].Depth == drawing.Depth && text[index].SortOrder < drawing.SortOrder))
            {
                if (GimmickStageEmitter.EvaluateTextOverlay(text[index++],Mod) is {} label) sink.Draw(label);
            }
            if (Evaluate(timeline,time,drawing,command.Age,command.EventIndex,frames(drawing.Sprite)) is {} sprite)
                sink.Draw(sprite);
        }
        while (index < text.Length)
            if (GimmickStageEmitter.EvaluateTextOverlay(text[index++],Mod) is {} label) sink.Draw(label);
    }

    private static bool Visible(GimmickDrawing drawing, string stage, bool notes) => drawing.Stage == stage && (!drawing.NotesOnly || notes);
}
