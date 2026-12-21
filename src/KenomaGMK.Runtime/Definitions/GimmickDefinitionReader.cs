using System.Text.Json;
using KenomaGMK.Core;

namespace KenomaGMK.Runtime.Definitions;

/// <summary>兼容读取 v1/v2 对象定义，展开 legacy perFrameFunctions。</summary>
public static class GimmickDefinitionReader
{
    public static GimmickDefinition Read(string json, List<string>? migrations = null, Action<string, string>? fail = null)
    {
        var definition = KenomaJson.Deserialize<GimmickDefinition>(json)
            ?? throw new InvalidDataException("Empty object definition.");
        using var document = JsonDocument.Parse(json);
        definition.HasSkinRuleField = JsonSchemaMembers.TryGet(document.RootElement, "skinRules", out _);
        if (!JsonSchemaMembers.TryGet(document.RootElement, "perFrameFunctions", out var functions))
            return definition;
        if (functions.ValueKind != JsonValueKind.Array || functions.GetArrayLength() > 32)
            throw new InvalidDataException("Legacy perFrameFunctions must be an array with at most 32 names.");
        definition.PerFrameBindings ??= [];
        var templates = HostCatalogSource.Read("legacy-per-frame-bindings.json") is { } jsonBindings
            ? KenomaJson.Deserialize<Dictionary<string, Dictionary<string, GimmickScalar>>>(jsonBindings)
                ?? throw new InvalidDataException("Empty legacy expression templates.")
            : null;
        foreach (var function in functions.EnumerateArray())
        {
            string? name = function.ValueKind == JsonValueKind.String ? function.GetString() : null;
            if (string.IsNullOrWhiteSpace(name))
                throw new InvalidDataException("Legacy per-frame function names must be nonempty strings.");
            if (definition.PerFrameBindings.ContainsKey(name)) continue;
            if (templates == null || !templates.TryGetValue(name, out var bindings))
            {
                fail?.Invoke("legacy-per-frame/" + name, "No declarative compatibility template for legacy function: " + name);
                continue;
            }
            definition.PerFrameBindings.Add(name, bindings);
            migrations?.Add("perFrameFunctions/" + name + " -> perFrameBindings");
        }
        return definition;
    }
}
