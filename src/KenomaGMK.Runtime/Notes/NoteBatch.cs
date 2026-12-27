using KenomaGMK.Core;
using KenomaGMK.Graphics.Notes;
using KenomaGMK.Native;
using KenomaGMK.Runtime.Definitions;
using KenomaGMK.Runtime.Timeline;
using static KenomaGMK.Runtime.Notes.NoteFrameEvaluator;

namespace KenomaGMK.Runtime.Notes;

/// <summary>Stable replay queue indices in chart-time order. Holds retain signed tail
/// times in the motion index; only their judgment end is clamped to the head.</summary>
public sealed class ReplayNoteIndex
{
    readonly List<int>[] queues = Enumerable.Range(0, 7).Select(_ => new List<int>()).ToArray();
    readonly NoteHoldPhase[] phases;
    internal NoteIndex Index { get; }

    public ReplayNoteIndex(IEnumerable<Note> source, bool mirror)
    {
        var ordered = new List<Note>();
        foreach (var n in source.OrderBy(static n => n.Time))
        {
            if (!NoteArtwork.IsPlayable(n.Type)) continue;
            int button = NoteArtwork.ReplayLane(n.Type, n.Lane, mirror);
            if ((uint)button >= queues.Length) throw new InvalidDataException("Replay note outside seven lanes");
            queues[button].Add(ordered.Count);
            int lane = button >= 4 ? button - 4 : button;
            ordered.Add(lane == n.Lane ? n : n with { Lane = lane });
        }
        phases = new NoteHoldPhase[ordered.Count];
        Index = new(ordered);
    }

    public static float LaneX(int button) => NoteGeometry.LaneX(button >= 4, button >= 4 ? button - 4 : button);
    public void Reset() => Array.Clear(phases);
    public void Observe(int button, int ordinal, int part)
    {
        // A tick may be recorded after an early release; it must not restart the hold.
        if (part == 1 || (uint)button >= queues.Length || (uint)ordinal >= queues[button].Count) return;
        phases[queues[button][ordinal]] = part == 2 ? NoteHoldPhase.Released : NoteHoldPhase.Held;
    }

    internal NoteHoldPhase Phase(int order) => phases[order];
}

public readonly record struct NoteWindow(double Start, double End, double DimAt = double.PositiveInfinity);

public interface INoteBatchSink
{
    void Line(DrivenJudgmentLine line);
    void Draw(in NoteDrawCommand command, int skin);
}

public enum NoteBatchStage { Candidates, Native, Geometry }
public interface INoteBatchMetrics
{
    void Begin(NoteBatchStage stage);
    void End();
    void Count(int candidates, int visible);
}

/// <summary>One reusable scratch buffer per renderer. Prepare once per sampled frame,
/// then draw the held and incoming passes without retaining any previous note decisions.</summary>
public sealed class NoteBatch
{
    const int Capacity = 4096;
    readonly MotionInput[] lanes = new MotionInput[NoteGeometry.LogicalLaneCount];
    readonly double[] alpha = new double[NoteGeometry.LogicalLaneCount];
    readonly NoteHoldPhase[] phases = new NoteHoldPhase[Capacity];
    readonly Note[] candidates = new Note[Capacity];
    readonly uint[] indices = new uint[Capacity];
    readonly MotionInput[] inputs = new MotionInput[Capacity];
    readonly MotionOutput[] outputs = new MotionOutput[Capacity];
    NoteFrameState frame;
    GimmickTimeline timeline = null!;
    double songTime;
    int skin;

    public void Prepare(GimmickTimeline map, GimmickDefinition? definition, double time, double songSeconds,
        double visualDelayMs, double alignment, bool legacyAvailable, IReadOnlyList<string> skinNames)
    {
        timeline = map;
        songTime = songSeconds;
        frame = EvaluateFrame(map, definition, time, visualDelayMs, alignment, legacyAvailable, lanes, alpha, songSeconds);
        skin = ResolveSkinIndex(frame.NativeSkinName, frame.CustomSkinIndex, skinNames, legacyAvailable);
    }

    public void DrawPass<T>(ReplayNoteIndex replay, double judgeMs, bool held, bool partial, ref T sink,
        ChartEngineMode mode = ChartEngineMode.Auto) where T : INoteBatchSink =>
        Compile(replay.Index, replay, judgeMs, held, partial, false, 1, null, ref sink, mode, null);

