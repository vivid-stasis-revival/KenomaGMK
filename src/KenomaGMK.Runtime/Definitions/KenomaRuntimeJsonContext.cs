using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;
using KenomaGMK.Core;
using KenomaGMK.Runtime.Profiles;
using KenomaGMK.Runtime.Timeline;

namespace KenomaGMK.Runtime.Definitions;

/// <summary>NativeAOT 及裁剪环境共用的 Runtime JSON 源生成上下文。</summary>
[JsonSourceGenerationOptions(PropertyNameCaseInsensitive = true, WriteIndented = true)]
[JsonSerializable(typeof(GimmickDefinition))]
[JsonSerializable(typeof(GimmickDefinition[]))]
[JsonSerializable(typeof(GimmickSpriteRequirement))]
[JsonSerializable(typeof(Dictionary<string, GimmickSprite>))]
[JsonSerializable(typeof(Dictionary<string, GimmickScalar>))]
[JsonSerializable(typeof(Dictionary<string, Dictionary<string, GimmickScalar>>))]
[JsonSerializable(typeof(Dictionary<string, string[]>))]
[JsonSerializable(typeof(GameFxProfile.Layer))]
[JsonSerializable(typeof(GameFxProfile.RoomFile))]
[JsonSerializable(typeof(GameFxProfile.RoomFile[]))]
[JsonSerializable(typeof(RoomAssociations.Catalog))]
[JsonSerializable(typeof(CustomTimeline.Ignored[]))]
[JsonSerializable(typeof(ChartPlaybackMap.Segment[]))]
[JsonSerializable(typeof(ChartPlaybackMap.Control[]))]
public partial class KenomaRuntimeJsonContext : JsonSerializerContext;

/// <summary>无反射 JSON 读写助手。</summary>
public static class KenomaJson
{
    static JsonTypeInfo<T> Info<T>() =>
        (JsonTypeInfo<T>)KenomaRuntimeJsonContext.Default.GetTypeInfo(typeof(T))!;

    public static T? Deserialize<T>(string json) => JsonSerializer.Deserialize(json, Info<T>());
    public static T? Deserialize<T>(Stream json) => JsonSerializer.Deserialize(json, Info<T>());
    public static T? Deserialize<T>(JsonElement json) => json.Deserialize(Info<T>());
    public static JsonElement SerializeToElement<T>(T value) => JsonSerializer.SerializeToElement(value, Info<T>());
    public static JsonNode? SerializeToNode<T>(T value) => JsonSerializer.SerializeToNode(value, Info<T>());
}
