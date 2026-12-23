using System.Text.Json;
using System.Text.Json.Serialization;
using KenomaGMK.Core;

namespace KenomaGMK.Runtime.Definitions;

/// <summary>兼容 manifest.json 的对象契约字典与 NVS 简化目录的字符串数组形式（NativeAOT 安全）。</summary>
public sealed class RequiredSpriteDictionaryConverter : JsonConverter<Dictionary<string, GimmickSpriteRequirement>>
{
    public override Dictionary<string, GimmickSpriteRequirement> Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        var result = new Dictionary<string, GimmickSpriteRequirement>(StringComparer.Ordinal);
        if (reader.TokenType == JsonTokenType.StartArray)
        {
            while (reader.Read() && reader.TokenType != JsonTokenType.EndArray)
            {
                if (reader.TokenType != JsonTokenType.String) throw new JsonException("Expected sprite name string.");
                string name = reader.GetString()!;
                result[name] = new GimmickSpriteRequirement();
            }
            return result;
        }
        if (reader.TokenType != JsonTokenType.StartObject)
            throw new JsonException("Expected requiredSprites object or string array.");
        while (reader.Read() && reader.TokenType != JsonTokenType.EndObject)
        {
            if (reader.TokenType != JsonTokenType.PropertyName) throw new JsonException("Expected property name.");
            string key = reader.GetString()!;
            reader.Read();
            var req = JsonSerializer.Deserialize(ref reader, KenomaRuntimeJsonContext.Default.GimmickSpriteRequirement)
                ?? throw new JsonException("Invalid sprite requirement.");
            result[key] = req;
        }
        return result;
    }

    public override void Write(Utf8JsonWriter writer, Dictionary<string, GimmickSpriteRequirement> value, JsonSerializerOptions options)
    {
        writer.WriteStartObject();
        foreach (var (key, item) in value)
        {
            writer.WritePropertyName(key);
            JsonSerializer.Serialize(writer, item, KenomaRuntimeJsonContext.Default.GimmickSpriteRequirement);
        }
        writer.WriteEndObject();
    }
}

/// <summary>对象演出的声明式定义；作为 KG manifest 与 NVS 原生目录共用的唯一模型。</summary>
public sealed class GimmickDefinition
{
    public int Version { get; set; } = 1;
    public string ObjectName { get; set; } = "";
    public List<GimmickBehaviorDefinition> Behaviors { get; set; } = [];
    public Dictionary<string, GimmickSignalDefinition> Signals { get; set; } = [];
    public Dictionary<string, GimmickFunctionProgram> FunctionPrograms { get; set; } = [];
    public List<GimmickSkinRule> SkinRules { get; set; } = [];
    internal bool HasSkinRuleField { get; set; }
    // Runtime provenance, not a manifest option. Both timeline compilers use this decision.
    internal bool UsesNativeModTiming { get; set; }
    internal GimmickSkinRule[]? RuntimeSkinRules { get; set; }
    public GimmickLifecycleDefinition? CompositeLifecycle { get; set; }
    public List<GimmickContextRule> ContextRules { get; set; } = [];
    public double? PlayfieldLayerDepth { get; set; }

    public GimmickBehaviorDefinition? Behavior(string type)
    {
        for (int i = 0; i < Behaviors.Count; i++)
            if (Behaviors[i].Type == type) return Behaviors[i];
        return null;
    }
    public bool HasBehavior(string type) => Behavior(type) != null;

