using KenomaGMK.Core;

namespace KenomaGMK.Runtime.Definitions;

/// <summary>原版 start_song 的房间关联目录，外置 Catalog/room-associations.json 优先于内嵌表。</summary>
public static class RoomAssociations
{
    public sealed class Catalog
    {
        public Dictionary<string, string> Presets { get; set; } = [];
        public string[] Unassociated { get; set; } = [];
    }

    static readonly Lazy<Catalog> DefaultData = new(() => Read(null));

    static Catalog Read(string? assetsRoot)
    {
        string? path = null;
        if (!string.IsNullOrEmpty(assetsRoot))
        {
            try { path = ResourcePaths.ContainedFile(assetsRoot, "Catalog/room-associations.json"); }
            catch (FileNotFoundException) { path = null; }
        }
        Catalog catalog;
        if (path != null)
        {
            catalog = KenomaJson.Deserialize<Catalog>(ResourcePaths.ReadText(path))
                ?? throw new InvalidDataException("Empty catalog: " + path);
        }
        else
        {
            using Stream stream = typeof(RoomAssociations).Assembly.GetManifestResourceStream("KenomaGMK.RoomAssociations.json")
                ?? throw new InvalidDataException("Missing embedded catalog: KenomaGMK.RoomAssociations.json");
            catalog = KenomaJson.Deserialize<Catalog>(stream)
                ?? throw new InvalidDataException("Empty embedded catalog: KenomaGMK.RoomAssociations.json");
        }
        if (catalog.Presets == null || catalog.Unassociated == null || catalog.Presets.Count > 4096 ||
            catalog.Unassociated.Length > 4096 ||
            catalog.Presets.Any(pair => string.IsNullOrWhiteSpace(pair.Key) || string.IsNullOrWhiteSpace(pair.Value)))
            throw new InvalidDataException("Invalid room association catalog.");
        return catalog;
    }

    public static string PresetFor(string songName, string? assetsRoot = null) =>
        (assetsRoot == null ? DefaultData.Value : Read(assetsRoot)).Presets.GetValueOrDefault(songName, "gameplay");

    public static bool IsUnassociated(string songName, string? assetsRoot = null) =>
        (assetsRoot == null ? DefaultData.Value : Read(assetsRoot)).Unassociated.Contains(songName, StringComparer.Ordinal);
}
