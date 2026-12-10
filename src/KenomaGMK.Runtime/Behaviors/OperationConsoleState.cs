using KenomaGMK.Graphics.Scene;
using KenomaGMK.Runtime.Definitions;
using KenomaGMK.Runtime.Particles;
using KenomaGMK.Runtime.Timeline;

namespace KenomaGMK.Runtime.Behaviors;

/// <summary>从谱面或步进事件采样控制台实例生命周期，支持向后跳转及实时播放。</summary>
public static class OperationConsoleState
{
    public static IEnumerable<CustomTimeline.Callback> Events(GimmickTimeline timeline, double time) =>
        timeline.Callbacks.Where(e => e.Time <= time);

    public static bool HasEvent(GimmickTimeline timeline, double time, string name) =>
        Events(timeline, time).Any(e => e.Name == name);

    public static bool HasEvent(IEnumerable<NativeEffectEvent> events, double timeMs, string name) =>
        events.Any(e => e.Name == name && e.TimeMs <= timeMs);

    public sealed record BackgroundFrame(string Sprite, int Frame);

    public static BackgroundFrame Background(OperationConsoleDefinition definition, string initial, int initialFrame,
        int? selectedSourceOrder, uint salt)
    {
        if (selectedSourceOrder is not { } order || definition.AreaBackgrounds.Length == 0)
            return new(initial, initialFrame);
        uint seed = unchecked((uint)order * 65537u + salt);
        int index = Math.Min(definition.AreaBackgrounds.Length - 1,
            (int)(ParticleMotion.Hash(seed) * definition.AreaBackgrounds.Length));
        return new(definition.AreaBackgrounds[index],
            definition.AreaFrames.Length == definition.AreaBackgrounds.Length ? definition.AreaFrames[index] : 0);
    }

    public static BackgroundFrame Background(OperationConsoleDefinition definition, string initial, int initialFrame,
        string callback, GimmickTimeline timeline, double time, uint salt)
    {
        var last = Events(timeline, time).LastOrDefault(e => e.Name == callback);
        return Background(definition, initial, initialFrame, last.Name == null ? null : last.SourceOrder, salt);
    }

    public static BackgroundFrame Background(OperationConsoleDefinition definition, string initial, int initialFrame,
        string callback, IEnumerable<NativeEffectEvent> events, double timeMs, uint salt)
    {
        var last = events.LastOrDefault(e => e.Name == callback && e.TimeMs <= timeMs);
        return Background(definition, initial, initialFrame, last == null ? null : last.SourceOrder, salt);
    }

    public sealed record Command(string Text, double Y);

    public static IReadOnlyList<Command> Commands(OperationConsoleDefinition definition, IReadOnlyList<int> activeIndices) =>
        activeIndices.Select((index, position) => new Command(
                index >= 0 && index < definition.Commands.Length ? definition.Commands[index].ToUpperInvariant() : "",
                3 + (activeIndices.Count - position - 1) * 10))
            .Where(c => c.Y < 180)
            .ToArray();

    public static IReadOnlyList<Command> Commands(OperationConsoleDefinition definition, GimmickTimeline timeline, double time)
        => Commands(definition,ActiveCommandIndices(timeline,time));

    public static IReadOnlyList<int> ActiveCommandIndices(GimmickTimeline timeline,double time)
    {
        var active = new List<int>();
        int current = 0;
        foreach (var e in Events(timeline, time))
        {
            if (e.Name == "sm_killcommand") active.Clear();
            if (e.Name == "sm_pushcommand") active.Add(current++);
        }
        return active;
    }
}
