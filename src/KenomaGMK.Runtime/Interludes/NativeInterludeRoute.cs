using KenomaGMK.Core;
using KenomaGMK.Runtime.Definitions;
using KenomaGMK.Runtime.Sequence;

namespace KenomaGMK.Runtime.Interludes;

/// <summary>将可自动阅读的剧情停顿插入呈现时间，歌曲和谱面的秒坐标保持独立。</summary>
public sealed class NativeInterludeRoute
{
    public sealed record Entry(double SongTime, double PresentationStart, NativeInterludeSchedule Schedule)
    {
        public double Duration => Schedule.ResumeTime;
        public double End => PresentationStart + Duration;
    }
    public IReadOnlyList<Entry> Entries { get; }
    public sealed record Leg(double SongStart, double SongEnd, double PresentationStart, double Duration, bool Hold = false);
    public sealed record Seek(double From, double To, double PresentationTime, double FadeInSeconds);
    public IReadOnlyList<Leg> Legs { get; }
    public IReadOnlyList<Seek> Seeks { get; }
    readonly (double Time, bool Maximize)[] resolutionChanges;
    public bool HasChanges => Entries.Count > 0 || Seeks.Count > 0;

    public NativeInterludeRoute(Chart chart, IBeatClock bpm, IReadOnlyList<NativeInterludeDefinition> definitions,
        IReadOnlyList<NativeSequenceDefinition.SongSeek>? songSeeks = null)
    {
        var entries = new List<Entry>();
        var legs = new List<Leg>();
        var seeks = new List<Seek>();
        var scheduled = new List<(double Time, int Order, NativeInterludeDefinition? Definition, NativeSequenceDefinition.SongSeek? Seek)>();
        foreach (var e in chart.Mods.OrderBy(e => e.Beat).ThenBy(e => e.Order))
        {
            foreach (var definition in definitions.Where(d => d.Trigger == e.Name))
                scheduled.Add((Math.Max(definition.StartSongTime ?? 0, bpm.Time(e.Beat)), e.Order, definition, null));
            foreach (var seek in (songSeeks ?? []).Where(seek => seek.Trigger == e.Name))
                scheduled.Add((Math.Max(0, bpm.Time(e.Beat)), e.Order, null, seek));
        }
        double cursor = 0, presentation = 0, inserted = 0;
        foreach (var item in scheduled.OrderBy(item => item.Time).ThenBy(item => item.Order))
        {
            if (item.Time > cursor)
            {
                legs.Add(new(cursor, item.Time, presentation, item.Time - cursor));
                presentation += item.Time - cursor;
                cursor = item.Time;
            }
            if (item.Seek is { } seek)
            {
                seeks.Add(new(cursor, seek.Time, presentation, seek.FadeInSeconds));
                cursor = seek.Time;
            }
            else if (item.Definition is { } definition)
            {
                var schedule = new NativeInterludeSchedule(definition);
                if (schedule.ResumeTime <= 0) continue;
                entries.Add(new(cursor, presentation, schedule));
                legs.Add(new(cursor, cursor, presentation, schedule.ResumeTime, true));
                presentation += schedule.ResumeTime;
                inserted += schedule.ResumeTime;
            }
            if (entries.Count > 64 || seeks.Count > 64 || inserted > 3600 || presentation > 86400)
                throw new InvalidDataException("Native story route exceeds 64 controls, one hour of inserted story or 24 hours of playback.");
        }
        legs.Add(new(cursor, double.PositiveInfinity, presentation, double.PositiveInfinity));
        Entries = entries;
        Legs = legs;
        Seeks = seeks;
        // Resolution commands persist after the textbox and its trailing fade have gone.
        // Use presentation time: the song clock is frozen throughout the dialogue.
        resolutionChanges = entries.SelectMany(entry => entry.Schedule.Actions
                .Where(a => a.Action.Kind is "maximize-resolution" or "reset-resolution")
                .Select(a => (Time: entry.PresentationStart + a.Time, Maximize: a.Action.Kind == "maximize-resolution")))
            .OrderBy(a => a.Time).ToArray();
    }

