using System.Text.Json;
using KenomaGMK.Core;
using KenomaGMK.Runtime.Behaviors;
using KenomaGMK.Runtime.Definitions;
using KenomaGMK.Runtime.Effects;
using KenomaGMK.Runtime.Sequence;
using KenomaGMK.Runtime.Timeline;

namespace KenomaGMK.Runtime.Profiles;

/// <summary>抽象资源校验接口；支持磁盘文件校验与 NVS 图集/打包 shader 校验共用同一套 NativeGimmickProfile 能力索引。</summary>
public interface INativeAssetResolver
{
    bool TryResolveSprite(string name, GimmickSprite declaration, out GimmickSprite resolved) { resolved = declaration; return false; }
    bool TryResolveTexture(string name, GimmickTextureSource declaration, Func<string, string> parameterString, out string resolvedId) { resolvedId = ""; return false; }
    bool TryResolveShader(string name, string relative, out string sourceOrKey) { sourceOrKey = ""; return false; }
    bool TryResolveAudio(string kind, string relativePath, out string resolvedPath) { resolvedPath = ""; return false; }
}

/// <summary>一次会话中解析并验证完成的对象资源与支持列表。</summary>
public sealed class NativeGimmickProfile
{
    public GimmickDefinition? Data { get; private set; }
    public string? PlayMode { get; private set; }
    public bool HasPlayModeVariant { get; private set; }
    public NativeChartCaption ChartCaption { get; private set; }
    /// <summary>Unsaved preview defaults only; explicit player data always takes precedence.</summary>
    public NativeStoryContext? PreviewStoryContext { get; private set; }
    public bool ModsSuppressed { get; private set; }

    // The editor and chart exporter must retain the source events even when
    // cc would not execute them. Only the playback timeline sees this copy.
    internal Chart PlaybackChart(Chart source)
    {
        if (!ModsSuppressed) return source;
        var copy = source.CopyForSession();
        copy.Mods.Clear();
        copy.PerFrame.Clear();
        copy.ObjectName = "obj_base_gimmick";
        return copy;
    }
    public string? Manifest { get; private set; }
    public string? DefinitionSource { get; private set; }
    public string AssetsRoot { get; private set; } = "";
    public NativeSongContext SongContext { get; private set; } = new(null, "unspecified");
    public List<string> DefinitionMigrations { get; } = [];
    public bool UseNativeColorControls => Data is { } definition && (definition.UseNativeColorControls ?? definition.CompleteObject);
    public string? ResourceManifest { get; private set; }
    public string? ResourceRoom { get; private set; }
    public bool ResourcePackLoaded { get; private set; }
    public Dictionary<string, GimmickSprite> Sprites { get; } = new(StringComparer.Ordinal);
    public Dictionary<string, string> TextureFiles { get; } = new(StringComparer.Ordinal);
    public Dictionary<string, string> Shaders { get; } = new(StringComparer.Ordinal);
    public Dictionary<string, string> Resources { get; } = new(StringComparer.Ordinal);
    public Dictionary<string, string> Issues { get; } = new(StringComparer.Ordinal);
    public bool ResourcesReady => Data != null && Issues.Count == 0;
    public bool CompleteObject => Data?.CompleteObject == true && ResourcesReady && DeclaredOnlyMods.Count == 0;

    public IReadOnlyList<string> DeclaredOnlyMods => Data == null ? [] : Data.ExtraMods.Concat(Data.Defaults.Keys)
        .Where(name => !supported.Contains(name) && !ChartModNames.Supported.Contains(name))
        .Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToArray();

    readonly HashSet<string> supported = new(StringComparer.Ordinal);
    readonly HashSet<GimmickShaderMode> invalidModes = [];
    readonly Dictionary<string, JsonElement> parameters = new(StringComparer.Ordinal);
    Chart? chart;

    public bool HasStage(string stage) => Data != null && (Data.Overlays.Any(d => d.Stage == stage)
        || stage == GimmickStages.BeforeNotes && Data.RoomLayers.Any(l => GimmickStageEmitter.IsFieldFill(Data, l))
        || Data.Callbacks.Values.Any(items => items.Any(d => d.Stage == stage)));
    public bool Supports(string mod) => supported.Contains(mod);
    public bool HasBehavior(string type) => Data?.HasBehavior(type) == true;
    public GimmickBehaviorDefinition? Behavior(string type) => Data?.Behavior(type);
    public bool IsModeAvailable(GimmickShaderMode mode) => !invalidModes.Contains(mode);

