using KenomaGMK.Core;

internal static class TimingAndScoreChecks
{
    internal static void Run()
    {
        void Check(bool ok, string msg) { if (!ok) throw new InvalidDataException("Core timing check failed: " + msg); }

        var iv = new IntervalIndex<int>([
            new(1, 0, 5, 0),
            new(2, 2, 2, 1),
            new(3, 4, 10, 2)
        ]);
        Check(iv.Overlap(3, 4).Select(static e => e.Value).SequenceEqual([1, 3]), "IntervalIndex overlap");
        Check(iv.TryUpdate([new(10, 0, 6, 0), new(2, 2, 2, 1), new(3, 4, 10, 2)]), "IntervalIndex incremental update");
        Check(iv.Overlap(5.5, 5.5).Select(static e => e.Value).SequenceEqual([10, 3]), "IntervalIndex updated maxEnd");

        var chart = new Chart();
        chart.Notes.Add(new(0.5, 0, 0, 0.5, Note.EmptyExtra));
        chart.Notes.Add(new(1.0, 2, 1, 2.5, Note.EmptyExtra));
        chart.Notes.Add(new(1.5, 6, 2, 1.5, Note.EmptyExtra));
        chart.Mods.Add(new(0, 0, "linear", 0, 0, "prx", -1, 0));
        chart.Mods.Add(new(2, 0, "linear", 0, 0, "pry", -1, 1));
        var bpm = new BpmMap(chart, 120, 0);
        var notes = new NoteIndex(chart.Notes, bpm);
        Check(notes.Count == 3 && notes.Runtime.Length == 3 && notes.Candidates(1.2, 2.0).Count() == 2, "NoteIndex & Runtime");
        Check(Math.Abs((notes.NearestBeat(2.2, bpm) ?? 0) - 2.0) < 1e-6, "NoteIndex NearestBeat");

        var score = new ScoreState(chart, bpm);
        var fork = score.ForkForRender();
        Check(score.NoteCount == 6 && score.Combo(2.5) == fork.Combo(2.5), "ScoreState hold ticks & fork");
        Check(score.AccScore(10) > 0 && score.ExScore(10) == score.Judged(10) * 3, "ScoreState rolling metrics");
        Check(score.HitsBetween(1.4, 1.6, includeHoldTicks: true).Any(static h => h.Kind == ScoreState.HitKind.Mine), "ScoreState mine window");

        var density = new EventDensity(chart, bpm);
        var bins = density.Bins(2, 2);
        Check(bins.Length == 2 && bins[0] == 1 && bins[1] == 1 && density.Peak == 1, "EventDensity");

        Check(ProxyCropDefaults.Matches((double)(float)0.08, 0.08), "ProxyCropDefaults float32 rounding");
        Check(DensePreview.ValidStackLayers(9999) == DensePreview.MaxStackLayers, "DensePreview bounds");
        Check(Math.Abs(NoteMovement.X((_, _) => 0, bpm, 0, 0, 0)) < 1e-9, "NoteMovement direct sampler");
        Console.WriteLine("PASS Core interval, note index, score & density checks");
    }
}
