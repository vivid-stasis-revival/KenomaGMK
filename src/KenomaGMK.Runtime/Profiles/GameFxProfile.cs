using System.Text.Json;
using KenomaGMK.Core;
using KenomaGMK.Runtime.Definitions;
using KenomaGMK.Runtime.Timeline;

namespace KenomaGMK.Runtime.Profiles;

/// <summary>房间滤镜配置与资源校验；支持磁盘 RoomFX 文件及宿主预注册的房间目录。</summary>
public sealed class GameFxProfile
{
    public sealed class RoomFile
    {
        public string Room { get; set; } = "";
        public List<Layer> Layers { get; set; } = [];

        // Catalogs are shared by custom and vanilla hosts. Never move the original layers.
        Layer[]? customGameplay;
        internal Layer[] CustomGameplay => LazyInitializer.EnsureInitialized(ref customGameplay,
            () => ComposeCustomGameplay(Layers, true));
    }

    public sealed class Layer
    {
        public string Name { get; set; } = "";
        public string Filter { get; set; } = "";
        public int Depth { get; set; }
        public bool Visible { get; set; } = true;
        public bool Enabled { get; set; } = true;
        public Dictionary<string, JsonElement> Parameters { get; set; } = [];
        public string? TexturePath { get; set; }
        public string? VisibilityMod { get; set; }
        public Dictionary<string, string> ParameterMods { get; set; } = [];

        public double Number(string name)
        {
            if (!Parameters.TryGetValue(name, out var p) || p.ValueKind != JsonValueKind.Number || !p.TryGetDouble(out double v)
                || !double.IsFinite(v))
                throw new InvalidDataException("Missing/non-finite FX parameter: " + name);
            return v;
        }

        public double[] Vector(string name, int length)
        {
            if (!Parameters.TryGetValue(name, out var p) || p.ValueKind != JsonValueKind.Array || p.GetArrayLength() != length)
                throw new InvalidDataException($"FX parameter {name} requires {length} values.");
            var v = p.EnumerateArray().Select(e => e.GetDouble()).ToArray();
            if (v.Any(x => !double.IsFinite(x))) throw new InvalidDataException("Non-finite FX vector: " + name);
            return v;
        }
    }

    // Custom Song Mod: FXLayerFix/fx_layer_add.gml (before LoadSong) + 6222 fx_create defaults.
    // The room's posterise object starts at 4; CGMK Step writes mod_fx_posterize (initially 32).
    // The extra tintLayer is created by CGMK InitNonBaseFX, not the stock room.
    static readonly Lazy<RoomFile> CustomSongFx = new(() => KenomaJson.Deserialize<RoomFile>("""
        {"room":"scene_gameplay","layers":[
          {"name":"FX_red","filter":"_filter_colourise","depth":-2300,"visible":false,
           "parameters":{"g_Intensity":1,"g_TintCol":[1,0.5,0.2,1]}},
          {"name":"FX_twirl","filter":"_filter_twirl_distort","depth":-2200,
           "parameters":{"g_DistortAngle":0,"g_DistortRadius":1,"g_DistortOffset":[0,0]}},
          {"name":"FX_posterize","filter":"_filter_posterise","depth":-2100,"visible":false,
           "parameters":{"g_ColourLevels":4},"visibilityMod":"fx_posterize_vis"},
          {"name":"FX_edge","filter":"_filter_edgedetect","depth":-2000,"visible":false,
           "parameters":{"g_Threshold":0}},
          {"name":"FX_hue","filter":"_filter_hue","depth":-1900,
           "parameters":{"g_HueShift":0,"g_HueSaturation":1}},
          {"name":"FX_underwater","filter":"_filter_underwater","depth":-1400,
           "parameters":{"g_Distort1Speed":0.01,"g_Distort2Speed":0.03,"g_Distort1Scale":[20,2],
             "g_Distort2Scale":[100,10],"g_Distort1Amount":0.01,"g_Distort2Amount":0.01,
             "g_ChromaSpreadAmount":1,"g_CamOffsetScale":1,"g_GlintCol":[0,0,0,1],
             "g_TintCol":[1,1,1,1],"g_AddCol":[0,0,0,1],"g_DistortTexture":"_filter_underwater_noise_sprite"}},
          {"name":"FX_zoom","filter":"_filter_zoom_blur","depth":300,"visible":false,
           "parameters":{"g_ZoomBlurCenter":[0.5,0.5],"g_ZoomBlurIntensity":0.5,
             "g_ZoomBlurFocusRadius":0,"g_ZoomBlurTexture":"_filter_zoom_blur_noise"}},
          {"name":"tintLayer","filter":"_filter_colourise","depth":-2400,
           "parameters":{"g_Intensity":0,"g_TintCol":[1,1,1,1]}}
        ]}
        """)!);