    public NativeGimmickProfile ForkForRender(Chart owner)
    {
        var copy = new NativeGimmickProfile
        {
            Data = Data, Manifest = Manifest, DefinitionSource = DefinitionSource, AssetsRoot = AssetsRoot,
            PlayMode = PlayMode, ModsSuppressed = ModsSuppressed, HasPlayModeVariant = HasPlayModeVariant,
            SongContext = SongContext, ChartCaption = ChartCaption, PreviewStoryContext = PreviewStoryContext,
            ResourceManifest = ResourceManifest, ResourceRoom = ResourceRoom,
            ResourcePackLoaded = ResourcePackLoaded, chart = owner
        };
        copy.DefinitionMigrations.AddRange(DefinitionMigrations);
        foreach (var pair in Sprites) copy.Sprites.Add(pair.Key, pair.Value);
        foreach (var pair in TextureFiles) copy.TextureFiles.Add(pair.Key, pair.Value);
        foreach (var pair in Shaders) copy.Shaders.Add(pair.Key, pair.Value);
        foreach (var pair in Resources) copy.Resources.Add(pair.Key, pair.Value);
        foreach (var pair in Issues) copy.Issues.Add(pair.Key, pair.Value);
        copy.supported.UnionWith(supported);
        copy.invalidModes.UnionWith(invalidModes);
        foreach (var pair in parameters) copy.parameters.Add(pair.Key, pair.Value);
        return copy;
    }

    public void Fail(string component, string message)
    {
        if (Issues.TryGetValue(component, out string? previous) && previous == message) return;
        Issues[component] = message;
        chart?.Diagnostics.Add(new("native-gimmick/" + component, 0, message, true));
        Console.Error.WriteLine("Object resource error [" + component + "]: " + message);
    }

    public sealed record LoadOptions
    {
        public string? SongRoot { get; init; }
        public string? ExplicitDefinitionPath { get; init; }
        public string Profile { get; init; } = "auto";
        public string AssetsRoot { get; init; } = "";
        public NativeSongContext? SongContext { get; init; }
        /// <summary>rhythm / story。未指定时保留已有宿主传入的房间与剧情标志。</summary>
        public string? PlayMode { get; init; }
        public string? NativeRoom { get; init; }
        public string? StoryPlayerName { get; init; }
        public ImageSizeReader? ReadImageSize { get; init; }
        public INativeAssetResolver? AssetResolver { get; init; }
        public bool Unlimited { get; init; }
    }

