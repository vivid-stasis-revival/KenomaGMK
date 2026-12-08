using System.Globalization;
using System.Text.RegularExpressions;
using KenomaGMK.Core;
using KenomaGMK.Runtime.Definitions;

namespace KenomaGMK.Runtime.Profiles;

/// <summary>封面资源索引、动画帧条识别与乘色顺位规则（normal / plaudite / custom）。</summary>
public sealed partial class JacketAssets
{
    [GeneratedRegex(@"^jacket\[(\d+)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex CustomJacketRegex();

    /// <summary>从 Catalog/jackets.json 或内嵌资源读取曲绘目录表，外置存在时优先。</summary>
    public static string[] LoadCatalog(string key, string? assetsRoot = null)
    {
        string? path = null;
        if (!string.IsNullOrEmpty(assetsRoot))
        {
            try { path = ResourcePaths.ContainedFile(assetsRoot, "Catalog/jackets.json"); }
            catch (FileNotFoundException) { path = null; }
        }
        Dictionary<string, string[]> catalogs;
        if (path != null)
        {
            catalogs = KenomaJson.Deserialize<Dictionary<string, string[]>>(ResourcePaths.ReadText(path))
                ?? throw new InvalidDataException("Empty catalog: " + path);
        }
        else
        {
            using Stream stream = typeof(JacketAssets).Assembly.GetManifestResourceStream("KenomaGMK.JacketCatalog.json")
                ?? throw new InvalidDataException("Missing embedded catalog: KenomaGMK.JacketCatalog.json");
            catalogs = KenomaJson.Deserialize<Dictionary<string, string[]>>(stream)
                ?? throw new InvalidDataException("Empty embedded catalog: KenomaGMK.JacketCatalog.json");
        }
        return catalogs.TryGetValue(key, out var names) && names != null && names.Length <= 4096
            ? names : throw new InvalidDataException("Missing or invalid jacket catalog: " + key);
    }

    public static string[] PlauditeNames => LoadCatalog("plaudite");

    public static bool BeforeParticleGlow(string objectName, bool jacketGlowConfig) =>
        objectName != "obj_custom_gimmick" || jacketGlowConfig;

    public string Mode { get; private set; } = "normal";
    public string? DefaultPath { get; private set; }
    public bool CustomLayout { get; private set; }
    public bool Glow { get; private set; } = true;
    public bool Animated { get; private set; }
    public int AnimatedFrames { get; private set; } = 1;
    public int Count { get; private set; } = 1;
    public Dictionary<int, string> Files { get; } = [];

    /// <summary>负值选最后一项，其余按 ceil 后对 Count 取模。</summary>
    public int Index(double value) => value < 0 ? Count - 1 : (int)(Math.Ceiling(value) % Count);
    public string? At(int index) => Files.GetValueOrDefault(index);

    public static JacketAssets Load(Chart chart, string? songRoot, string? explicitJacket, bool jacketAnimated,
        string manageMode, bool jacketGlowConfig, string assetsRoot, ImageSizeReader readImageSize,
        NativeGimmickProfile? native = null, bool? unlimited = null)
    {
        var result = new JacketAssets
        {
            CustomLayout = chart.ObjectName == "obj_custom_gimmick",
            Glow = BeforeParticleGlow(chart.ObjectName, jacketGlowConfig)
        };
        if (native?.Data?.DisableJacketMultiply == true)
        {
            result.Mode = "none";
            return result;
        }
        if (songRoot == null)
        {
            AddNativeFallback(result, native, chart, readImageSize, unlimited);
            return result;
        }
        static string? Find(string dir, string stem) => Directory.Exists(dir)
            ? Directory.EnumerateFiles(dir).Order(StringComparer.Ordinal).FirstOrDefault(f =>
                Path.GetFileNameWithoutExtension(f).Equals(stem, StringComparison.OrdinalIgnoreCase) &&
                Path.GetExtension(f).ToLowerInvariant() is ".gif" or ".png" or ".jpg" or ".jpeg")
            : null;

        result.DefaultPath = explicitJacket ?? Find(songRoot, "jacket");
        result.Mode = result.CustomLayout ? manageMode : "normal";
        if (result.Mode is not ("normal" or "plaudite" or "custom"))
        {
            chart.Diagnostics.Add(new("jacket", 0, "Unknown JACKET_MANAGE_MODE: " + result.Mode + "; cover multiplication disabled."));
            return result;
        }
        void Add(int id, string? path)
        {
            if (path == null) return;
            try
            {
                if (ResourceLimits.Exceeds(new FileInfo(path).Length, 64L * 1024 * 1024, unlimited))
                    throw new InvalidDataException("Cover exceeds 64 MiB.");
                using var stream = File.OpenRead(path);
                var info = readImageSize(stream) ?? throw new InvalidDataException("Unsupported or corrupt cover.");
                if (info.Width < 1 || info.Height < 1 || ResourceLimits.Exceeds(checked((long)info.Width * info.Height * 4), 64L * 1024 * 1024, unlimited))
                    throw new InvalidDataException("Cover dimensions exceed the 64 MiB decoded limit.");
                if (jacketAnimated && result.DefaultPath != null &&
                    Path.GetFullPath(path).Equals(Path.GetFullPath(result.DefaultPath), StringComparison.OrdinalIgnoreCase))
                {
                    result.Animated = true;
                    result.AnimatedFrames = Math.Max(1, info.Width / Math.Max(1, info.Height));
                    if (result.AnimatedFrames <= 1)
                        chart.Diagnostics.Add(new(path, 0, "jacket_animated is true but the cover does not contain multiple square frames."));
                }
                result.Files[id] = path;
            }
            catch (Exception ex) when (ex is IOException or InvalidDataException or ArgumentException or InvalidOperationException)
            {
                chart.Diagnostics.Add(new(path, 0, "Jacket unavailable: " + ex.Message, true));
            }
        }

        string[] indexedNames = result.Mode == "plaudite" ? LoadCatalog("plaudite", assetsRoot) : [];
        if (result.Mode == "plaudite")
        {
            result.Count = 12;
            Add(11, result.DefaultPath);
            for (int i = 0; i < indexedNames.Length; i++)
                Add(i, Find(Path.Combine(songRoot, "Jackets"), indexedNames[i]) ?? Find(songRoot, indexedNames[i]));
        }
        else
        {
            Add(0, result.DefaultPath);
            if (result.Mode == "custom")
            {
                foreach (string path in Directory.EnumerateFiles(songRoot).Order(StringComparer.Ordinal))
                {
                    if (Path.GetExtension(path).ToLowerInvariant() is not (".png" or ".jpg" or ".jpeg")) continue;
                    var match = CustomJacketRegex().Match(Path.GetFileName(path));
                    if (!match.Success) continue;
                    if (!int.TryParse(match.Groups[1].Value, NumberStyles.None, CultureInfo.InvariantCulture, out int id) || id > 4095)
                    {
                        chart.Diagnostics.Add(new(path, 0, "Jacket index exceeds 4095; image skipped.", true));
                        continue;
                    }
                    result.Count = Math.Max(result.Count, id + 1);
                    Add(id, path);
                }
            }
        }

        var needed = new HashSet<int> { result.Mode == "plaudite" ? 11 : 0 };
        foreach (var e in chart.Mods.Where(e => e.Name == result.Mode + "_jacket" && e.Proxy == -1))
        {
            if (e.To != 573613) needed.Add(result.Index(e.To));
            if (e.Duration > 0)
            {
                if (e.From == 573613 || e.To == 573613 || e.Ease.Contains("Back", StringComparison.OrdinalIgnoreCase)
                    || e.Ease.Contains("Elastic", StringComparison.OrdinalIgnoreCase))
                {
                    for (int i = 0; i < result.Count; i++) needed.Add(i);
                    continue;
                }
                needed.Add(result.Index(e.From));
                double lo = Math.Max(0, Math.Min(e.From, e.To)), hi = Math.Max(e.From, e.To);
                if (hi - lo >= result.Count)
                    for (int i = 0; i < result.Count; i++) needed.Add(i);
                else
                    for (int offset = 0; offset <= result.Count && Math.Ceiling(lo) + offset <= Math.Ceiling(hi); offset++)
                        needed.Add(result.Index(Math.Ceiling(lo) + offset));
            }
        }
        AddNativeFallback(result, native, chart, readImageSize, unlimited);
        var missing = needed.Order().Where(i => !result.Files.ContainsKey(i)).Select(i => result.Mode == "plaudite"
            && i < 11 ? indexedNames[i] : i == 0 || result.Mode == "plaudite" && i == 11 ? "jacket.jpg/png" : "jacket[" + i + "].png").ToArray();
        if (missing.Length > 0)
            chart.Diagnostics.Add(new("jacket", 0, "Missing cover(s): " + string.Join(", ", missing.Take(16))
                + ". The multiply pass is omitted for missing covers; particles will differ. Supply local covers; no song covers are bundled."));
        return result;
    }

    static void AddNativeFallback(JacketAssets result, NativeGimmickProfile? native, Chart chart,
        ImageSizeReader readImageSize, bool? unlimited)
    {
        if (native?.Data == null || chart.ObjectName is "obj_base_gimmick" or "obj_custom_gimmick"
            || result.Mode != "normal" || result.Files.ContainsKey(0) || string.IsNullOrEmpty(native.AssetsRoot)) return;
        try
        {
            string file = ResourcePaths.ContainedFile(native.AssetsRoot, "GameCommon/song_generic.png");
            new ImageResourceBudget(readImageSize, unlimited).Check(file);
            result.Files[0] = file;
            native.Resources["song-generic-fallback"] = file;
        }
        catch (Exception ex) when (ResourcePaths.IsResourceError(ex))
        {
            native.Fail("song-generic-fallback", ex.Message);
        }
    }
}
