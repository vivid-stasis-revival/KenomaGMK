namespace KenomaGMK.Core;

/// <summary>
/// 谱面的六项统计（CHIP / TECH / STREAM / CHORD / BURST / GIMMICK）及综合值，对齐原版 GetSongStats。
/// </summary>
public sealed record SongStats(double Chip, double Tech, double Stream, double Chord, double Burst, double Gimmick, double Total)
{
    /// <summary>原版的远离零点半整数取整：正数 floor(v+.5)，负数 ceil(v-.5)。</summary>
    public static int Round(double v) => v >= 0 ? (int)Math.Floor(v + .5) : (int)Math.Ceiling(v - .5);

    public int RoundedChip => Round(Chip);
    public int RoundedTech => Round(Tech);
    public int RoundedStream => Round(Stream);
    public int RoundedChord => Round(Chord);
    public int RoundedBurst => Round(Burst);
    public int RoundedGimmick => Round(Gimmick);

    /// <summary>逐音符计数与每秒桶密度统计，时间均用毫秒计算。</summary>
    public sealed record Counts(int Bumpers, int HoldNotes, int HoldPieces, int NormalNotes, int NoteCount,
        int MultiNoteCount, int MultiHoldNoteCount, double PeakDensity, double AverageDensity, double PeakBeatDensity,
        double JackStat, double ChainStat, int JackCount, int ChainCount);

    /// <summary>遍历已按时间排序的音符提取原版 SongData 统计。</summary>
    public static Counts Measure(IEnumerable<Note> notes, double lengthSeconds)
    {
        int bumpers = 0, holdNotes = 0, holdPieces = 0, normalNotes = 0, noteCount = 0, multiNoteCount = 0, multiHoldNoteCount = 0;
        int bucketCount = Math.Max(1, (int)(lengthSeconds * 1000.0 / 1000.0));
        var buckets = new double[bucketCount];
        var beatBuckets = new double[bucketCount];
        var timings = new HashSet<double>();
        var holds = new List<(double Start, double End)>();
        var flat = new List<(int Lane, double Time)>();
        double msPerNote = 1;

        void Collide(double t)
        {
            if (!timings.Add(t)) multiNoteCount++;
            if (holds.Count == 0) return;
            var kept = new List<(double Start, double End)>(holds.Count);
            foreach (var (start, end) in holds)
            {
                if (end >= t) kept.Add((start, end));
                if (t >= start && t < end) multiHoldNoteCount++;
            }
            holds.Clear();
            holds.AddRange(kept);
        }

        void Density(double t, double weight)
        {
            int index = (int)Math.Floor(t / 1000.0);
            if (index < 0) return;
            for (int i = index; i < index + 4; i++)
                if (i >= 0 && i < buckets.Length) buckets[i] += weight;
            if (index < beatBuckets.Length) beatBuckets[index] += weight;
        }

        foreach (var n in notes)
        {
            double t = n.Time * 1000;
            switch (n.Type)
            {
                case 0 or 6:
                    noteCount++;
                    normalNotes++;
                    flat.Add((n.Lane, t));
                    bool wasMulti = timings.Contains(t);
                    Collide(t);
                    Density(t, 1.0 - (wasMulti ? .2 : 0));
                    break;
                case 1 or 7 or 8:
                    noteCount++;
                    bumpers++;
                    flat.Add((n.Lane + 4, t));
                    Collide(t);
                    Density(t, .75);
                    break;
                case 2:
                    noteCount += 2;
                    holdNotes++;
                    Collide(t);
                    Density(t, .85);
                    flat.Add((n.Lane, t));
                    double end = n.End * 1000;
                    holds.Add((t, end));
                    int pieces = (int)Math.Floor(Math.Max(0, end - t - 150.0) / msPerNote);
                    noteCount += pieces;
                    holdPieces += pieces;
                    break;
                case 3:
                    if (n.Extra.TryGetValue(1, out object? raw) && Convert.ToDouble(raw) is var bpm && double.IsFinite(bpm) && bpm != 0)
                        msPerNote = 60000.0 / bpm;
                    break;
            }
        }

        double jackStat = 0, chainStat = 0;
        int jackCount = 0, chainCount = 0;
        for (int i = 0; i + 1 < flat.Count; i++)
        {
            var (lane, time) = flat[i];
            var (nextLane, nextTime) = flat[i + 1];
            if (lane >= 4) continue;
            if (lane == nextLane)
            {
                jackCount++;
                jackStat += Math.Max(0, 1000.0 - (nextTime - time));
            }
            if ((lane is 0 or 1 && nextLane == 4) || (lane is 2 or 3 && nextLane == 6))
            {
                chainCount++;
                chainStat += Math.Max(0, 1000.0 - (nextTime - time));
            }
        }
        return new(bumpers, holdNotes, holdPieces, normalNotes, noteCount, multiNoteCount, multiHoldNoteCount,
            buckets.Length > 0 ? buckets.Max() : 0, buckets.Length > 0 ? buckets.Average() : 0,
            beatBuckets.Length > 0 ? beatBuckets.Max() : 0, jackStat, chainStat, jackCount, chainCount);
    }

