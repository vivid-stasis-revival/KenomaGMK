using System.Text.Json;
using System.Text.Json.Nodes;
using KenomaGMK.Core;
using KenomaGMK.Runtime.Definitions;

namespace KenomaGMK.Runtime.Definitions;

/// <summary>提供来自工程、宿主或曲目元数据的原版歌曲上下文，并将匹配的 contextRules 合并到对象定义。</summary>
public sealed record NativeSongContext(int? SongId, string Source)
{
    public bool ObscureInfo { get; init; }
    public bool DisablePause { get; init; }
    public bool PlauditeTrueEnding { get; init; }
    public bool InBetweenspace { get; init; }
    public string? SongName { get; init; }
    public string? Room { get; init; }
    public Dictionary<string, JsonElement> Variables { get; init; } = [];

    /// <summary>优先使用工程或主曲元数据的 song_id。缺失时按 chart_id 查曲库，不使用难度显示名或 enc_data。</summary>
    public static NativeSongContext Resolve(string? songRoot, string? songName = null, int? explicitSongId = null,
        string? nativeRoom = null, bool obscureInfo = false, bool disablePause = false, bool plauditeTrueEnding = false,
        bool inBetweenspace = false, Dictionary<string, JsonElement>? variables = null, string? chartOrGimmickPath = null,
        bool? unlimited = null)
    {
        if (nativeRoom != null && string.IsNullOrWhiteSpace(nativeRoom))
            throw new InvalidDataException("NativeRoom must be nonempty when specified.");
        string? name = songName;
        if (name == null && songRoot != null)
            name = SongInfo.Read(songRoot, unlimited: unlimited)?.Effective(SongResources.Difficulty(chartOrGimmickPath ?? "")).Name;
        NativeSongContext Make(int? id, string source) => new(id, source)
        {
            ObscureInfo = obscureInfo,
            DisablePause = disablePause,
            PlauditeTrueEnding = plauditeTrueEnding,
            InBetweenspace = inBetweenspace,
            SongName = name,
            Room = nativeRoom,
            Variables = variables ?? []
        };
        if (explicitSongId is { } idValue)
        {
            if (idValue < 0) throw new InvalidDataException("NativeSongId must be nonnegative.");
            return Make(idValue, "explicit.NativeSongId");
        }
        if (string.IsNullOrWhiteSpace(songRoot)) return Make(null, "unspecified");
        string? chartId = null;
        if (SongResources.Existing(songRoot, "info.json", "song.json") is { } file)
        {
            try
            {
                using var document = JsonDocument.Parse(ResourcePaths.ReadText(file, ResourceLimits.ManifestBytes, unlimited));
                if (ReadSongId(document.RootElement) is { } parsedId) return Make(parsedId, file + "#song_id");
                if (document.RootElement.TryGetProperty("chart_id", out var key) && key.ValueKind == JsonValueKind.String)
                    chartId = key.GetString();
            }
            catch (Exception ex) when (ResourcePaths.IsResourceError(ex))
            {
                return Make(null, "unavailable:" + file);
            }
        }
        else
        {
            var folder = new DirectoryInfo(songRoot);
            if (folder.Parent?.Name.Equals("Charts", StringComparison.OrdinalIgnoreCase) == true ||
                string.Equals(Path.GetExtension(chartOrGimmickPath), ".vsb", StringComparison.OrdinalIgnoreCase))
                chartId = folder.Name;
        }
        if (!string.IsNullOrWhiteSpace(chartId) &&
            NativeSongIndex.Lookup(songRoot, chartId, unlimited) is { } match)
        {
            name ??= match.Name;
            return Make(match.Id, match.Source);
        }
        return Make(null, "unspecified");
    }

    internal static int? ReadSongId(JsonElement item) => item.ValueKind == JsonValueKind.Object
        && item.TryGetProperty("song_id", out var value)
        && value.ValueKind == JsonValueKind.Number && value.TryGetInt32(out int id) && id >= 0 ? id : null;

    public bool? KnownObscureInfo { get; init; }
    public bool? KnownDisablePause { get; init; }
    public bool? KnownPlauditeTrueEnding { get; init; }
    public bool? KnownInBetweenspace { get; init; }
    public bool SkipUnknownVariables { get; init; }