    static Layer[] ComposeCustomGameplay(IEnumerable<Layer> original, bool nonBase)
    {
        var csm = CustomSongFx.Value.Layers;
        var result = new List<Layer>();
        // KG's older bundled runtime manifest already contains some CSM layers.
        // Reuse resolved texture paths, but don't duplicate old snapshots or touch KG-only effects.
        foreach (var source in original)
        {
            if (csm.Any(l => l.Name == source.Name)) continue;
            result.Add(Copy(source));
        }
        if (nonBase)
            foreach (var source in csm)
            {
                var copy = Copy(source);
                copy.TexturePath = original.FirstOrDefault(l => l.Name == source.Name && l.Filter == source.Filter)?.TexturePath;
                result.Add(copy);
            }

        // CGMK MoveGlobalFXAboveProxy moves only these named layers as a group.
        var moved = result.Where(l => l.Name is "FX_film" or "FX_chroma" or "FX_contrast" or "FX_red"
            or "FX_twirl" or "FX_posterize" or "FX_edge" or "FX_hue" or "FX_underwater" or "FX_glow" or "tintLayer").ToArray();
        if (moved.Length > 0)
        {
            int offset = -3100 - moved.Max(l => l.Depth);
            foreach (var layer in moved) layer.Depth += offset;
        }
        // Stable order: Runner draws stock Contrast before the later-created Underwater at -3100.
        return result.OrderByDescending(l => l.Depth).ToArray();

        static Layer Copy(Layer l) => new()
        {
            Name = l.Name, Filter = l.Filter, Depth = l.Depth, Visible = l.Name == "FX_chroma" || l.Visible,
            Enabled = l.Enabled, Parameters = new(l.Parameters), TexturePath = l.TexturePath,
            VisibilityMod = l.VisibilityMod, ParameterMods = new(l.ParameterMods)
        };
    }

    static readonly object BuiltInGate = new();
    static Lazy<IReadOnlyDictionary<string, RoomFile>> registeredRooms =
        new(() => new Dictionary<string, RoomFile>(StringComparer.Ordinal));

    /// <summary>惰性注册预编译的内置房间目录 JSON 数组（如 NVS 内嵌目录）。</summary>
    public static void RegisterBuiltInCatalogJson(string jsonArray)
    {
        var lazy = new Lazy<IReadOnlyDictionary<string, RoomFile>>(() =>
        {
            var files = KenomaJson.Deserialize<RoomFile[]>(jsonArray)
                ?? throw new InvalidDataException("Empty built-in room FX catalog.");
            return files.ToDictionary(r => r.Room, StringComparer.Ordinal);
        }, LazyThreadSafetyMode.ExecutionAndPublication);
        lock (BuiltInGate) registeredRooms = lazy;
    }

    /// <summary>将预设或简短房间名规范化为场景名（如 gameplay -> scene_gameplay）。</summary>
    public static string ResolveRoomProfileName(string? preset)
    {
        string name = string.IsNullOrEmpty(preset) ? "gameplay" : preset;
        return name.StartsWith("scene_gameplay", StringComparison.Ordinal) ? name
            : name == "gameplay" ? "scene_gameplay" : "scene_gameplay_" + name;
    }