    /// <summary>难度对总分指数的加成，BACKSTAGE 与 ENCORE 同值。</summary>
    public static double DifficultyMultiplier(string difficulty) => SongDifficulty.Normalize(difficulty) switch
    {
        "OPENING" => 0,
        "MIDDLE" => 1,
        "FINALE" => 2,
        "ENCORE" or "BACKSTAGE" => 2.5,
        _ => 0
    };

    /// <summary>由音符统计、时长、难度及演出权重计算六项与总分。</summary>
    public static SongStats Compute(Counts d, double lengthSeconds, string difficulty, string? chartId, double gimmickWeight)
    {
        double length = lengthSeconds, averageDensity = d.AverageDensity;
        if (chartId?.ToLowerInvariant() is "plaudite" or "n7")
        {
            length /= 2;
            averageDensity *= 2;
        }
        if (!(length > 0)) throw new InvalidDataException("Song length must be greater than zero to compute stats.");
        double note = d.NormalNotes, hold = d.HoldNotes, bumper = d.Bumpers, combo = d.NoteCount, multi = d.MultiNoteCount;
        double notesNoPiece = combo - d.HoldPieces;
        double basePower = (((notesNoPiece + averageDensity + (multi * .75)) / (length / 3.0)) * 4.0) / 1.25;
        double chip = Math.Pow(Math.Max((((note / 1.5) - (multi / 2.5)) / (length / 20.0)) + basePower - 20.0, 0), 1.025);
        double stream = Math.Pow(Math.Max(0, (averageDensity * 5.0) + (basePower / 2.0) - (Math.Clamp(multi, 0, 300) / 10.0) - 40.0), 1.025);
        double t1 = ((bumper / 2.0) + (hold / 2.0)) / (length / 20.0);
        double t2 = (((d.JackStat / 2300.0) + (d.ChainStat / 2300.0)) - Math.Max(0, (length - 180.0) / 2.5)) / 1.5;
        double tech = Math.Pow(Math.Max(0, t1 + basePower + t2 - 20.0), 1.025);
        double burst = (d.PeakDensity * 4.0) - 30.0;
        double chord = Math.Pow(Math.Max(0, (multi / 1.5 / (length / 20.0)) + basePower), 1.025);
        double gimmick = gimmickWeight > 0 ? Math.Pow(gimmickWeight, .77) : 0;
        double total = chip > 0
            ? Math.Pow((chip * .8) + (tech * .8) + stream + (chord * .5) + (burst * .5), 1.0 + (DifficultyMultiplier(difficulty) / 100.0))
            : 0;
        return new(chip, tech, stream, chord, burst, gimmick, total);
    }
}
