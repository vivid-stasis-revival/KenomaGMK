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

    static Catalog Read(string? assetsRoot)
    {
        // Without a host song mapping the default room is gameplay; explicit room presets remain available.
        if (HostCatalogSource.Read("room-associations.json", assetsRoot) is not { } json) return new();
        var catalog = KenomaJson.Deserialize<Catalog>(json) ?? throw new InvalidDataException("Empty room associations.");
        if (catalog.Presets == null || catalog.Unassociated == null || catalog.Presets.Count > 4096 ||
            catalog.Unassociated.Length > 4096 ||
            catalog.Presets.Any(pair => string.IsNullOrWhiteSpace(pair.Key) || string.IsNullOrWhiteSpace(pair.Value)))
            throw new InvalidDataException("Invalid room association catalog.");
        return catalog;
    }

    public static string PresetFor(string songName, string? assetsRoot = null) =>
        Read(assetsRoot).Presets.GetValueOrDefault(songName, "gameplay");

    public static bool IsUnassociated(string songName, string? assetsRoot = null) =>
        Read(assetsRoot).Unassociated.Contains(songName, StringComparer.Ordinal);
}
