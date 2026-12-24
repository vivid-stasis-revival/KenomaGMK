using System.Globalization;
using System.Text.Json;

namespace KenomaGMK.Core;

/// <summary>
/// 读取 info.json / song.json 与 shatterinfo.json，并按 ENCORE / SHATTER 覆盖规则生成有效歌曲视图。
/// </summary>
public sealed class SongInfo
{
    /// <summary>主曲第 N 槽的定数、等级文字与谱师。</summary>
    public sealed record SlotData(double? Constant, string? Display, string? Designer);

    /// <summary>SHATTER 专属元数据（shatterinfo.json）。</summary>
    public sealed record ShatterData(string Path, string? DifficultyName, string? ChartId, string? Name,
        string? FormattedName, string? Artist, string? BpmDisplay, string? JacketArtist, string? AudioId,
        string? Jacket, string? PreviewId, string? Version, string? Level, string? Designer, bool JacketAnimated);

    /// <summary>ENCORE / BACKSTAGE 的 enc_data 覆盖数据。</summary>
    public sealed record EncoreData(int? SongId, string? Name, string? FormattedName, string? AudioId,
        string? Jacket, string? PreviewId, string? BpmDisplay, string? Artist, string? JacketArtist,
        bool HideBackstage, bool JacketAnimated);

    /// <summary>指定难度合并覆盖字段后实际生效的展示信息。</summary>
    public sealed record SongView(string Difficulty, string DisplayDifficulty, bool Backstage, bool UsesEncore,
        string? Name, string? FormattedName, string? Artist, string? BpmDisplay, string? JacketArtist,
        string? AudioId, string? Jacket, string? PreviewId, double? Constant, string? Level, string? Designer, bool JacketAnimated);

    public const string ShatterFile = "shatterinfo.json";
    public static readonly string[] Order = SongDifficulty.Order;

    public string Path { get; private init; } = "";
    public string? ChartId { get; private init; }
    public string? Name { get; private init; }
    public string? FormattedName { get; private init; }
    public string? Artist { get; private init; }
    public string? BpmDisplay { get; private init; }
    public string? JacketArtist { get; private init; }
    public string? AudioId { get; private init; }
    public string? Jacket { get; private init; }
    public string? PreviewId { get; private init; }
    public string? Version { get; private init; }
    public bool HasEncore { get; private init; }
    public bool JacketAnimated { get; private init; }
    public EncoreData? Encore { get; private init; }
    public ShatterData? Shatter { get; private set; }
    readonly Dictionary<int, SlotData> slots = [];

    public static int Slot(string difficulty) => SongDifficulty.Slot(difficulty);
    public static string Normalize(string difficulty) => SongDifficulty.Normalize(difficulty);
    public static bool IsInfoFile(string path) =>
        System.IO.Path.GetFileName(path).ToLowerInvariant() is "info.json" or "song.json" or ShatterFile;

    /// <summary>读取目录下的 info.json / song.json 与 shatterinfo.json 并合并；失败只通过 callback 报告。</summary>
    public static SongInfo? Read(string directory, Action<string>? error = null, bool? unlimited = null)
    {
        var shatter = SongResources.Existing(directory, ShatterFile) is { } side ? ReadShatter(side, error, unlimited) : null;
        var info = SongResources.Existing(directory, "info.json", "song.json") is { } main ? ReadMain(main, error, unlimited) : null;
        return Merge(info, shatter);
    }

    public static SongInfo? FromMetadata(JsonElement? main, JsonElement? side) =>
        Merge(main is { ValueKind: JsonValueKind.Object } m ? ParseMain("info.json", m) : null,
            side is { ValueKind: JsonValueKind.Object } sh ? ParseShatter(ShatterFile, sh) : null);