    /// <summary>加载、校验并解析对象定义与资源；不创建 GPU 纹理。</summary>
    public static NativeGimmickProfile Load(Chart chart, LoadOptions options)
    {
        var result = new NativeGimmickProfile
        {
            chart = chart, AssetsRoot = options.AssetsRoot,
            PlayMode = options.PlayMode == null ? null : NativePlayMode.Normalize(options.PlayMode)
        };
        if (options.Profile == "core") return result;
        if (result.PlayMode == NativePlayMode.Rhythm && NativePlayMode.StoryOnly(chart.ObjectName))
        {
            result.ModsSuppressed = true;
            result.HasPlayModeVariant = true;
            result.ResourceRoom = "scene_gameplay";
            result.SongContext = (options.SongContext ?? result.SongContext) with { Room = result.ResourceRoom };
            return result;
        }

        GimmickDefinition definition;
        string definitionRoot;
        try
        {
            // Base charts have no definition, but cc's song helpers still run.
            result.SongContext = options.SongContext ?? NativeSongContext.Resolve(options.SongRoot,
                nativeRoom: options.NativeRoom, unlimited: options.Unlimited);
            result.ChartCaption = NativeChartCaptions.Resolve(result.SongContext.SongName, options.SongRoot);
            var source = GimmickCatalog.Resolve(chart.ObjectName, options.SongRoot, options.ExplicitDefinitionPath,
                options.Profile, options.AssetsRoot, options.Unlimited);
            if (source == null) return result;
            result.Manifest = source.Location;
            result.DefinitionSource = source.Origin;
            definitionRoot = source.ResourceRoot;
            definition = GimmickDefinitionReader.Read(source.Json, result.DefinitionMigrations, result.Fail);
            if (source.Origin == "embedded" && !string.IsNullOrEmpty(options.AssetsRoot))
            {
                chart.Diagnostics.Add(new("native-gimmick/definition-source", 0,
                    "External object definition not found; using the definition embedded in this build. Assets: " + options.AssetsRoot));
            }
            GimmickValidation.Validate(definition);
            // Context patches may remove the very rules or defaults that distinguish the two modes.
            result.HasPlayModeVariant = NativePlayMode.HasObjectVariant(definition, result.SongContext);
            if (result.PlayMode is { } mode)
                result.SongContext = NativePlayMode.Route(result.SongContext, definition.ObjectName, mode);
            // Context merging serializes omitted lists as []. Capture the distinction
            // before that round trip: an explicit empty rule set opts out of room defaults.
            bool useGameplaySkin = !definition.HasSkinRuleField;
            definition = result.SongContext.ApplyDefinition(definition);
            if (options.StoryPlayerName == null && result.PlayMode != null)
            {
                bool previewSave = NativePlayMode.HasSaveDialogue(definition);
                result.HasPlayModeVariant |= previewSave;
                if (previewSave || result.PlayMode == NativePlayMode.Story)
                    result.PreviewStoryContext = new("Player", previewSave && result.PlayMode == NativePlayMode.Story ? 27 : 0);
            }
            if (result.PlayMode == NativePlayMode.Rhythm && definition.ObjectName is ("obj_self_gimmick" or "obj_stopmotion_gimmick"))
            {
                // obj_note_rendering and the console helpers only use these in the special room.
                definition.SkinRules.Clear();
                foreach (string mod in new[] { "stopmotionnoteskin", "sm_bar_show", "sm_bar_progress", "sm_bg_fade_alpha", "sm_bg_enable", "self_gravebg" })
                    if (definition.ExtraMods.Contains(mod))
                        definition.SourceNoOps.TryAdd(mod, "Not read outside the story room.");
            }
            foreach (var behavior in definition.Behaviors)
            {
                foreach (var (role, name) in behavior.Mods)
                {
                    if (role != name)
                    {
                        if (definition.ModAliases.TryGetValue(role, out var existing) && existing != name)
                            throw new InvalidDataException("Ambiguous component mod role: " + role);
                        definition.ModAliases[role] = name;
                        if (!definition.Defaults.ContainsKey(name) && definition.Defaults.TryGetValue(role, out var initial))
                            definition.Defaults[name] = initial;
                    }
                }
            }
            result.ResourceRoom = result.SongContext.Room ?? options.NativeRoom ?? definition.SourceRoom;
            GimmickValidation.Validate(definition);
            bool consoleRoom = definition.HasBehavior("crt-console") &&
                result.ResourceRoom is "scene_gameplay_self" or "scene_gameplay_stopmotion";
            bool nativeSource = source.Origin is "shared" or "embedded" || consoleRoom;
            NativeNoteSkinState.BindGameplay(definition, result.ResourceRoom, nativeSource && useGameplaySkin);
            // SELF declares the control but the room guard in obj_note_rendering never reads it.
            if (nativeSource && definition.SkinRules.Count == 0 && result.ResourceRoom == "scene_gameplay_self"
                && definition.ExtraMods.Contains("stopmotionnoteskin"))
                definition.SourceNoOps.TryAdd("stopmotionnoteskin", "Read only in scene_gameplay_stopmotion.");
            if (options.Profile == "auto" && definition.ObjectName != chart.ObjectName)
                throw new InvalidDataException($"Object definition is for {definition.ObjectName}, not {chart.ObjectName}.");
            definition.UsesNativeModTiming = source.Origin is "shared" or "embedded"
                && chart.ObjectName is not ("obj_base_gimmick" or "obj_custom_gimmick");
            result.Data = definition;
        }
        catch (Exception ex) when (ResourcePaths.IsResourceError(ex))
        {
            result.Fail("definition", ex.Message);
            return result;
        }

        string packRoot = definitionRoot;
        var spriteDefinitions = new Dictionary<string, GimmickSprite>(definition.Sprites, StringComparer.Ordinal);
        if (definition.ResourcePack != null)
        {
            try
            {
                if (options.SongRoot == null)
                    throw new InvalidDataException("The object requires a resource pack, but no song directory is available.");
                result.ResourceManifest = ResourcePaths.ContainedFile(options.SongRoot, definition.ResourcePack);
                packRoot = Path.GetDirectoryName(result.ResourceManifest)!;
                using var document = JsonDocument.Parse(ResourcePaths.ReadText(result.ResourceManifest, ResourceLimits.ManifestBytes, options.Unlimited));
                JsonElement root = document.RootElement;
                if (JsonSchemaMembers.Get(root, "version").GetInt32() != 1)
                    throw new InvalidDataException("Unsupported resource pack version.");
                if (JsonSchemaMembers.TryGet(root, "sprites", out var sprites))
                {
                    var external = KenomaJson.Deserialize<Dictionary<string, GimmickSprite>>(sprites)
                        ?? throw new InvalidDataException("Resource pack has no sprite dictionary.");
                    if (external.Count > 64) throw new InvalidDataException("Resource pack exceeds 64 sprite groups.");
                    foreach (var (name, sprite) in external) spriteDefinitions[name] = sprite;
                }
                if (JsonSchemaMembers.TryGet(root, "room", out var room) && room.ValueKind == JsonValueKind.String)
                    result.ResourceRoom = result.SongContext.Room ?? options.NativeRoom ?? room.GetString();
                JsonElement source = root;
                bool hasParameters = true;
                foreach (string part in definition.ParameterObjectPath.Split('.', StringSplitOptions.RemoveEmptyEntries))
                {
                    if (source.ValueKind != JsonValueKind.Object || !JsonSchemaMembers.TryGet(source, part, out var next))
                    {
                        hasParameters = false;
                        break;
                    }
                    source = next;
                }
                if (hasParameters && source.ValueKind == JsonValueKind.Object)
                    foreach (var property in source.EnumerateObject()) result.parameters[property.Name] = property.Value.Clone();
                result.ResourcePackLoaded = true;
                result.Resources["resource-pack"] = result.ResourceManifest;
            }
            catch (Exception ex) when (ResourcePaths.IsResourceError(ex))
            {
                result.Fail("manifest", ex.Message);
            }
        }

        ResolveAssets(result, definition, spriteDefinitions, definitionRoot, packRoot, options);
        result.BindNoisePage(definition, options);
        return result;
    }