    public string DisplayName { get; set; } = "OBJECT PROFILE";
    public string[] ProfileAliases { get; set; } = [];
    public string[] PreviewMods { get; set; } = ["scrollspeed", "velocity", "wave", "notealp", "uialpha"];
    public string? RoomPreset { get; set; }
    public string? SourceRoom { get; set; }
    public bool CompleteObject { get; set; } = true;
    public bool ApplicationProxy { get; set; }
    public bool ApplicationProxyUsesUnfilteredSource { get; set; }
    public bool AlwaysApplicationProxy { get; set; }
    public bool PostAfterApplicationProxy { get; set; }
    public bool DisableProxy { get; set; }
    public NativeSequenceDefinition? Sequence { get; set; }
    public Dictionary<string, string> SourceNoOps { get; set; } = [];
    public Dictionary<string, string> UnavailableCallbacks { get; set; } = [];
    public double? InitialBpm { get; set; }
    public double? FixedBpm { get; set; }
    public double? OffsetOverrideMs { get; set; }
    public string? SceneComposite { get; set; }
    public NativeDesktopDefinition? Desktop { get; set; }
    public bool CompositeAfterGui { get; set; }
    public string CompositeSource { get; set; } = "final";
    public List<GimmickShaderMode> CompositePasses { get; set; } = [];
    public OperationConsoleDefinition? Console { get; set; }
    public List<NativeDialogueLine> DialogueTable { get; set; } = [];
    public List<NativeInterludeDefinition> Interludes { get; set; } = [];
    public List<GimmickBpmPoint> BpmOverride { get; set; } = [];
    public string[] ExtraMods { get; set; } = [];
    public string[] CallbackMods { get; set; } = [];
    public Dictionary<string, double> Defaults { get; set; } = [];
    public Dictionary<string, string> ModAliases { get; set; } = [];
    public Dictionary<string, GimmickScalar> ValueBindings { get; set; } = [];
    public Dictionary<string, Dictionary<string, GimmickScalar>> PerFrameBindings { get; set; } = [];
    public Dictionary<string, GimmickCallbackFade> CallbackFades { get; set; } = [];
    public Dictionary<string, GimmickCallbackConstraint> CallbackConstraints { get; set; } = [];
    public string? ResourcePack { get; set; }
    public string ParameterObjectPath { get; set; } = "background.parameters";

    [JsonConverter(typeof(RequiredSpriteDictionaryConverter))]
    public Dictionary<string, GimmickSpriteRequirement> RequiredSprites { get; set; } = [];

    public Dictionary<string, GimmickSprite> Sprites { get; set; } = [];
    public Dictionary<string, GimmickTextureSource> Textures { get; set; } = [];
    public Dictionary<string, string> Shaders { get; set; } = [];
    public Dictionary<string, double> CallbackLifetimes { get; set; } = [];
    public Dictionary<string, List<GimmickDrawing>> Callbacks { get; set; } = [];
    public Dictionary<string, string[]> CallbackCancels { get; set; } = [];
    public Dictionary<string, string> SideCallbacks { get; set; } = [];
    public string[] PositiveSideCallbacks { get; set; } = [];
    public List<GimmickDrawing> Overlays { get; set; } = [];
    public List<GimmickTextOverlay> TextOverlays { get; set; } = [];
    public Dictionary<string, string[]> SourceTextTables { get; set; } = [];
    public List<GimmickRoomLayer> RoomLayers { get; set; } = [];
    public List<GimmickDrawing> MaskLayers { get; set; } = [];
    public GimmickBackground? Background { get; set; }
    public GimmickParticleEmitter? ParticleEmitter { get; set; }
    public string PostModeMod { get; set; } = "shadermode";
    public Dictionary<int, GimmickShaderMode> PostModes { get; set; } = [];
    public List<GimmickShaderMode> PostPasses { get; set; } = [];
    public bool AmbientParticles { get; set; }
    public bool BurstAfterJacket { get; set; }
    public bool Checkerboard { get; set; }
    public int? CheckerMode { get; set; }
    public bool DisableJacketMultiply { get; set; }
    public bool ReplaceJudgmentOverlay { get; set; }
    public bool ClearProxyFooter { get; set; } = true;
    public bool UseCommonPostProcessing { get; set; } = true;
    public bool? UseNativeColorControls { get; set; }
    public bool UseRecolorTint { get; set; }
    public bool HudBeforePost { get; set; }
    /// <summary>Initial global.fade_in_track. Null derives the default from the source components.</summary>
    public bool? FadeInTrack { get; set; }
    public string? HudAfterPostWhenPositive { get; set; }
    public bool ProxyMode00 { get; set; }
    public bool UseCommonWhiteFlash { get; set; } = true;
}