    /// <summary>尝试从已注册的内置房间 FX 目录读取指定房间定义。</summary>
    public static bool TryFindBuiltInRoom(string roomName, out RoomFile? file)
    {
        Lazy<IReadOnlyDictionary<string, RoomFile>> lazy;
        lock (BuiltInGate) lazy = registeredRooms;
        return lazy.Value.TryGetValue(roomName, out file);
    }

    public string? Path { get; private set; }
    public string? Room { get; private set; }
    public string Source { get; private set; } = "none";
    public bool AutoFallback { get; private set; }
    /// <summary>Only the bundled 6222 custom gameplay room has this measured opaque Background boundary.</summary>
    public bool HasOpaqueGameplayBackground { get; private set; }
    public string? RoomAssociation { get; private set; }
    public List<Layer> Layers { get; } = [];
    public string? DynamicDefinitions { get; private set; }

    public static readonly string[] Presets =
    [
        "auto", "gameplay", "plaudite", "angelstar", "scarletdeath", "extendnova", "sekaisen", "starcrashers", "lastwish", "firstbreath", "none"
    ];

    public static readonly string[] FilmParameters =
        "FlickerIntensity FlickerSpeed JitterIntensity Saturation SpeckIntensity BarScale BarSpeed BarFrequency RingScale RingSharpness RingIntensity"
            .Split(' ').Select(n => "g_OldFilm" + n).ToArray();

    public static readonly Dictionary<string, string> ModLayers = new()
    {
        ["fx_film"] = "FX_film",
        ["fx_edge"] = "FX_edge",
        ["fx_chroma_distort"] = "FX_chroma",
        ["fx_contrast"] = "FX_contrast",
        ["BG_ditortAmount"] = "LBG"
    };

    public static string NormalizePreset(string name) => name.StartsWith("scene_gameplay_", StringComparison.Ordinal)
        ? name[15..] : name == "scene_gameplay" ? "gameplay" : name;

    public Layer? Find(string name) => Layers.FirstOrDefault(l => l.Name == name);

    public sealed record LoadOptions
    {
        public string? SongRoot { get; init; }
        public string? ExplicitPath { get; init; }
        public string RoomPreset { get; init; } = "auto";
        public string AssetsRoot { get; init; } = "";
        public string? GimmickExtrasRoot { get; init; }
        public string Difficulty { get; init; } = "";
        public NativeGimmickProfile? Native { get; init; }
        public bool EnableDistortBg { get; init; } = true;
        public bool EnableNonBaseFx { get; init; } = true;
        public bool JacketGlow { get; init; }
        public ImageSizeReader? ReadImageSize { get; init; }
        public Func<string, string?>? ResolveSampler { get; init; }
        public bool Unlimited { get; init; }
    }