    // 6222 binds sprite_get_texture(sp_noise2, 0), not the sprite's cropped frame.
    // Only the original disk pack provides that page. Other hosts own their atlas layout.
    void BindNoisePage(GimmickDefinition definition, LoadOptions options)
    {
        const string page = CustomMaterial.NoisePage;
        if (options.AssetResolver != null || string.IsNullOrEmpty(AssetsRoot) ||
            !Sprites.ContainsKey(CustomMaterial.NoiseSprite) || Sprites.ContainsKey(page) || TextureFiles.ContainsKey(page))
            return;
        if (DefinitionSource is not ("shared" or "embedded") &&
            !(DefinitionSource == "explicit" && Manifest == Path.GetFullPath(
                Path.Combine(AssetsRoot, "Gimmicks", definition.ObjectName, "manifest.json"))))
            return;

        var modes = GimmickValidation.ShaderModes(definition).Select(pair => pair.Item2)
            .Where(mode => mode.Samplers.GetValueOrDefault(CustomMaterial.NoiseSampler) == CustomMaterial.NoiseSprite)
            .ToArray();
        if (modes.Length == 0) return;
        try
        {
            string path = ResourcePaths.ContainedFile(AssetsRoot, page);
            // The page is shared with the host's common FX, not resident in each object's sprite cache.
            if (options.ReadImageSize != null)
                new ImageResourceBudget(options.ReadImageSize, options.Unlimited).Check(path);
            TextureFiles[page] = Resources[page] = path;
            foreach (var mode in modes)
                mode.ResolvedSamplers = new(mode.Samplers, StringComparer.Ordinal)
                {
                    [CustomMaterial.NoiseSampler] = page
                };
        }
        catch (FileNotFoundException) { } // Older packs can still sample the sprite.
        catch (Exception ex) when (ResourcePaths.IsResourceError(ex)) { Fail(page, ex.Message); }
    }