    public bool MaximizeApplicationAt(double presentation)
    {
        for (int i = resolutionChanges.Length - 1; i >= 0; --i)
            if (presentation >= resolutionChanges[i].Time) return resolutionChanges[i].Maximize;
        return false;
    }

    public double SongAt(double presentation)
    {
        if (presentation < 0) return presentation;
        var leg = Legs.LastOrDefault(leg => leg.PresentationStart <= presentation) ?? Legs[0];
        return leg.Hold ? leg.SongStart : leg.SongStart + presentation - leg.PresentationStart;
    }

    public double PresentationAt(double song, bool afterHolds = false)
    {
        var candidates = new List<double>();
        foreach (var leg in Legs)
            if (leg.Hold)
            {
                if (leg.SongStart == song) candidates.Add(leg.PresentationStart + (afterHolds ? leg.Duration : 0));
            }
            else if (song >= leg.SongStart && song <= leg.SongEnd) candidates.Add(leg.PresentationStart + song - leg.SongStart);
        foreach (var seek in Seeks)
            if (seek.To > seek.From && song >= seek.From && song < seek.To) candidates.Add(seek.PresentationTime);
        return candidates.Count == 0 ? song : afterHolds ? candidates.Max() : candidates.Min();
    }

    public NativeInterludeState? At(double presentation)
    {
        var entry = Entries.LastOrDefault(e => e.PresentationStart <= presentation && presentation < e.PresentationStart + e.Schedule.TotalDuration);
        return entry == null ? null : entry.Schedule.Sample(presentation - entry.PresentationStart, entry.SongTime);
    }
}

public sealed class NativeInterludeSchedule
{
    public sealed record TimedAction(double Time, NativeInterludeAction Action);
    public NativeInterludeDefinition Definition { get; }
    public NativeSequenceDefinition Sequence { get; } = new();
    public IReadOnlyList<TimedAction> Actions { get; }
    public double ResumeTime { get; }
    public double TotalDuration { get; }

    public NativeInterludeSchedule(NativeInterludeDefinition definition)
    {
        Definition = definition;
        double time = 0;
        double? resume = null;
        var actions = new List<TimedAction>();
        foreach (var step in definition.Steps)
        {
            foreach (var action in step.Actions)
            {
                actions.Add(new(time, action));
                if (action.Kind == "resume") resume ??= time;
                if (action.Kind == "clear-text") Sequence.Story.Add(new(time, "interlude", step.Speaker, "", Clear: true));
            }
            if (step.Text != null) Sequence.Story.Add(new(time, "interlude", step.Speaker, step.Text));
            double actionDuration = step.Duration == null && step.Text == null
                ? step.Actions.Select(a => a.Duration).DefaultIfEmpty(0).Max() : 0;
            double duration = InterludeTiming.PreviewDuration(step.Duration,
                step.Text, actionDuration, definition.MinimumCueSeconds, definition.CharactersPerSecond, definition.PaddingSeconds);
            time += duration;
        }
        ResumeTime = resume ?? time;
        TotalDuration = Math.Max(time, ResumeTime);
        Sequence.StoryWindows.Add(new("interlude", 0, ResumeTime, ResumeTime, 122, 1));
        Actions = actions;
    }

    public NativeInterludeState Sample(double age, double songTime, bool keepVisible = false)
    {
        var scene = new PortraitScene(Definition.BackgroundSprite);
        foreach (var item in Actions)
        {
            if (item.Time > age) break;
            scene.Apply(item.Action, item.Time);
        }
        return new(Definition, Sequence, age, songTime, !keepVisible && age >= ResumeTime, scene.Background,
            scene.TintColor, scene.TintAt(age), scene.At(age).Select(p =>
                new NativeInterludePortrait(p.Sprite, p.X, p.Y, p.Scale, p.Mirror, p.Alpha, p.Frame)).ToArray());
    }
}

public sealed record NativeInterludePortrait(string Sprite, double X, double Y, double Scale, bool Mirror, double Alpha, int Frame = 0);
public sealed record NativeInterludeState(NativeInterludeDefinition Definition, NativeSequenceDefinition Sequence, double Age, double SongTime,
    bool Resumed, string? BackgroundSprite, uint TintColorBgr, double TintAlpha, IReadOnlyList<NativeInterludePortrait> Portraits);