    public static GameFxProfile Load(Chart chart, LoadOptions options)
    {
        var result = new GameFxProfile();
        string preset = NormalizePreset(options.RoomPreset ?? "auto");
        if (!Presets.Contains(preset)) throw new InvalidDataException("Unknown room preset: " + options.RoomPreset);

        string? selected = null;
        result.Path = options.ExplicitPath;
        if (result.Path != null)
        {
            result.Source = "external";
        }
        else if (preset == "auto" && options.SongRoot != null && (result.Path = SongResources.Existing(options.SongRoot, "gimmick-fx.json")) != null)
        {
            result.Source = "local";
        }
        else if (preset != "none")
        {
            selected = preset == "auto" ? options.Native?.Data?.RoomPreset ?? "gameplay" : preset;
            if (selected == "none") selected = null;

            if (preset == "auto" && chart.ObjectName == "obj_custom_gimmick" && options.SongRoot != null)
            {
                string? info = SongResources.Existing(options.SongRoot, "info.json", "song.json");
                if (info != null)
                {
                    try
                    {
                        using var song = JsonDocument.Parse(File.ReadAllText(info));
                        var j = song.RootElement;
                        string? name = j.TryGetProperty("name", out var n) && n.ValueKind == JsonValueKind.String ? n.GetString() : null;
                        if (options.Difficulty.Equals("ENCORE", StringComparison.OrdinalIgnoreCase)
                            && j.TryGetProperty("enc_data", out var enc) && enc.ValueKind == JsonValueKind.Object
                            && enc.TryGetProperty("name", out n) && n.ValueKind == JsonValueKind.String)
                            name = n.GetString();
                        if (name != null)
                        {
                            selected = RoomAssociations.PresetFor(name, options.AssetsRoot.Length > 0 ? options.AssetsRoot : null);
                            if (!RoomAssociations.IsUnassociated(name, options.AssetsRoot.Length > 0 ? options.AssetsRoot : null))
                                result.RoomAssociation = "start_song: " + name;
                        }
                    }
                    catch (Exception ex) when (ex is IOException or JsonException or InvalidOperationException)
                    {
                        chart.Diagnostics.Add(new("fx", 0, "Room association metadata unavailable: " + ex.Message));
                    }
                }
            }

            if (selected != null)
            {
                result.Source = "bundled";
                string roomName = selected == "gameplay" ? "scene_gameplay" : "scene_gameplay_" + selected;
                if (!string.IsNullOrEmpty(options.AssetsRoot))
                {
                    result.Path = System.IO.Path.Combine(options.AssetsRoot, "RoomFX", roomName + ".fx.json");
                    string runtime = System.IO.Path.Combine(options.GimmickExtrasRoot ?? System.IO.Path.Combine(options.AssetsRoot, "GimmickExtras"),
                        "scene_gameplay.runtime.fx.json");
                    if (selected == "gameplay" && File.Exists(runtime)) result.Path = runtime;
                }
                else
                {
                    result.Room = roomName;
                }
                // A manifest that explicitly requests gameplay is a room selection, not a guess.
                result.AutoFallback = preset == "auto" && selected == "gameplay" && chart.ObjectName != "obj_base_gimmick"
                    && options.Native?.Data?.RoomPreset == null && options.Native?.ModsSuppressed != true
                    && result.RoomAssociation == null;
                if (result.AutoFallback)
                    chart.Diagnostics.Add(new("fx", 0,
                        "No gameplay room association was provided for this object. AUTO uses scene_gameplay; choose ROOM FX to match the actual game room. Custom jacket mode does not identify a room."));
            }
        }

        Lazy<IReadOnlyDictionary<string, RoomFile>> builtInLazy;
        lock (BuiltInGate) builtInLazy = registeredRooms;
        IReadOnlyDictionary<string, RoomFile> builtIns = builtInLazy.Value;

        if (result.Path != null && File.Exists(result.Path))
        {
            try
            {
                if (ResourceLimits.Exceeds(new FileInfo(result.Path).Length, ResourceLimits.ManifestBytes, options.Unlimited))
                    throw new InvalidDataException("FX profile exceeds 1 MiB.");
                using var doc = JsonDocument.Parse(File.ReadAllText(result.Path));
                if (doc.RootElement.TryGetProperty("room", out var room)) result.Room = room.GetString();
                var layers = doc.RootElement.GetProperty("layers");
                if (layers.GetArrayLength() > 64) throw new InvalidDataException("At most 64 FX layers are allowed.");
                foreach (var entry in layers.EnumerateArray())
                {
                    var layer = KenomaJson.Deserialize<Layer>(entry) ?? throw new InvalidDataException("Empty FX layer.");
                    AddLayer(layer, result.Path);
                }
            }
            catch (Exception ex) when (ResourcePaths.IsResourceError(ex))
            {
                chart.Diagnostics.Add(new(result.Path, 0, "FX profile unavailable: " + ex.Message, true));
            }
        }
        else
        {
            string lookup = result.Room ?? (selected == null ? "" : selected == "gameplay" ? "scene_gameplay" : "scene_gameplay_" + selected);
            if (lookup.Length > 0 && builtIns.TryGetValue(lookup, out var roomFile))
            {
                result.Room = roomFile.Room;
                foreach (var layer in roomFile.Layers)
                    AddLayer(new Layer
                    {
                        Name = layer.Name, Filter = layer.Filter, Depth = layer.Depth, Visible = layer.Visible,
                        Enabled = layer.Enabled, Parameters = new(layer.Parameters), TexturePath = layer.TexturePath,
                        VisibilityMod = layer.VisibilityMod, ParameterMods = new(layer.ParameterMods)
                    }, "catalog://" + lookup);
            }
            else if (result.Path != null)
            {
                chart.Diagnostics.Add(new(result.Path, 0, "FX profile unavailable: file not found.", true));
            }
        }

        void AddLayer(Layer layer, string origin)
        {
            try
            {
                if (layer.Parameters == null) throw new InvalidDataException("Missing FX parameters object.");
                if (layer.ParameterMods == null || layer.ParameterMods.Count > 32
                    || layer.ParameterMods.Any(p => string.IsNullOrWhiteSpace(p.Key) || string.IsNullOrWhiteSpace(p.Value)))
                    throw new InvalidDataException("Invalid FX parameter bindings.");
                if (layer.Name is not ("FX_edge" or "FX_film" or "FX_chroma" or "FX_contrast" or "FX_red" or "FX_hue"
                        or "FX_underwater" or "FX_posterize" or "FX_zoom" or "LBG" or "FX_glow" or "glow" or "Effect_1")
                    && options.Native?.Data?.Sequence?.BackgroundLayers.Values.Contains(layer.Name) != true && layer.Depth >= 0)
                    return;
                if (layer.Name is "FX_glow" or "glow" && layer.Filter != "_effect_glow")
                    throw new InvalidDataException("Glow layer requires the original _effect_glow filter.");
                if (layer.Name == "Effect_1" && layer.Depth >= 0 && layer.Filter != "_filter_contrast")
                    throw new InvalidDataException("Background Effect_1 requires its contrast filter.");
                if (layer.Name == "FX_underwater" && layer.Filter != "_filter_underwater")
                    throw new InvalidDataException("FX_underwater requires its source underwater filter.");
                if (layer.Name == "FX_posterize" && layer.Filter != "_filter_posterise")
                    throw new InvalidDataException("FX_posterize requires its source posterise filter.");
                if (result.Layers.Any(l => l.Name == layer.Name))
                    throw new InvalidDataException("Duplicate FX layer: " + layer.Name);
                if (layer.Name == "FX_chroma" && layer.Filter is not ("_filter_heathaze" or "_filter_underwater")
                    || layer.Name == "FX_contrast" && layer.Filter != "_filter_colourise"
                    || layer.Name == "FX_red" && layer.Filter is not ("_filter_colourise" or "_filter_colour_balance")
                    || layer.Name == "FX_hue" && layer.Filter != "_filter_hue")
                    throw new InvalidDataException("No matching source parameter binding for " + layer.Name + " / " + layer.Filter);
                if (layer.Name == "FX_film" && layer.Filter != "_filter_old_film")
                    throw new InvalidDataException("FX_film requires the source old-film filter.");
                if (layer.Name == "FX_edge" && layer.Filter != "_filter_edgedetect")
                    throw new InvalidDataException("FX_edge requires the source edge-detection filter.");

                ValidateFilterParameters(layer, origin, options);
                if (layer.Name == "LBG" && layer.Filter != "_filter_heathaze")
                    throw new InvalidDataException("Custom LBG requires the source _filter_heathaze effect.");
                result.Layers.Add(layer);
            }
            catch (Exception ex) when (ResourcePaths.IsResourceError(ex))
            {
                chart.Diagnostics.Add(new(origin, 0, "FX layer unavailable: " + ex.Message, true));
            }
        }

        if (chart.ObjectName == "obj_custom_gimmick" && options.EnableDistortBg && result.Find("LBG") == null && !string.IsNullOrEmpty(options.AssetsRoot))
        {
            string definitions = System.IO.Path.Combine(options.GimmickExtrasRoot ?? System.IO.Path.Combine(options.AssetsRoot, "GimmickExtras"),
                "filter-definitions.json");
            if (File.Exists(definitions))
            {
                try
                {
                    if (ResourceLimits.Exceeds(new FileInfo(definitions).Length, ResourceLimits.ManifestBytes, options.Unlimited))
                        throw new InvalidDataException("FX definitions exceed 1 MiB.");
                    using var strings = JsonDocument.Parse(File.ReadAllText(definitions));
                    if (strings.RootElement.ValueKind != JsonValueKind.Array || strings.RootElement.GetArrayLength() > 256)
                        throw new InvalidDataException("Invalid FX definition list.");
                    foreach (var value in strings.RootElement.EnumerateArray())
                    {
                        string? raw = value.ValueKind == JsonValueKind.String ? value.GetString() : null;
                        if (raw == null || !raw.TrimStart().StartsWith('{')) continue;
                        using var definition = JsonDocument.Parse(raw);
                        var d = definition.RootElement;
                        if (!d.TryGetProperty("name", out var name) || name.GetString() != "_filter_heathaze") continue;
                        var parameters = new Dictionary<string, JsonElement>();
                        foreach (var param in d.GetProperty("parameters").EnumerateArray())
                        {
                            string key = param.GetProperty("name").GetString()!;
                            if (param.TryGetProperty("defaults", out var v) || param.TryGetProperty("default", out v))
                                parameters.Add(key, v.Clone());
                        }
                        AddLayer(new Layer
                        {
                            Name = "LBG",
                            Filter = "_filter_heathaze",
                            Depth = JacketAssets.BeforeParticleGlow(chart.ObjectName, options.JacketGlow) ? 700 : 490,
                            Parameters = parameters
                        }, definitions);
                        if (result.Find("LBG") != null) result.DynamicDefinitions = definitions;
                        break;
                    }
                }
                catch (Exception ex) when (ResourcePaths.IsResourceError(ex))
                {
                    chart.Diagnostics.Add(new(definitions, 0, "Dynamic FX defaults unavailable: " + ex.Message, true));
                }
            }
        }

        bool customGameplay = chart.ObjectName == "obj_custom_gimmick" && selected == "gameplay" && result.Source == "bundled";
        if (customGameplay)
        {
            result.HasOpaqueGameplayBackground = true;
            var ordered = ComposeCustomGameplay(result.Layers, options.EnableNonBaseFx);
            result.Layers.Clear();
            result.Layers.AddRange(ordered);
        }
        foreach (var group in chart.Mods.Where(e => ModLayers.ContainsKey(e.Name)).GroupBy(e => ModLayers[e.Name]))
        {
            bool active = group.Any(e => e.To != ModDefaults.Default(e.Name, e.Proxy) || e.Duration > 0 && e.From != ModDefaults.Default(e.Name, e.Proxy));
            if (active && result.Find(group.Key) == null)
                chart.Diagnostics.Add(new("fx", 0,
                    $"{group.Key}: renderer requires original room FX settings in gimmick-fx.json (or attach a .fx.json). No substitute filter is applied."));
        }
        if (result.DynamicDefinitions == null && chart.Mods.Any(e => e.Name == "BG_ditortAmount" && e.To != 0)
            && !chart.Mods.Any(e => e.Name == "BG_ditortScale" && (e.To != 0 || e.Duration > 0 && e.From != 0 && e.From != 573613)))
            chart.Diagnostics.Add(new("fx", 0, "An explicit heat-haze profile skips zero BG_ditortScale to avoid division by zero."));
        if (chart.ObjectName == "obj_custom_gimmick" && chart.Mods.Any(e =>
                (e.Name == "fx_red" && result.Find("FX_red") == null || e.Name is "fx_hue_hue" or "fx_hue_saturation" && result.Find("FX_hue") == null)
                && e.To != ModDefaults.Default(e.Name, e.Proxy)))
            chart.Diagnostics.Add(new("fx", 0, result.Source == "none" || result.AutoFallback
                ? "No verified red/hue layer for this custom object. Preview uses source colourise/hue formulas with fallback ordering; select the actual room to determine these layers."
                : "Selected room has no red/hue layer. The missing layer is not rendered; choose a different room only if it matches the game."));
        if (result.Find("FX_chroma") is { Visible: false } && chart.Mods.Any(e => e.Name == "fx_chroma_distort" && e.To != 0))
            chart.Diagnostics.Add(new("fx", 0,
                "FX_chroma is hidden in the selected original room. Its values are evaluated but the layer stays hidden; no visibility override is invented."));

        if (!customGameplay) result.Layers.Sort((a, b) => b.Depth.CompareTo(a.Depth));
        return result;
    }

