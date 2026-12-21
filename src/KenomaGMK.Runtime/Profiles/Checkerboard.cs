using KenomaGMK.Core;
using KenomaGMK.Runtime.Definitions;
using KenomaGMK.Runtime.Particles;
using KenomaGMK.Runtime.Timeline;

namespace KenomaGMK.Runtime.Profiles;

/// <summary>可复用棋盘格的确定性更新时刻表及网格帧计算。</summary>
public sealed class Checkerboard
{
    // The two native paths share the post-particle, pre-zoom checker slot.
    // With no fixed native mode, custom charts still select it on their timeline.
    internal static int NativeMode(GimmickDefinition definition) => definition.CheckerMode ?? 1;
    public string[] Frames { get; private set; } = [];
    public List<double> Updates { get; } = [];
    public bool Enabled { get; private set; }
    public int? FixedMode { get; private set; }
    public bool Ready => Enabled && Frames.Length == 3;

    /// <summary>按时间轴上的 angelstar_checker_set 轨道和可选源图片构建棋盘刷新表。</summary>
    public static Checkerboard Load(string objectName, bool enabledInCustom, NativeGimmickProfile? native,
        IReadOnlyList<ModSegment>? checkerSetSegments, Chart chart, string assetsRoot,
        string? gimmickExtrasRoot = null, ImageSizeReader? readImageSize = null, bool requireTiles = true,
        bool? unlimited = null)
    {
        var result = new Checkerboard
        {
            Enabled = (objectName == "obj_custom_gimmick" && enabledInCustom) || native?.Data?.Checkerboard == true
        };
        if (native?.Data?.Checkerboard == true) result.FixedMode = NativeMode(native.Data);
        if (!result.Enabled) return result;

        if (requireTiles && readImageSize != null)
        {
            string root = gimmickExtrasRoot ?? Path.Combine(assetsRoot, "GimmickExtras");
            string[] frames = objectName != "obj_custom_gimmick" && native?.Sprites.TryGetValue("sp_angelstar_checker", out var sprite) == true
                ? sprite.Frames.ToArray()
                : Enumerable.Range(0, 3).Select(i => Path.Combine(root, $"sp_angelstar_checker_{i}.png")).ToArray();
            if (frames.All(File.Exists))
            {
                try
                {
                    foreach (string file in frames)
                    {
                        if (ResourceLimits.Exceeds(new FileInfo(file).Length, ResourceLimits.ManifestBytes, unlimited))
                            throw new InvalidDataException("Checker tile exceeds 1 MiB.");
                        using var stream = File.OpenRead(file);
                        var image = readImageSize(stream);
                        if (image == null || image.Value.Width != 10 || image.Value.Height != 10)
                            throw new InvalidDataException("Original checker tiles must be 10 x 10 pixels.");
                    }
                    result.Frames = frames;
                }
                catch (Exception ex) when (ex is IOException or InvalidDataException)
                {
                    chart.Diagnostics.Add(new("checker", 0, ex.Message, true));
                }
            }
            if (result.Frames.Length == 0 && chart.Mods.Any(e => e.Name.StartsWith("angelstar_checker_", StringComparison.Ordinal)))
            {
                chart.Diagnostics.Add(new("checker", 0,
                    "Checker logic is available, but original sp_angelstar_checker_0/1/2.png tiles are missing. Install the original checker tiles into the program folder's Assets/GimmickExtras, then press R. No substitute checker artwork is drawn."));
            }
        }

        if (checkerSetSegments != null)
        {
            var times = new SortedSet<double>();
            for (int i = 0; i < checkerSetSegments.Count; i++)
            {
                var s = checkerSetSegments[i];
                double end = Math.Min(3600, s.Time + s.Duration);
                if (s.Time > 3600 || end <= 0) continue;
                if (i + 1 < checkerSetSegments.Count) end = Math.Min(end, checkerSetSegments[i + 1].Time - 1e-9);
                if (s.Duration <= 0)
                {
                    if (s.To > 0 && s.Time > 0 && s.Time <= 3600) times.Add(s.Time);
                    if (times.Count > 4096) break;
                    continue;
                }
                for (int frame = (int)Math.Max(1, Math.Ceiling(s.Time * 60)); frame <= Math.Floor(end * 60); frame++)
                {
                    if (s.At(frame / 60.0) > 0) times.Add(frame / 60.0);
                    if (times.Count > 4096) break;
                }
                if (end == s.Time + s.Duration && s.To > 0 && end > 0) times.Add(end);
                if (times.Count > 4096) break;
            }
            if (times.Count > 4096)
            {
                result.Enabled = false;
                chart.Diagnostics.Add(new("checker", 0,
                    "Checker exceeds 4096 refreshes/session; reduce the continuous _set tween duration.", true));
            }
            else
            {
                result.Updates.AddRange(times);
            }
        }
        return result;
    }

    public int Generation(double time) => SortedSearch.UpperBound(Updates, time, static x => x);

    /// <summary>Replay only missing tile generations. Rewind requires clearing, since transparent tiles retain prior pixels.</summary>
    public static void Replay(int previous, int wanted, Action<bool> begin, Action<int,int,int> tile)
    {
        if (wanted == previous) return;
        bool reset = previous < 0 || wanted < previous;
        begin(reset);
        for (int generation = reset ? 0 : previous + 1; generation <= wanted; generation++)
            for (int x = 0; x < 32; x++) for (int y = 0; y < 18; y++)
                tile(x * 10, y * 10, CellFrame(generation, x * 18 + y));
    }

    public static int CellFrame(int generation, int cell) => generation == 0 ? 2 : Math.Min(2,
        (int)(ParticleMotion.Hash(unchecked((uint)generation * 9743 + (uint)cell * 137 + 9127)) * 3));
}