    static SongInfo? Merge(SongInfo? info, ShatterData? shatter)
    {
        if (info == null)
        {
            if (shatter == null) return null;
            info = new SongInfo
            {
                Path = shatter.Path, ChartId = shatter.ChartId, Name = shatter.Name, FormattedName = shatter.FormattedName,
                Artist = shatter.Artist, BpmDisplay = shatter.BpmDisplay, JacketArtist = shatter.JacketArtist,
                AudioId = shatter.AudioId, Jacket = shatter.Jacket, PreviewId = shatter.PreviewId,
                Version = shatter.Version, JacketAnimated = shatter.JacketAnimated
            };
        }
        info.Shatter = shatter;
        return info;
    }

    static SongInfo? ReadMain(string file, Action<string>? error, bool? unlimited) =>
        Load(file, error, unlimited, j => ParseMain(file, j));

    static SongInfo ParseMain(string file, JsonElement j)
    {
        var info = new SongInfo
        {
            Path = file, ChartId = Text(j, "chart_id"), Name = Text(j, "name"), FormattedName = Text(j, "formatted_name"),
            Artist = Text(j, "artist"), BpmDisplay = Text(j, "bpm_display"), JacketArtist = Text(j, "jacket_artist"),
            AudioId = Text(j, "audio_id"), Jacket = Text(j, "jacket"), PreviewId = Text(j, "preview_id"),
            Version = Text(j, "version"),
            HasEncore = j.TryGetProperty("has_encore", out var has) && has.ValueKind == JsonValueKind.True,
            JacketAnimated = Bool(j, "jacket_animated"),
            Encore = ReadEncore(j)
        };
        foreach (int slot in new[] { 1, 2, 3, 4, 5 })
        {
            var data = new SlotData(Number(j, "difficulty_constant_" + slot), Text(j, "difficulty_display_" + slot),
                Text(j, "note_designer_" + slot));
            if (data != new SlotData(null, null, null)) info.slots[slot] = data;
        }
        return info;
    }

    static ShatterData? ReadShatter(string file, Action<string>? error, bool? unlimited) =>
        Load(file, error, unlimited, j => ParseShatter(file, j));

    static ShatterData ParseShatter(string file, JsonElement j) =>
        new(file, Text(j, "difficulty_name"), Text(j, "chart_id"), Text(j, "name"),
            Text(j, "formatted_name"), Text(j, "artist"), Text(j, "bpm_display"), Text(j, "jacket_artist"),
            Text(j, "audio_id"), Text(j, "jacket"), Text(j, "preview_id"), Text(j, "version"),
            Text(j, "difficulty_number"), Text(j, "note_designer"), Bool(j, "jacket_animated"));

    static T? Load<T>(string file, Action<string>? error, bool? unlimited, Func<JsonElement, T?> build) where T : class
    {
        try
        {
            if (ResourceLimits.Exceeds(new FileInfo(file).Length, ResourceLimits.TextBytes, unlimited))
                throw new InvalidDataException("Song info exceeds the 4 MiB limit.");
            using var doc = JsonDocument.Parse(File.ReadAllText(file));
            if (doc.RootElement.ValueKind != JsonValueKind.Object)
                throw new InvalidDataException("Song info root is not an object.");
            return build(doc.RootElement);
        }
        catch (Exception ex) when (ex is IOException or JsonException or InvalidDataException or InvalidOperationException)
        {
            error?.Invoke("Song info unavailable: " + ex.Message);
            return null;
        }
    }

    static EncoreData? ReadEncore(JsonElement root)
    {
        if (!root.TryGetProperty("enc_data", out var e) || e.ValueKind != JsonValueKind.Object) return null;
        return new((int?)Number(e, "song_id"), Text(e, "name"), Text(e, "formatted_name"), Text(e, "audio_id"),
            Text(e, "jacket"), Text(e, "preview_id"), Text(e, "bpm_display"), Text(e, "artist"),
            Text(e, "jacket_artist") ?? Text(e, "jacket_designer"),
            e.TryGetProperty("hide_backstage", out var hide) && hide.ValueKind == JsonValueKind.True, Bool(e, "jacket_animated"));
    }

