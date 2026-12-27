using System.Globalization;

namespace KenomaGMK.Core;

/// <summary>CGMK velocity changes in milliseconds. Prefix integrals are seekable even across stops and reversals.</summary>
public sealed class VsvScroll
{
    readonly record struct Point(double Time, double Speed, double Distance);
    readonly Point[] points;
    readonly bool monotonic;

    VsvScroll(List<Point> changes)
    {
        if (!changes.Any(p => p.Time <= 0)) changes.Add(new(0,1,0));
        points = changes.OrderBy(p => p.Time).ToArray();
        monotonic = points.All(p => p.Speed >= 0);
        for (int i=1; i<points.Length; ++i)
            points[i] = points[i] with { Distance = Integrate(points[i-1],points[i].Time) };
    }

    static double Integrate(Point p, double time) => p.Distance + (time-p.Time)*p.Speed;
    public double At(double milliseconds)
    {
        int index = SortedSearch.UpperBound(points, milliseconds, static p => p.Time) - 1;
        return Integrate(points[Math.Max(0,index)],milliseconds);
    }

    // The rightmost inverse includes every note on a flat stop. Reversals need a full scan.
    public double LastTimeAtOrBelow(double distance)
    {
        if (!monotonic || !double.IsFinite(distance)) return double.PositiveInfinity;
        int index = SortedSearch.UpperBound(points, distance, static p => p.Distance) - 1;
        var p = points[Math.Max(0,index)];
        return p.Speed == 0 ? double.PositiveInfinity : p.Time + (distance-p.Distance)/p.Speed;
    }

    public static VsvScroll? Load(string? root, string difficulty, Action<Diagnostic> report)
    {
        if (root == null || SongResources.Existing(root, difficulty + ".vsv") is not { } file) return null;
        try
        {
            if (new FileInfo(file).Length > 4 * 1024 * 1024) throw new InvalidDataException("VSV exceeds 4 MiB.");
            return Parse(File.ReadLines(file));
        }
        catch (Exception ex) when (ex is InvalidDataException or IOException or UnauthorizedAccessException)
        {
            report(new(file, 0, ex.Message, true));
            return null;
        }
    }

    public static VsvScroll Parse(IEnumerable<string> lines)
    {
        const int limit = 4_000_000;
        var changes = new List<Point>();
        int line = 0;
        InvalidDataException Invalid() => new($"Invalid VSV command or sample budget exceeded at line {line}.");
        foreach (string raw in lines)
        {
            line++;
            string row = raw.Trim().Replace(" ","");
            if (row.Length == 0 || row.StartsWith("//", StringComparison.Ordinal)) continue;
            int open = row.IndexOf('(');
            if (open <= 0 || !row.EndsWith(')') || changes.Count >= limit) throw Invalid();
            var args = row[(open+1)..^1].Split(',');
            double Number(int i) => double.TryParse(args[i], NumberStyles.Float, CultureInfo.InvariantCulture, out var n)
                && double.IsFinite(n) ? n : throw Invalid();
            if (row[..open] == "addVelo" && args.Length == 2)
            {
                changes.Add(new(Number(0),Number(1),0));
                continue;
            }
            if (row[..open] != "addVeloTween" || args.Length is <4 or >6) throw Invalid();
            double start=Number(0), end=Number(1), from=Number(2), to=Number(3);
            string ease = args.Length >= 5 ? Easings.Normalize(args[4]) : "linear";
            double step = args.Length == 6 ? Number(5) : 32;
            double duration=end-start;
            if (end < start) (start,end)=(end,start);
            double samples=Math.Floor((end-start)*step);
            if (!Easings.IsKnown(ease) || step<=0 || !double.IsFinite(samples) || samples >= limit-changes.Count)
                throw Invalid();
            for (int i=0; i<=samples; ++i)
            {
                double dt=i/step;
                double speed = duration==0 ? to : from+(to-from)*Easings.Eval(ease,dt/duration);
                if (!double.IsFinite(speed)) throw Invalid();
                changes.Add(new(start+dt,speed,0));
            }
        }
        return new(changes);
    }
}