    static void ResolveAssets(NativeGimmickProfile result, GimmickDefinition definition,
        Dictionary<string, GimmickSprite> spriteDefinitions, string definitionRoot, string packRoot, LoadOptions options)
    {
        var budget = options.ReadImageSize != null ? new ImageResourceBudget(options.ReadImageSize, options.Unlimited) : null;
        string RootFor(string? scope) => scope switch
        {
            null or "pack" => packRoot,
            "definition" => definitionRoot,
            "shared" => result.AssetsRoot,
            _ => throw new InvalidDataException("Unknown resource scope: " + scope)
        };

        foreach (var (name, sprite) in spriteDefinitions)
        {
            try
            {
                if (options.AssetResolver?.TryResolveSprite(name, sprite, out var resolved) == true)
                {
                    result.Sprites[name] = resolved;
                    continue;
                }
                bool hasPaths = sprite.Frames.Count > 0;
                GimmickValidation.ValidateSprite(sprite, requireFramePaths: hasPaths);
                if (definition.RequiredSprites.TryGetValue(name, out var expected) && !expected.IsNameOnly &&
                    (sprite.Width != expected.Width || sprite.Height != expected.Height || sprite.EffectiveFrameCount != expected.Frames))
                    throw new InvalidDataException($"Expected {expected.Width}x{expected.Height}, {expected.Frames} frame(s).");
                var frames = new List<string>();
                foreach (string relative in sprite.Frames)
                {
                    string file = ResourcePaths.ContainedFile(RootFor(sprite.Scope), relative);
                    if (budget != null && (sprite.Lazy ? new ImageResourceBudget(options.ReadImageSize!, options.Unlimited).Check(file) : budget.Check(file))
                        != (sprite.Width, sprite.Height))
                        throw new InvalidDataException("Decoded dimensions differ from manifest: " + relative);
                    frames.Add(file);
                }
                result.Sprites[name] = new GimmickSprite
                {
                    Lazy = sprite.Lazy, Width = sprite.Width, Height = sprite.Height,
                    OriginX = sprite.OriginX, OriginY = sprite.OriginY, Frames = frames, FrameCount = sprite.FrameCount
                };
                if (frames.Count > 0) result.Resources[name] = string.Join("; ", frames);
            }
            catch (Exception ex) when (ResourcePaths.IsResourceError(ex))
            {
                result.Fail(name, ex.Message);
            }
        }
        foreach (string name in definition.RequiredSprites.Keys)
            if (!spriteDefinitions.ContainsKey(name)) result.Fail(name, "Missing required sprite entry: " + name);
        foreach (var behavior in definition.Behaviors)
            foreach (var (role, name) in behavior.Mods.Count >= 0 ? behavior.Sprites : []) // map component sprite aliases
                if (role != name && result.Sprites.TryGetValue(name, out var sprite))
                {
                    if (result.Sprites.TryGetValue(role, out var existing) && !ReferenceEquals(existing, sprite))
                        throw new InvalidDataException("Ambiguous component sprite role: " + role);
                    result.Sprites[role] = sprite;
                }

        foreach (var (name, texture) in definition.Textures)
        {
            try
            {
                if (options.AssetResolver?.TryResolveTexture(name, texture, result.ParameterString, out var resolvedTex) == true)
                {
                    result.TextureFiles[name] = resolvedTex;
                    result.Resources[name] = resolvedTex;
                    continue;
                }
                IEnumerable<GimmickResourceLocation> candidates = texture.Candidates;
                if (texture.Parameter != null)
                {
                    string parameter = result.ParameterString(texture.Parameter);
                    candidates = texture.Aliases.TryGetValue(parameter, out var aliases)
                        ? aliases : [new GimmickResourceLocation { Path = parameter }];
                }
                string? file = null;
                foreach (var candidate in candidates)
                {
                    try { file = ResourcePaths.ContainedFile(RootFor(candidate.Scope), candidate.Path); break; }
                    catch (FileNotFoundException) { }
                }
                if (file == null) throw new FileNotFoundException("No declared texture candidate is available: " + name);
                budget?.Check(file);
                result.TextureFiles[name] = file;
                result.Resources[name] = file;
            }
            catch (Exception ex) when (ResourcePaths.IsResourceError(ex))
            {
                result.Fail(name, ex.Message);
            }
        }

        foreach (var (name, relative) in definition.Shaders)
        {
            try
            {
                if (options.AssetResolver?.TryResolveShader(name, relative, out var resolvedShader) == true)
                {
                    result.Shaders[name] = resolvedShader;
                    result.Resources[name] = resolvedShader;
                    continue;
                }
                string file = ResourcePaths.ContainedFile(packRoot, relative);
                string source = ResourcePaths.ReadText(file, ResourceLimits.ManifestBytes, options.Unlimited);
                if (!source.Contains("void main", StringComparison.Ordinal))
                    throw new InvalidDataException("GLSL main function is missing.");
                result.Shaders[name] = source;
                result.Resources[name] = file;
            }
            catch (Exception ex) when (ResourcePaths.IsResourceError(ex))
            {
                result.Fail(name, relative + ": " + ex.Message);
            }
        }

        foreach (var (component, mode) in GimmickValidation.ShaderModes(definition))
        {
            try
            {
                foreach (var scalar in mode.Uniforms.Values.SelectMany(values => values))
                {
                    if (scalar.Parameter != null)
                    {
                        double value = result.ParameterNumber(scalar.Parameter, scalar.ParameterIndex);
                        if (scalar.ParameterMinimumExclusive is { } minimum && value <= minimum)
                            throw new InvalidDataException("Resource parameter must be greater than " + minimum + ": " + scalar.Parameter);
                    }
                }
            }
            catch (Exception ex) when (ResourcePaths.IsResourceError(ex))
            {
                result.invalidModes.Add(mode);
                result.Fail(component, ex.Message);
            }
        }

        result.IndexSupportedMods(definition);
        foreach (var action in definition.Interludes.SelectMany(i => i.Steps).SelectMany(s => s.Actions).Where(a => a.Path != null))
        {
            try
            {
                if (options.AssetResolver?.TryResolveAudio("interlude-audio", action.Path!, out var resolvedAudio) == true)
                {
                    result.Resources["interlude-audio/" + action.Path] = resolvedAudio;
                    continue;
                }
                string file = ResourcePaths.ContainedFile(definitionRoot, action.Path!);
                if (ResourceLimits.Exceeds(new FileInfo(file).Length, ResourceLimits.ChartBytes, options.Unlimited))
                    throw new InvalidDataException("Interlude audio exceeds 128 MiB.");
                result.Resources["interlude-audio/" + action.Path] = file;
            }
            catch (Exception ex) when (ResourcePaths.IsResourceError(ex))
            {
                result.Fail("interlude-audio/" + action.Path, ex.Message);
            }
        }
        foreach (var cue in definition.Sequence?.AudioCues ?? [])
        {
            try
            {
                if (options.AssetResolver?.TryResolveAudio("audio", cue.Path, out var resolvedAudio) == true)
                {
                    result.Resources["audio/" + cue.Path] = resolvedAudio;
                    continue;
                }
                string file = ResourcePaths.ContainedFile(definitionRoot, cue.Path);
                if (ResourceLimits.Exceeds(new FileInfo(file).Length, ResourceLimits.ChartBytes, options.Unlimited))
                    throw new InvalidDataException("Voice resource exceeds 128 MiB.");
                result.Resources["audio/" + cue.Path] = file;
            }
            catch (Exception ex) when (ResourcePaths.IsResourceError(ex))
            {
                result.Fail("audio/" + cue.Path, ex.Message);
            }
        }

        if (definition.Sequence?.Story.Any(cue => cue.FormatPlayerName || cue.Speaker == "DO_ST") == true
            && string.IsNullOrWhiteSpace(options.StoryPlayerName ?? result.PreviewStoryContext?.PlayerName))
            result.Fail("story-context", "NativeStoryContext.PlayerName, StoryProgress and SelectedTitle are needed for source-save-dependent dialogue.");
        if (definition.ParticleEmitter is { FidelityNote: { } note } emitter && result.Sprites.ContainsKey(emitter.Sprite))
            result.chart?.Diagnostics.Add(new("native-gimmick/particles", 0, note));
    }