    static string? Text(JsonElement parent, string key) => parent.TryGetProperty(key, out var v)
        && v.ValueKind is JsonValueKind.String or JsonValueKind.Number && v.ToString() is { Length: > 0 } s ? s : null;
    static double? Number(JsonElement parent, string key) => parent.TryGetProperty(key, out var v)
        && double.TryParse(v.ToString(), NumberStyles.Float, CultureInfo.InvariantCulture, out double d) ? d : null;
    static bool Bool(JsonElement parent, string key) => parent.TryGetProperty(key, out var v) && v.ValueKind == JsonValueKind.True;

    public bool UsesEncore(string difficulty) => Encore != null && Normalize(difficulty) is "ENCORE" or "BACKSTAGE";
    public string DisplayDifficulty(string difficulty) => UsesEncore(difficulty) && !Encore!.HideBackstage
        ? "BACKSTAGE" : ShatterOf(difficulty)?.DifficultyName ?? Normalize(difficulty);
    public SlotData? SlotOf(string difficulty) => slots.GetValueOrDefault(Slot(difficulty));

    /// <summary>原版 start_song_shatter 允许 difficulty_name 作为文件名。普通槽已有等级时不能被同名支线覆盖。</summary>
    public bool UsesShatter(string difficulty)
    {
        if (Shatter == null) return false;
        string key = Normalize(difficulty);
        if (key == "SHATTER") return true;
        if (Shatter.DifficultyName?.Trim() is not { Length: > 0 } alias || key != Normalize(alias))
            return false;
        var slot = SlotOf(key);
        return !UsesEncore(key) && slot?.Display == null && slot?.Constant == null;
    }

    ShatterData? ShatterOf(string difficulty) => UsesShatter(difficulty) ? Shatter : null;

    public SongView Effective(string difficulty)
    {
        bool encore = UsesEncore(difficulty);
        var e = encore ? Encore : null;
        var slot = SlotOf(difficulty);
        var d = ShatterOf(difficulty);
        string? audio = encore ? e?.AudioId ?? AudioId : d != null ? d.AudioId : AudioId;
        string? jacket = encore ? e?.Jacket ?? Jacket : d != null ? d.Jacket : Jacket;
        string? preview = encore ? e?.PreviewId ?? e?.AudioId ?? AudioId : d != null ? d.PreviewId : PreviewId;
        bool animated = encore ? (e?.Jacket != null ? e.JacketAnimated : JacketAnimated) : d != null ? d.JacketAnimated : JacketAnimated;
        return new(Normalize(difficulty), DisplayDifficulty(difficulty), encore && !Encore!.HideBackstage, encore,
            e?.Name ?? Name ?? d?.Name, e?.FormattedName ?? FormattedName ?? d?.FormattedName,
            e?.Artist ?? Artist ?? d?.Artist, e?.BpmDisplay ?? BpmDisplay ?? d?.BpmDisplay,
            e?.JacketArtist ?? JacketArtist ?? d?.JacketArtist, audio, jacket, preview,
            slot?.Constant, d?.Level ?? slot?.Display, d?.Designer ?? slot?.Designer, animated);
    }

    public static string? Level(SongView view)
    {
        if (view.Level is { Length: > 0 } display)
        {
            return double.TryParse(display, NumberStyles.Float, CultureInfo.InvariantCulture, out double whole)
                && whole == Math.Floor(whole) && display.Contains('.')
                ? ((int)whole).ToString(CultureInfo.InvariantCulture) : display;
        }
        if (view.Constant is not { } c || !double.IsFinite(c) || c < 0) return null;
        int level = (int)Math.Floor(c);
        return (int)Math.Floor(c * 10 + .5) % 10 >= 5
            ? level.ToString(CultureInfo.InvariantCulture) + "+"
            : level.ToString(CultureInfo.InvariantCulture);
    }
}
