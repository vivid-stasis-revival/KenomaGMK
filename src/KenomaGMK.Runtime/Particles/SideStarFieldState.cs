using KenomaGMK.Core;
using KenomaGMK.Runtime.Effects;
using KenomaGMK.Runtime.Timeline;

namespace KenomaGMK.Runtime.Particles;

/// <summary>以固定种子和 60 Hz 步长预计算 o_sg_star 状态，跳转不会改变随机序列。</summary>
public sealed class SideStarFieldState
{
    public sealed record Position(double Time, double X, double Y, double Travel);

    public sealed class Star
    {
        public double Birth { get; init; }
        public double Death { get; set; } = double.PositiveInfinity;
        public double Speed { get; init; }
        public int Frame { get; init; }
        public int Side { get; init; }
        public bool FromSpawner { get; init; }
        public double Hue { get; init; }
        public double BirthTravel { get; init; }
        public List<Position> Positions { get; } = [];
    }

    public sealed record Pose(double X, double Y, double Angle, double Alpha, double Hue, int Frame, bool FromSpawner);

    internal const uint InitialSeed = 27171;
    static int Integer(ref uint seed, int min, int max) =>
        min + Math.Min(max - min, (int)((double)ParticleMotion.Hash(seed++) * (max - min + 1)));

    static int SideX(ref uint seed, int side) => Integer(ref seed, 0, 109) + 211 * side;

    // 6222: starspawn rolls X before speed; the automatic spawner rolls speed, then side and X.
    internal static (int Side, int X, int Y, int Frame, double Speed, double Hue) NextStar(
        ref uint seed, int? side, double low, double high)
    {
        bool automatic = !side.HasValue;
        int chosen = side.GetValueOrDefault();
        int x = automatic ? 0 : SideX(ref seed, chosen);
        double speed = low + (high - low) * ParticleMotion.Hash(seed++);
        if (automatic)
        {
            chosen = Integer(ref seed, 0, 1) == 1 ? 0 : 1;
            x = SideX(ref seed, chosen);
        }
        int y = automatic ? Integer(ref seed, -100, 80) : Integer(ref seed, -10, 90);
        return (chosen, x, y, Integer(ref seed, 0, 3), speed, (x * .6 + 180) * .7 / 255);
    }

    // SGStar (type 12) overrides particle_system_remove: re-roll positions, not hue or lifetime.
    internal static (int X, int Y) Relocate(ref uint seed, int side) =>
        (SideX(ref seed, side), Integer(ref seed, 0, 180));

    internal static bool OutsideStrip(double y) => y is < -100 or > 190;

    public List<Star> Stars { get; } = [];
    readonly GimmickTimeline timeline;
    readonly double[] travel;

    public SideStarFieldState(GimmickTimeline timeline, Chart chart, double duration)
    {
        this.timeline = timeline;
        int ticks = (int)Math.Ceiling(Math.Clamp(duration, 0, 3600) * 60);
        travel = new double[ticks + 1];
        var alive = new List<Star>();
        var events = timeline.Callbacks.Where(e => e.Name is "sides" or "starspawn").ToArray();
        int cursor = 0;
        uint seed = InitialSeed;
        double timer = 0;
        void Spawn(double time, int tick, int? side)
        {
            if (Stars.Count >= 100000) return;
            var birth = NextStar(ref seed, side, timeline.Get("starspd_low", time), timeline.Get("starspd_high", time));
            var star = new Star
            {
                Birth = time,
                Frame = birth.Frame,
                Side = birth.Side,
                FromSpawner = !side.HasValue,
                Hue = birth.Hue,
                Speed = birth.Speed,
                BirthTravel = travel[tick]
            };
            star.Positions.Add(new(time, birth.X, birth.Y, travel[tick]));
            Stars.Add(star);
            alive.Add(star);
        }
        for (int tick = 0; tick <= ticks; tick++)
        {
            double time = tick / 60.0;
            double pause = timeline.Get("star_pause", time);
            if (!double.IsFinite(pause)) pause = 0;
            if (tick > 0) travel[tick] = travel[tick - 1] + pause;
            while (cursor < events.Length && events[cursor].Time <= time)
            {
                var e = events[cursor++];
                if (e.Name == "sides")
                {
                    for (int side = 0; side < 2; side++)
                    {
                        foreach (var star in alive)
                        {
                            if (star.Side != side) continue;
                            var position = Relocate(ref seed, side);
                            star.Positions.Add(new(time, position.X, position.Y, travel[tick]));
                        }
                    }
                }
                else
                {
                    double count = Math.Max(0, Math.Round(e.Value, MidpointRounding.ToEven));
                    if (!double.IsFinite(count) || count > 4096 || Stars.Count + count * 2 > 100000)
                    {
                        chart.Diagnostics.Add(new("native-stargazers", 0, "Star callback exceeds the source-preview particle budget.", true));
                        continue;
                    }
                    for (int pair = 0; pair < count; pair++)
                    {
                        Spawn(time, tick, 0);
                        Spawn(time, tick, 1);
                    }
                }
            }
            for (int i = alive.Count - 1; i >= 0; i--)
            {
                var star = alive[i];
                var at = star.Positions[^1];
                if (time - star.Birth >= 4 || OutsideStrip(at.Y + star.Speed * (travel[tick] - at.Travel)))
                {
                    star.Death = time;
                    alive.RemoveAt(i);
                }
            }
            double interval = timeline.Get("sg_starspawner", time);
            if (tick > 0 && RoomVisibility.Enabled(pause) && double.IsFinite(interval) && interval > 0)
            {
                timer--;
                while (timer <= 0 && Stars.Count < 100000)
                {
                    Spawn(time, tick, null);
                    timer += interval;
                }
            }
        }
        if (Stars.Count >= 100000) chart.Diagnostics.Add(new("native-stargazers", 0, "Star simulation exceeds 100000 particles.", true));
    }

    public IEnumerable<Pose> At(double time, bool fromSpawner)
    {
        int tick = Math.Clamp((int)Math.Floor(Math.Max(0, time) * 60 + 1e-8), 0, travel.Length - 1);
        foreach (var star in Stars)
        {
            if (star.Birth > time) break;
            if (star.FromSpawner != fromSpawner || time >= star.Death) continue;
            var at = star.Positions.Last(p => p.Time <= time);
            double age = time - star.Birth;
            double alpha = Math.Clamp(Math.Min(2 * age, 2 - age / 2), 0, 1);
            if (alpha > 0)
                yield return new(at.X, at.Y + star.Speed * (travel[tick] - at.Travel),
                    star.Speed * (travel[tick] - star.BirthTravel) * 4, alpha, star.Hue, star.Frame, star.FromSpawner);
        }
    }

    public static double? EndBlipBirth(GimmickTimeline timeline, double time)
    {
        var match = timeline.Callbacks.LastOrDefault(e => e.Name == "sg_endblip" && e.Time <= time);
        return match.Name != null ? match.Time : null;
    }
}