    public double ParameterNumber(string name, int index = -1)
    {
        if (!parameters.TryGetValue(name, out var value))
            throw new InvalidDataException("Missing resource parameter: " + name);
        if (index >= 0)
        {
            if (value.ValueKind != JsonValueKind.Array || index >= value.GetArrayLength())
                throw new InvalidDataException($"Resource parameter {name} has no component {index}.");
            value = value[index];
        }
        if (value.ValueKind != JsonValueKind.Number || !value.TryGetDouble(out double number) || !double.IsFinite(number))
            throw new InvalidDataException("Missing/non-finite resource parameter: " + name);
        return number;
    }

    string ParameterString(string name) => parameters.TryGetValue(name, out var value) && value.ValueKind == JsonValueKind.String
        && value.GetString() is { } text ? text : throw new InvalidDataException("Missing string resource parameter: " + name);

    void IndexSupportedMods(GimmickDefinition definition)
    {
        supported.UnionWith(NativeGimmickCapabilities.Mods(definition));
        supported.UnionWith(definition.FunctionPrograms.Values.SelectMany(program => program.Inputs));
        supported.UnionWith(definition.Signals.Keys);
        foreach (var rule in NativeNoteSkinState.Rules(definition)) if (rule.Mod != null) supported.Add(rule.Mod);
        if (definition.Sequence is { } sequence)
        {
            supported.UnionWith(sequence.Mods.Values);
            supported.UnionWith(sequence.Story.Select(c => c.Trigger));
            supported.UnionWith(sequence.ModWrites.Select(c => c.Mod));
            supported.UnionWith(sequence.SceneActions.Select(c => c.Trigger));
            supported.UnionWith(sequence.StoryWindows.Select(c => c.Trigger));
            supported.UnionWith(sequence.AudioCues.Select(c => c.Trigger));
            supported.UnionWith(sequence.MusicFades.Select(c => c.Trigger));
            supported.UnionWith(sequence.SongSeeks.Select(c => c.Trigger));
        }
        supported.UnionWith(definition.SourceNoOps.Keys);
        supported.UnionWith(definition.UnavailableCallbacks.Keys);
        supported.UnionWith(definition.Interludes.Select(i => i.Trigger));
        supported.UnionWith(definition.Callbacks.Keys);
        supported.UnionWith(definition.CallbackCancels.Keys);
        supported.UnionWith(definition.SideCallbacks.Keys);
        supported.UnionWith(definition.TextOverlays.SelectMany(text => new[] { text.IndexMod, text.AlphaMod }).OfType<string>());
        supported.UnionWith(definition.ModAliases.Keys);
        supported.UnionWith(definition.ModAliases.Values);
        supported.UnionWith(definition.ValueBindings.Keys);
        foreach (var scalar in definition.ValueBindings.Values) ScalarMods(scalar);
        supported.UnionWith(definition.CallbackFades.Keys);
        foreach (var outputs in definition.PerFrameBindings.Values) supported.UnionWith(outputs.Keys);

        IEnumerable<GimmickDrawing> drawings = definition.Overlays.Concat(definition.Callbacks.Values.SelectMany(items => items))
            .Concat(definition.MaskLayers).Concat(definition.RoomLayers.SelectMany(layer => layer.Drawings));
        if (definition.Background is { } background) drawings = drawings.Append(background.Drawing);
        foreach (var drawing in drawings)
        {
            if (drawing.AlphaMod != null) supported.Add(drawing.AlphaMod);
            if (drawing.FrameMod != null) supported.Add(drawing.FrameMod);
            foreach (var scalar in drawing.Bindings.Values) ScalarMods(scalar);
            if (drawing.HsvTint is { } tint) ScalarMods(tint.Hue);
        }
        foreach (var layer in definition.RoomLayers)
        {
            if (layer.AlphaMod != null) supported.Add(layer.AlphaMod);
            if (layer.VisibleMod != null) supported.Add(layer.VisibleMod);
            if (layer.FrameMod != null) supported.Add(layer.FrameMod);
            if (layer.FrameSpeedMod != null) supported.Add(layer.FrameSpeedMod);
            foreach (var scalar in layer.Bindings.Values) ScalarMods(scalar);
        }
        if (definition.PostModes.Count > 0) supported.Add(definition.PostModeMod);
        foreach (var scalar in GimmickValidation.ShaderModes(definition)
            .SelectMany(pair => pair.Mode.Uniforms.Values).SelectMany(values => values)
            .Concat(definition.PerFrameBindings.Values.SelectMany(bindings => bindings.Values)))
            ScalarMods(scalar);
        if (definition.ParticleEmitter is { } emitter)
        {
            supported.Add(emitter.IntervalMod);
            if (emitter.SaturationMod != null) supported.Add(emitter.SaturationMod);
        }
    }

    void ScalarMods(GimmickScalar scalar)
    {
        supported.UnionWith(scalar.Mods);
        supported.UnionWith(scalar.MultiplyMods);
        if (scalar.MultiplyMod != null) supported.Add(scalar.MultiplyMod);
    }
}