    public void DrawPass<T>(NoteIndex index, bool held, bool partial, bool interactive, int layers,
        Func<int, Note, NoteWindow>? auto, ref T sink, ChartEngineMode mode = ChartEngineMode.Auto,
        INoteBatchMetrics? metrics = null) where T : INoteBatchSink =>
        Compile(index, null, 0, held, partial, interactive, layers, auto, ref sink, mode, metrics);

    void Compile<T>(NoteIndex index, ReplayNoteIndex? replay, double judgeMs, bool held, bool partial,
        bool interactive, int layers, Func<int, Note, NoteWindow>? auto, ref T sink, ChartEngineMode mode,
        INoteBatchMetrics? metrics) where T : INoteBatchSink
    {
        if (timeline == null) throw new InvalidOperationException("Prepare the note frame first");
        if (TryBuildDrivenLine(frame, held, out var line)) sink.Line(line);
        // Replay visibility follows recorded hits. Keep the calibration margin on
        // the earlier of the scroll and music clocks, including during freezes.
        var window = replay == null ? ComputeCandidateWindow(frame, lanes, held, auto != null)
            : new NoteCandidateWindow(Math.Min(frame.ScrollTime, songTime) - .350,
                ComputeLatestStart(frame, lanes), !held);
        var it = (window.UsePreviewSpans
            ? index.PreviewSpans(window.FromSeconds, window.ToSeconds, layers, interactive)
            : index.PreviewVisible(window.FromSeconds, window.ToSeconds, layers, interactive)).GetEnumerator();
        var runtime = interactive ? index.PreviewRuntime ?? index.Runtime : index.Runtime;
        bool more = true;
        while (more)
        {
            int count = 0;
            bool indexed = frame.Warp == null;
            metrics?.Begin(NoteBatchStage.Candidates);
            while (count < Capacity && (more = it.MoveNext()))
            {
                var entry = it.Current;
                var note = entry.Value.Note;
                NoteHoldPhase phase;
                if (replay != null)
                {
                    phase = replay.Phase(entry.Order);
                    if (!InReplayPass(note.Type, phase, held, judgeMs, note.JudgementEnd * 1000)) continue;
                }
                else
                {
                    var visibility = auto?.Invoke(entry.Order, note) ?? new NoteWindow(note.Time, note.JudgementEnd);
                    var decision = FilterCandidate(note, visibility.Start, visibility.End, visibility.DimAt,
                        held, auto != null, frame, out phase);
                    if (decision == NoteCandidateDecision.StopScan) { more = false; break; }
                    if (decision == NoteCandidateDecision.Skip) continue;
                }
                phases[count] = phase;
                candidates[count] = note;
                indices[count++] = (uint)it.CurrentIndex;
                indexed &= IsIndexedLane(note);
            }
            if (!indexed)
                for (int i = 0; i < count; i++) inputs[i] = BuildMotionInput(timeline, frame, lanes, candidates[i]);
            metrics?.End();
            if (count == 0) break;
            try
            {
                bool measureNative = metrics != null && mode != ChartEngineMode.Managed && NoteMotion.NativeAvailable;
                if (measureNative) metrics!.Begin(NoteBatchStage.Native);
                if (indexed)
                    NoteMotion.EvaluateIndexed(frame.MotionParameters, runtime, indices.AsSpan(0,count),
                        lanes, frame.ScrollTime, outputs.AsSpan(0,count), mode);
                else NoteMotion.Evaluate(frame.MotionParameters, inputs.AsSpan(0,count), outputs.AsSpan(0,count), mode);
                if (measureNative) metrics!.End();

                metrics?.Begin(NoteBatchStage.Geometry);
                int visible = 0;
                for (int i = 0; i < count; i++)
                {
                    var n = candidates[i];
                    var motion = outputs[i];
                    if (frame.Custom && (frame.DrawStopMs > -double.MaxValue || frame.DrawUntilMs < double.MaxValue))
                    {
                        var input = indexed ? BuildMotionInput(timeline, frame, lanes, n) : inputs[i];
                        if (!ApplyDistanceLimits(frame, input, held, ref motion)) continue;
                    }
                    bool draw = TryBuildDrawCommand(timeline, frame, alpha, n, motion, phases[i],
                        held, partial, out bool onScreen, out var command);
                    if (onScreen) visible++;
                    if (draw) sink.Draw(command, skin);
                }
                metrics?.End();
                metrics?.Count(count, visible);
            }
            finally { Array.Clear(candidates, 0, count); }
        }
    }
}
