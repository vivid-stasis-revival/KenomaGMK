using KenomaGMK.Core;
using KenomaGMK.Runtime.Definitions;
using KenomaGMK.Runtime.Events;

namespace KenomaGMK.Runtime.Timeline;

/// <summary>将已排序的回调转换为指定合成阶段的绘制命令。</summary>
public sealed class GimmickDrawScheduler
{
    private readonly GimmickDefinition definition;
    private readonly GimmickDrawing[] fieldFills;
    private readonly double maximumLifetime;

    public GimmickDrawScheduler(GimmickDefinition definition)
    {
        this.definition = definition;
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

    private static bool Visible(GimmickDrawing drawing, string stage, bool notes) => drawing.Stage == stage && (!drawing.NotesOnly || notes);
}