    /// <summary>构造允许未知字段留空（不触发 contextRules 匹配并上报 unknown-context）的运行时上下文。</summary>
    public static NativeSongContext FromOptional(string? room = null, int? songId = null, string? songName = null,
        bool? trueEnding = null, bool? disablePause = null, bool? obscureInfo = null, bool? inBetweenspace = null) =>
        new(songId, "runtime")
        {
            Room = room,
            SongName = songName,
            PlauditeTrueEnding = trueEnding ?? false,
            DisablePause = disablePause ?? false,
            ObscureInfo = obscureInfo ?? false,
            InBetweenspace = inBetweenspace ?? false,
            KnownPlauditeTrueEnding = trueEnding,
            KnownDisablePause = disablePause,
            KnownObscureInfo = obscureInfo,
            KnownInBetweenspace = inBetweenspace,
            SkipUnknownVariables = true
        };

    public void ApplyDefaults(GimmickDefinition definition)
    {
        if (ObscureInfo && !definition.Defaults.ContainsKey("uialpha")) definition.Defaults["uialpha"] = 0;
    }

    public GimmickDefinition ApplyDefinition(GimmickDefinition definition, Action<string>? onUnknownContext = null)
    {
        ApplyDefaults(definition);
        if (definition.ContextRules.Count == 0) return definition;
        JsonObject root = (JsonObject)KenomaJson.SerializeToNode(definition)!;
        string identity = definition.ObjectName;
        bool Matches(GimmickContextCondition condition)
        {
            JsonNode? actual;
            if (SkipUnknownVariables)
            {
                actual = condition.Key switch
                {
                    "songId" => SongId is int id ? JsonValue.Create(id) : null,
                    "songName" => SongName is { } s ? JsonValue.Create(s) : null,
                    "room" => JsonValue.Create(Room ?? definition.SourceRoom ?? "scene_gameplay"),
                    "obscureInfo" => KnownObscureInfo is bool ob ? JsonValue.Create(ob) : null,
                    "disablePause" => KnownDisablePause is bool dp ? JsonValue.Create(dp) : null,
                    "trueEnding" => KnownPlauditeTrueEnding is bool te ? JsonValue.Create(te) : null,
                    "inBetweenspace" => KnownInBetweenspace is bool ib ? JsonValue.Create(ib) : null,
                    _ => Variables.TryGetValue(condition.Key, out var custom) ? JsonNode.Parse(custom.GetRawText()) : null
                };
                if (actual == null)
                {
                    onUnknownContext?.Invoke(condition.Key);
                    return false;
                }
            }
            else
            {
                actual = condition.Key switch
                {
                    "songId" => JsonValue.Create(SongId),
                    "songName" => JsonValue.Create(SongName),
                    "room" => JsonValue.Create(Room ?? definition.SourceRoom),
                    "obscureInfo" => JsonValue.Create(ObscureInfo),
                    "disablePause" => JsonValue.Create(DisablePause),
                    "trueEnding" => JsonValue.Create(PlauditeTrueEnding),
                    "inBetweenspace" => JsonValue.Create(InBetweenspace),
                    _ => Variables.TryGetValue(condition.Key, out var custom) ? JsonNode.Parse(custom.GetRawText()) : null
                };
            }
            return JsonNode.DeepEquals(actual, JsonNode.Parse(condition.Value.GetRawText())) != condition.Not;
        }
        foreach (var rule in definition.ContextRules)
            if (rule.All.All(Matches)) Merge(root, (JsonObject)JsonNode.Parse(rule.Patch.GetRawText())!);
        var result = KenomaJson.Deserialize<GimmickDefinition>(root.ToJsonString())
            ?? throw new InvalidDataException("Empty context variant.");
        if (result.ObjectName != identity) throw new InvalidDataException("Context variants cannot replace object identity.");
        return result;
    }

    static void Merge(JsonObject target, JsonObject patch, bool identifiers = false)
    {
        foreach (var (name, value) in patch)
        {
            string key = identifiers ? name : target.Select(p => p.Key).FirstOrDefault(k => k.Equals(name, StringComparison.OrdinalIgnoreCase)) ?? name;
            if (value == null) { target.Remove(key); continue; }
            if (value is JsonObject fields)
            {
                if (target[key] is not JsonObject child) target[key] = child = new JsonObject();
                bool dictionary = name is "defaults" or "Defaults" or "valueBindings" or "ValueBindings" or "postModes" or "PostModes"
                    or "sprites" or "Sprites" or "shaders" or "Shaders" or "sourceNoOps" or "SourceNoOps" or "unavailableCallbacks" or "UnavailableCallbacks"
                    or "uniforms" or "Uniforms" or "modAliases" or "ModAliases" or "automaticTriggers" or "AutomaticTriggers";
                Merge(child, fields, dictionary);
            }
            else target[key] = value.DeepClone();
        }
    }
}
