using System.Text.Json.Nodes;

namespace KenomaGMK.Core;

/// <summary>
/// 描述歌曲包内已关联的谱面、演出、图片和配置。读取时按当前目录状态解析；
/// 不持有打开的文件和 GPU 资源。编辑器可提供内存配置或覆盖路径。
/// </summary>
public readonly record struct SongResources(string? Chart, string? Gimmick, string? Images, string? Jacket = null)
{
    /// <summary>宿主单独附加的配置文件。</summary>
    public string? WindowMotion { get; init; }
    /// <summary>宿主尚未保存的配置，优先于磁盘配置。</summary>
    public JsonObject? ConfigOverride { get; init; }
    /// <summary>显式字幕文件关联，键为字幕 ID。</summary>
    public IReadOnlyDictionary<string,string>? TextFiles { get; init; }
    /// <summary>为真时图片引用相对于 VSP 文件解析。</summary>
    public bool ImagePathsRelativeToVsp { get; init; }
    /// <summary>按谱面、演出、图片、封面路径顺序选择的资源目录。</summary>
    public string? Root => Path.GetDirectoryName(Chart ?? Gimmick ?? Images ?? Jacket);

    /// <summary>从已选定的 VSB/VSC/VSM/VSP 文件关联歌曲资源；文件名匹配按候选顺序，优先精确名称。</summary>
    public static SongResources FromFile(string path)
    {
        path = Path.GetFullPath(path);
        string ext = Path.GetExtension(path).ToLowerInvariant();
        if (ext is not (".vsb" or ".vsc" or ".vsm" or ".vsp"))
            throw new InvalidDataException("Expected a chart or gimmick file.");
        string dir = Path.GetDirectoryName(path)!, difficulty = Difficulty(path);
        return new(ext is ".vsb" or ".vsc" ? path : Existing(dir, difficulty + ".vsb", difficulty + ".vsc"),
            ext == ".vsm" ? path : Existing(dir, difficulty + ".vsm", "GLOBAL.vsm"), ext == ".vsp" ? path : null);
    }

    /// <summary>从文件名取难度标识；前导下划线形式取第一段，例如 _ENCORE_x 得到 ENCORE。</summary>
    /// <param name="file">谱面文件名。</param>
    /// <returns>从文件名解析出的难度键。</returns>
    public static string Difficulty(string file)
    {
        string name = Path.GetFileNameWithoutExtension(file);
        return name.StartsWith('_') ? name.TrimStart('_').Split('_')[0] : name;
    }

    /// <summary>按 <paramref name="names"/> 给出的顺序取第一个存在的文件；精确匹配优先，再按 Ordinal 排序后做大小写无关匹配，保证跨平台重复打开结果一致。</summary>
    /// <param name="dir">候选文件的父目录。</param>
    /// <param name="names">按优先级排列的文件名。</param>
    /// <returns>首个存在的文件路径，无匹配时为 null。</returns>
    public static string? Existing(string dir, params string[] names)
    {
        var exact = names.Select(n => Path.Combine(dir, n)).FirstOrDefault(File.Exists);
        if (exact != null)
        {
            return exact;
        }
        if (!Directory.Exists(dir))
        {
            return null;
        }
        var files = Directory.EnumerateFiles(dir).Order(StringComparer.Ordinal).ToArray();
        return names.Select(n => files.FirstOrDefault(f => Path.GetFileName(f).Equals(n,
            StringComparison.OrdinalIgnoreCase))).FirstOrDefault(f => f != null);
    }

    // 未保存的配置与显式附加配置优先于歌曲目录发现结果；独立窗口文档只覆盖自身的键。
    JsonNode? ConfigValue(string name)
    {
        var config = ConfigOverride;
        if (config == null && WindowMotion != null)
            config = JsonNode.Parse(File.ReadAllText(WindowMotion)) as JsonObject
                ?? throw new InvalidDataException("Expected a cgmk config object.");
        if (config != null && (config.ContainsKey(name) || config["format"]?.ToString() != "ExtCustomGimmick.WindowMovement"))
            return config[name];
        string? root = Root;
        if (root == null) return null;
        string? path = Existing(root, Difficulty(Chart ?? Gimmick ?? Images ?? Jacket!) + "_cgmk_config.json", "cgmk_config.json");
        return path == null ? null : (JsonNode.Parse(File.ReadAllText(path)) as JsonObject
            ?? throw new InvalidDataException("Expected a cgmk config object."))[name];
    }

    /// <summary>按编辑快照、显式配置、难度/共用配置的优先级取布尔值；缺失或类型错误时使用默认值。</summary>
    /// <param name="name">配置项键。</param>
    /// <param name="fallback">缺少该配置项时使用的回退值。</param>
    /// <returns>解析的布尔值或回退值。</returns>
    public bool Config(string name, bool fallback = true) =>
        ConfigValue(name) is JsonValue value && value.TryGetValue<bool>(out bool result) ? result : fallback;

    /// <summary>同上，取字符串项。</summary>
    /// <param name="name">配置项键。</param>
    /// <param name="fallback">缺少该配置项时使用的回退值。</param>
    /// <returns>读取的字符串或回退文本。</returns>
    public string ConfigString(string name, string fallback) =>
        ConfigValue(name) is JsonValue value && value.TryGetValue<string>(out string? result) ? result : fallback;

    /// <summary>发现并解析 VSP。图像头交给宿主解码器；借出的文件流只在该次调用内有效。</summary>
    public VspImages? LoadImages(Chart target, Func<Stream,(int Width,int Height)?> inspect,
        bool unlimited = false, string? editedText = null, string? resourceRoot = null)
    {
        string? basis = Chart ?? Gimmick ?? Images;
        if (basis == null) return null;
        string root = Path.GetDirectoryName(basis)!;
        string? file = Images;
        if (file == null)
        {
            string difficulty = Chart == null ? Difficulty(basis) : Path.GetFileNameWithoutExtension(basis);
            file = new[] { difficulty + ".vsp", "GLOBAL.vsp" }.Select(x => Path.Combine(root, x)).FirstOrDefault(File.Exists);
            if (file == null && editedText != null) file = Path.Combine(root, Path.GetFileNameWithoutExtension(basis) + ".vsp");
        }
        if (file == null) return null;
        file = Path.GetFullPath(file);
        if (Chart == null || ImagePathsRelativeToVsp) root = Path.GetDirectoryName(file)!;
        if (resourceRoot != null) root = Path.GetFullPath(resourceRoot);

        VspImages result;
        try
        {
            long bytes = editedText == null ? new FileInfo(file).Length : System.Text.Encoding.UTF8.GetByteCount(editedText);
            if (!unlimited && bytes > 16 * 1024 * 1024) throw new InvalidDataException("VSP exceeds 16 MiB.");
            IEnumerable<string> lines = editedText == null ? File.ReadLines(file) :
                editedText.Replace("\r\n", "\n").Replace('\r','\n').Split('\n');
            result = VspImages.Read(file, root, lines, target, ReadSize, unlimited ? int.MaxValue : 4096,
                unlimited ? int.MaxValue : 16384, unlimited ? long.MaxValue : 64L * 1024 * 1024);
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException)
        {
            target.Diagnostics.Add(new(file, 0, ex.Message, true));
            result = new VspImages { Path = file };
        }

        if (File.Exists(Path.Combine(root, "GLOBAL.vsv")) || File.Exists(Path.Combine(root, Path.GetFileNameWithoutExtension(basis) + ".vsv")))
            target.Diagnostics.Add(new("images", 0, "VSV scroll warps are not implemented; image time offsets use unwarped chart time."));
        return result;

        (int Width, int Height) ReadSize(string path)
        {
            if (!File.Exists(path)) throw new FileNotFoundException("Missing image: " + path);
            if (!unlimited && new FileInfo(path).Length > 64L * 1024 * 1024) throw new InvalidDataException("Image exceeds 64 MiB: " + path);
            using var stream = File.OpenRead(path);
            return inspect(stream) ?? throw new InvalidDataException("Unsupported or corrupt image: " + path);
        }
    }

    /// <summary>按旧式单文件或命名文件优先级加载字幕；供编辑器使用的完整源文本与有效 cue 一同返回。</summary>
    public List<SongTextTrack<T>> LoadTexts<T>(Chart chart, Func<double,string,T> create, bool unlimited = false,
        IReadOnlyDictionary<string,string>? edited = null, bool? enabled = null) where T : ITextCue
    {
        var result = new List<SongTextTrack<T>>();
        string? root = Root;
        if (root == null)
        {
            return result;
        }
        try
        {
            if (!(enabled ?? Config("ENABLE_TEXT")))
            {
                return result;
            }
        }
        catch (System.Text.Json.JsonException ex)
        {
            chart.Diagnostics.Add(new("config", 0, "Invalid custom configuration: " + ex.Message, true));
        }
        string difficulty = Difficulty(Chart ?? Gimmick ?? Images!);
        string legacy = Existing(root, difficulty + "_text.txt") ?? System.IO.Path.Combine(root, difficulty + "_text.txt"),
            prefix = difficulty + "_text_";
        var paths = File.Exists(legacy) ? new[]
        {
            legacy
        } : Directory.EnumerateFiles(root).Where(f => Path.GetFileName(f).StartsWith(prefix, StringComparison.OrdinalIgnoreCase)
            && Path.GetExtension(f).Equals(".txt", StringComparison.OrdinalIgnoreCase)).Order(StringComparer.Ordinal).ToArray();
        var sources = edited != null ? edited.Select(x => (Id: x.Key, Path: "editor-text:" + x.Key, Body: (string?)x.Value)) :
            TextFiles != null ? TextFiles.Select(x => (Id: x.Key, Path: x.Value, Body: (string?)null)) :
            paths.Select(path => (Id: path == legacy ? "" : System.IO.Path.GetFileNameWithoutExtension(path)[prefix.Length..], Path: path, Body: (string?)null));
        foreach (var source in sources.Take(unlimited ? int.MaxValue : 4096))
        {
            string id = source.Id, path = source.Path;
            if (source.Body == null && !File.Exists(path))
            {
                chart.Diagnostics.Add(new(path, 0, "Text file is missing.", true));
                continue;
            }
            if (!unlimited && (source.Body == null ? new FileInfo(path).Length : System.Text.Encoding.UTF8.GetByteCount(source.Body)) > 4L * 1024 * 1024)
            {
                chart.Diagnostics.Add(new(path, 0, "Text file exceeds 4 MiB.", true));
                continue;
            }
            string body = source.Body ?? File.ReadAllText(path);
            var cues = TextCues.Parse(body, path, create, chart.Diagnostics.Add);
            result.Add(new(id, path, cues, body));
            chart.TextNames.Add(id);
        }
        return result;
    }
}

/// <summary>公共字幕轨道。Cues 已稳定按拍排序，SourceText 保留文件原貌。</summary>
public sealed record SongTextTrack<T>(string Id, string Path, List<T> Cues, string SourceText) where T : ITextCue
{
    /// <summary>返回指定拍最后生效的字幕。</summary>
    public string At(double beat) => TextCues.At(Cues, beat);
}

/// <summary>供无编辑器模型的宿主使用的字幕记录。</summary>
public sealed record SongCue(double Beat, string Text) : ITextCue;
