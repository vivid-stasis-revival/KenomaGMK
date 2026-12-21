using System.Buffers.Binary;
using System.Text;
using System.Text.Json;
using KenomaGMK.Core;

namespace KenomaGMK.Runtime.Definitions;

/// <summary>6222 get_song_id_from_chart uses the chart key as a lookup, never as a numeric song ID.</summary>
internal static class NativeSongIndex
{
    public static (int Id, string Source, string? Name)? Lookup(string songRoot, string chartId, bool? unlimited)
    {
        try
        {
            var parent = Directory.GetParent(Path.TrimEndingDirectorySeparator(songRoot));
            // Original library: Resources/Charts/<chart_id>/*.vsb.
            if (parent?.Name.Equals("Charts", StringComparison.OrdinalIgnoreCase) == true && parent.Parent is { } root)
            {
                string table = Path.Combine(root.FullName, "song_information.bin");
                if (File.Exists(table) && !ResourceLimits.Exceeds(new FileInfo(table).Length, ResourceLimits.ManifestBytes, unlimited)
                    && FindVsd(File.ReadAllBytes(table), chartId) is { } song)
                    return (song.Id, table + "#chart_id", song.Name);
            }
            // The VSC converter retains original IDs in its index, not in each info.json.
            string? report = parent == null ? null : Path.Combine(parent.FullName, "conversion-report.json");
            if (File.Exists(report) && FindConverted(report, chartId, unlimited) is { } converted)
                return (converted.Id, report + "#chart_id", converted.Name);
            // Detached charts can use the host's private chart_id -> song_id index.
            if (HostCatalogSource.Read("song-ids.json") is { } json)
            {
                using var doc = JsonDocument.Parse(json);
                if (doc.RootElement.TryGetProperty(chartId, out var value) && value.TryGetInt32(out int id) && id >= 0)
                    return (id, "Catalog/song-ids.json#chart_id", null);
            }
        }
        catch (Exception e) when (ResourcePaths.IsResourceError(e)) { /* Optional index; keep unknown context. */ }
        return null;
    }

    static (int Id, string? Name)? FindConverted(string report, string chartId, bool? unlimited)
    {
        using var doc = JsonDocument.Parse(ResourcePaths.ReadText(report, ResourceLimits.ManifestBytes, unlimited));
        var index = doc.RootElement;
        if (!index.TryGetProperty("tool", out var tool) || !tool.ValueEquals("vs_custom_packager") ||
            !index.TryGetProperty("songs", out var songs) || songs.ValueKind != JsonValueKind.Array)
            return null;
        foreach (var song in songs.EnumerateArray())
            if (song.TryGetProperty("chart_id", out var key) && key.ValueEquals(chartId) &&
                song.TryGetProperty("status", out var status) && status.ValueEquals("ready") &&
                NativeSongContext.ReadSongId(song) is int id)
                return (id, song.TryGetProperty("name", out var name) && name.ValueKind == JsonValueKind.String
                    ? name.GetString() : null);
        return null;
    }

    // V1VSDReader.readSong: A0/A1 enclose a song, A2 introduces a typed field.
    // Fields 0/1/4 are song_id, name and chart_id. Decode only the matched title.
    internal static (int Id, string? Name)? FindVsd(ReadOnlySpan<byte> data, string chartId)
    {
        if (!data.StartsWith("VSD\x01\0"u8)) return null;
        data = data[5..];
        var key = Encoding.UTF8.GetBytes(chartId);
        while (!data.IsEmpty && data[0] == 0xa0)
        {
            data = data[1..];
            int id = -1;
            ReadOnlySpan<byte> title = default;
            bool matches = false;
            while (!data.IsEmpty && data[0] != 0xa1)
            {
                if (data[0] == 0xc0)
                {
                    // display string, float32 difficulty, designer string
                    data = data[1..];
                    if (!SkipString(ref data) || data.Length < 4) return null;
                    data = data[4..];
                    if (!SkipString(ref data)) return null;
                    continue;
                }
                if (data.Length < 4 || data[0] != 0xa2) return null;
                byte type = data[1], field = data[2];
                data = data[3..];
                switch (type)
                {
                    case 0xb2 when data.Length >= 4:
                        if (field == 0) id = BinaryPrimitives.ReadInt32LittleEndian(data);
                        data = data[4..];
                        break;
                    case 0xb7: data = data[1..]; break;
                    case 0xb8:
                        int end = data.IndexOf((byte)0);
                        if (end < 0) return null;
                        if (field == 1) title = data[..end];
                        if (field == 4) matches = data[..end].SequenceEqual(key);
                        data = data[(end + 1)..];
                        break;
                    default: return null;
                }
            }
            if (data.IsEmpty) return null;
            if (matches && id >= 0) return (id, title.IsEmpty ? null : Encoding.UTF8.GetString(title));
            data = data[1..];
        }
        return null;
    }

    static bool SkipString(ref ReadOnlySpan<byte> data)
    {
        int end = data.IndexOf((byte)0);
        if (end < 0) return false;
        data = data[(end + 1)..];
        return true;
    }
}
