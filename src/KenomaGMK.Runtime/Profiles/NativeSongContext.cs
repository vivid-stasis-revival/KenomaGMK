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

    /// <summary>按显式 song_id 优先、其次 song_root 下 info.json/song.json 的顺序解析上下文。</summary>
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
        if (songRoot != null && SongResources.Existing(songRoot, "info.json", "song.json") is { } file)
        {
            try
            {
                using var document = JsonDocument.Parse(ResourcePaths.ReadText(file, ResourceLimits.ManifestBytes, unlimited));
                if (ReadSongId(document.RootElement) is { } parsedId) return Make(parsedId, file + "#song_id");
            }
            catch (Exception ex) when (ResourcePaths.IsResourceError(ex))
            {
                return Make(null, "unavailable:" + file);
            }
        }
        return Make(null, "unspecified");
    }

    static int? ReadSongId(JsonElement item) => item.ValueKind == JsonValueKind.Object
        && item.TryGetProperty("song_id", out var value)
        && value.ValueKind == JsonValueKind.Number && value.TryGetInt32(out int id) && id >= 0 ? id : null;

    public void ApplyDefaults(GimmickDefinition definition)
    {
        if (ObscureInfo && !definition.Defaults.ContainsKey("uialpha")) definition.Defaults["uialpha"] = 0;
    }

    public GimmickDefinition ApplyDefinition(GimmickDefinition definition)
    {
        ApplyDefaults(definition);
        if (definition.ContextRules.Count == 0) return definition;
        JsonObject root = (JsonObject)KenomaJson.SerializeToNode(definition)!;
        string identity = definition.ObjectName;
        bool Matches(GimmickContextCondition condition)
        {
            JsonNode? actual = condition.Key switch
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