    static void ValidateFilterParameters(Layer layer, string origin, LoadOptions options)
    {
        static string ResolveFile(string sampler, string origin, LoadOptions options, string missingLabel)
        {
            if (options.ResolveSampler?.Invoke(sampler) is { } hostResolved) return hostResolved;
            string? originDir = System.IO.Path.GetDirectoryName(origin);
            if (!origin.StartsWith("catalog://", StringComparison.Ordinal) && originDir != null)
            {
                string local = System.IO.Path.GetFullPath(sampler, originDir);
                if (File.Exists(local)) return local;
            }
            if (!string.IsNullOrEmpty(options.AssetsRoot))
            {
                string bundled = System.IO.Path.Combine(options.AssetsRoot, "GameFX", sampler + ".png");
                if (File.Exists(bundled)) return bundled;
            }
            throw new FileNotFoundException(missingLabel + sampler);
        }

        void CheckTexture(string sampler, string missingLabel, string exceedLabel, int maxDim = 65536)
        {
            string resolved = ResolveFile(sampler, origin, options, missingLabel);
            layer.TexturePath = resolved;
            if (!File.Exists(resolved) || options.ReadImageSize == null) return;
            if (ResourceLimits.Exceeds(new FileInfo(resolved).Length, 64L * 1024 * 1024, options.Unlimited))
                throw new InvalidDataException(exceedLabel);
            using var stream = File.OpenRead(resolved);
            var info = options.ReadImageSize(stream) ?? throw new InvalidDataException("Invalid FX texture: " + sampler);
            if (info.Width < 1 || info.Height < 1
                || ResourceLimits.Exceeds(info.Width, maxDim, options.Unlimited)
                || ResourceLimits.Exceeds(info.Height, maxDim, options.Unlimited)
                || ResourceLimits.Exceeds(checked((long)info.Width * info.Height * 4), 64L * 1024 * 1024, options.Unlimited))
                throw new InvalidDataException("FX texture decoded size exceeds limit.");
        }

        switch (layer.Filter)
        {
            case "_filter_edgedetect":
                if (layer.Number("g_Threshold") is < 0 or > 1) throw new InvalidDataException("Edge threshold must be 0..1.");
                break;
            case "_filter_old_film":
                foreach (string name in FilmParameters) layer.Number(name);
                if (layer.Number("g_OldFilmBarScale") <= 0 || layer.Number("g_OldFilmRingScale") <= 0)
                    throw new InvalidDataException("Film bar/ring scales must be positive.");
                CheckTexture(layer.Parameters["g_OldFilmTexture"].GetString() ?? throw new InvalidDataException("Missing film texture."),
                    "Missing film texture: ", "Film texture exceeds 64 MiB.");
                break;
            case "_filter_heathaze" or "_filter_underwater":
                foreach (string n in new[] { "g_Distort1Speed", "g_Distort2Speed", "g_Distort1Amount", "g_Distort2Amount", "g_ChromaSpreadAmount", "g_CamOffsetScale" })
                    layer.Number(n);
                foreach (string n in new[] { "g_Distort1Scale", "g_Distort2Scale" })
                    if (layer.Vector(n, 2).Any(x => x <= 0)) throw new InvalidDataException("FX noise scale must be positive.");
                if (layer.Filter == "_filter_underwater")
                    foreach (string n in new[] { "g_GlintCol", "g_TintCol", "g_AddCol" }) layer.Vector(n, 4);
                CheckTexture(layer.Parameters["g_DistortTexture"].GetString() ?? throw new InvalidDataException("Missing noise sampler."),
                    "Missing FX noise texture: ", "FX texture exceeds 64 MiB.", 16384);
                break;
            case "_filter_colourise":
                layer.Vector("g_TintCol", 4);
                layer.Number("g_Intensity");
                break;
            case "_filter_hue":
                layer.Number("g_HueShift");
                layer.Number("g_HueSaturation");
                break;
            case "_filter_twirl_distort":
                layer.Number("g_DistortAngle");
                layer.Vector("g_DistortOffset", 2);
                if (layer.Number("g_DistortRadius") <= 0) throw new InvalidDataException("Twirl radius must be positive.");
                break;
            case "_filter_zoom_blur":
                layer.Vector("g_ZoomBlurCenter", 2);
                layer.Number("g_ZoomBlurIntensity");
                if (layer.Number("g_ZoomBlurFocusRadius") <= 0) throw new InvalidDataException("Zoom focus radius must be positive.");
                {
                    string sampler = layer.Parameters["g_ZoomBlurTexture"].GetString() ?? throw new InvalidDataException("Missing zoom texture.");
                    if (options.ResolveSampler?.Invoke(sampler) is { } hostZoom)
                        layer.TexturePath = hostZoom;
                    else
                    {
                        try { layer.TexturePath = ResourcePaths.ContainedFile(System.IO.Path.GetDirectoryName(origin)!, sampler); }
                        catch (FileNotFoundException)
                        {
                            layer.TexturePath = ResourcePaths.ContainedFile(System.IO.Path.Combine(options.AssetsRoot, "GameFX"), sampler + ".png");
                        }
                        if (options.ReadImageSize != null) new ImageResourceBudget(options.ReadImageSize, options.Unlimited).Check(layer.TexturePath);
                    }
                }
                break;
            case "_filter_colour_balance":
                foreach (string n in new[] { "g_ColourBalanceShadows", "g_ColourBalanceMidtones", "g_ColourBalanceHighlights" })
                    layer.Vector(n, 3);
                break;
            case "_filter_contrast":
                layer.Number("g_ContrastIntensity");
                layer.Number("g_ContrastBrightness");
                break;
            case "_filter_posterise":
                if (layer.Number("g_ColourLevels") <= 0) throw new InvalidDataException("Posterise colour levels must be positive.");
                break;
            case "_effect_glow":
                foreach (string n in new[] { "g_GlowRadius", "g_GlowQuality", "g_GlowIntensity", "g_GlowGamma", "g_GlowAlpha" })
                    layer.Number(n);
                double quality = layer.Number("g_GlowQuality");
                if (quality < 1 || quality > 16 || quality != Math.Floor(quality) || layer.Number("g_GlowRadius") < 0)
                    throw new InvalidDataException("Glow requires 1..16 passes and a non-negative radius.");
                break;
            default:
                throw new InvalidDataException("FX filter has no source renderer: " + layer.Filter);
        }
    }
}
