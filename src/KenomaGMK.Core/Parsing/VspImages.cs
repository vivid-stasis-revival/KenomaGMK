// 解析 VSP 图片条目，将命名属性轨道转换为帧号、姿态和颜色。

using System.Globalization;


namespace KenomaGMK.Core;

/// <summary>
/// VSP 图层和图像声明。图片资源和 mod 轨道分开加载；层优先级保留作者值，不强制所有图片进入同一轨道。
/// </summary>
// Custom Gimmicks v1.14.1：.vsp 图像声明 + 具名 .vsm 轨道。
public sealed class VspImages
{
    /// <summary>图片文件及解码前取得的源尺寸。</summary>
    /// <param name="Path">图片文件路径。</param>
    /// <param name="Width">图像像素宽度。</param>
    /// <param name="Height">图像像素高度。</param>
    public record Asset(string Path, int Width, int Height);
    /// <summary>VSP 中关联图片资源的图层条目。</summary>
    /// <param name="Id">VSM 属性轨道引用的图片 ID。</param>
    /// <param name="Layer">所属 VSP 图层名。</param>
    /// <param name="LayerPriority">所在图层的优先级。</param>
    /// <param name="Priority">条目在层内的优先级。</param>
    /// <param name="Order">源声明顺序。</param>
    /// <param name="Asset">关联的图片资源。</param>
    /// <param name="Frames">源图包含的帧数。</param>
    /// <param name="Width">单帧绘制宽度。</param>
    /// <param name="Height">单帧绘制高度。</param>
    /// <param name="Lane">条目所属的轨道。</param>
    public record Item(string Id, string Layer, double LayerPriority, double Priority, int Order, Asset Asset, int Frames, double Width,
        double Height, int Lane)
    {
        public LayerOptions Options { get; init; }
        public double DrawPriority => Options.Mask ? Math.Clamp(LayerPriority, 0, 97) - 799 : LayerPriority;
    }

    public readonly record struct LayerOptions(string? Stage, string? Blend, string? Source, string? Destination)
    {
        public bool Mask => Stage is "mask" or "bg";
        internal static LayerOptions Parse(string[] args)
        {
            string? At(int index) => index < args.Length ? args[index].ToLowerInvariant() : null;
            return new(At(2), At(3), At(4), At(5));
        }
    }
    /// <summary>当前图片配置的来源路径。</summary>
    public string Path { get; internal init; } = "";
    /// <summary>供按图层顺序绘制的图片条目。</summary>
    public List<Item> Items { get; } = [];
    /// <summary>以键索引的图片资源与尺寸。</summary>
    public Dictionary<string, Asset> Files { get; } = new(StringComparer.Ordinal);
    static readonly HashSet<string> Kinds = new("imgx imgy imgxb imgyb imgxtime imgytime imgrot imgscalex imgscaley imgscaleytime imgskewx imgskewy imgcolrgb imgalp imgidx".Split(' '));
    /// <summary>将图片属性轨道名拆分为属性种类与图片 ID。</summary>
    /// <param name="name">完整属性名。</param>
    /// <param name="kind">输出解析到的图片属性类型。</param>
    /// <param name="id">输出图片 ID。</param>
    /// <returns>名称符合图片属性约定时为 true。</returns>
    public static bool TryMod(string name, out string kind, out string id)
    {
        int split = name.IndexOf('_');
        kind = split < 0 ? name : name[..split];
        id = split < 0 ? "" : name[(split + 1)..];
        return id.Length > 0 && Kinds.Contains(kind);
    }

    /// <summary>未声明轨道时的原版默认值；160/90 是 320×180 逻辑空间的中心，573613 是原版表示该项未设置的哨兵值。</summary>
    /// <param name="kind">图片属性键。</param>
    /// <returns>该属性在首次写入前的值。</returns>
    public static double Default(string kind) => kind switch
    {
        "imgx" => 160,
        "imgy" => 90,
        "imgxtime" or "imgytime" or "imgscaleytime" => 573613,
        "imgscalex" or "imgscaley" or "imgalp" => 1,
        "imgcolrgb" => 16777215,
        _ => 0
    };
    /// <summary>解析 VSP 并依据宿主提供的图像尺寸校验横向帧带；资源读取和解码归宿主。</summary>
    /// <param name="path">来源标识，用于诊断。</param>
    /// <param name="root">宿主选定的绝对图片根目录。</param>
    /// <param name="lines">按源顺序提供的文本行，末尾换行可省略。</param>
    /// <param name="chart">接收源行诊断和成功注册的图片 ID。</param>
    /// <param name="readSize">按已解析的绝对路径返回源图像像素尺寸，失败可抛出 IOException。</param>
    /// <param name="maxItems">最大成功注册数量。</param>
    /// <param name="maxDimension">允许的源图最大宽或高，单位为像素。</param>
    /// <param name="maxDecodedBytes">每张图像按四通道估算的最大解码字节数。</param>
    public static VspImages Read(string path, string root, IEnumerable<string> lines, Chart chart,
        Func<string, (int Width, int Height)> readSize, int maxItems = 4096,
        int maxDimension = 16384, long maxDecodedBytes = 64L * 1024 * 1024)
    {
        var result = new VspImages { Path = path };
        var layers = new Dictionary<string, (double Priority, LayerOptions Options)>(StringComparer.Ordinal);
        string section = "", layer = "";
        int line = 0;
        double Number(string s)
        {
            if (!double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out var n) || !double.IsFinite(n))
            {
                throw new InvalidDataException("Invalid number: " + s);
            }
            return n;
        }
        try
        {
            foreach (var raw in lines)
            {
                line++;
                var text = raw.Trim();
                if (text.Length == 0 || text.StartsWith("//"))
                {
                    continue;
                }
                try
                {
                    if (text.StartsWith('#'))
                    {
                        section = text[1..];
                        continue;
                    }
                    var args = text.Split(',').Select(x => x.Trim()).ToArray();
                    if (section == "Layer")
                    {
                        if (args.Length < 2 || args[0].Length == 0)
                        {
                            throw new InvalidDataException("Layer needs name,priority.");
                        }
                        if (!layers.TryAdd(args[0], (Math.Clamp(Number(args[1]), -15999, 15999), LayerOptions.Parse(args))))
                        {
                            throw new InvalidDataException("Duplicate layer: " + args[0]);
                        }
                    }
                    else if (section == "Image")
                    {
                        if (text.EndsWith(':'))
                        {
                            layer = text[..^1].Trim();
                            continue;
                        }
                        if (!layers.TryGetValue(layer, out var layerPriority))
                        {
                            throw new InvalidDataException("Undeclared layer: " + layer);
                        }
                        if (args.Length < 4 || args[0] is not ("static" or "animated"))
                        {
                            throw new InvalidDataException("Expected static/animated image declaration.");
                        }
                        bool animated = args[0] == "animated";
                        int optional = animated ? 5 : 4;
                        if (args.Length < optional || args.Length > optional + 3)
                        {
                            throw new InvalidDataException("Wrong image column count.");
                        }
                        if (result.Items.Count >= maxItems)
                        {
                            throw new InvalidDataException("Image declaration limit is " + maxItems + ".");
                        }
                        string id = args[1];
                        if (id.Length == 0 || chart.ImageNames.Contains(id))
                        {
                            throw new InvalidDataException("Empty or duplicate image ID: " + id);
                        }
                        var frameNumber = animated ? Number(args[4]) : 1;
                        if (frameNumber != Math.Truncate(frameNumber) || frameNumber is < 1 or > 8192)
                        {
                            throw new InvalidDataException("Invalid frame count.");
                        }
                        int frames = (int)frameNumber;
                        double priority = Number(args[3]);
                        string assetPath = System.IO.Path.GetFullPath(args[2].Replace('\\', System.IO.Path.DirectorySeparatorChar), root);
                        if (!result.Files.TryGetValue(assetPath, out var asset))
                        {
                            var info = readSize(assetPath);
                            if (info.Width < 1 || info.Height < 1 || info.Width > maxDimension || info.Height > maxDimension ||
                                checked((long)info.Width * info.Height * 4) > maxDecodedBytes)
                                throw new InvalidDataException("Image dimensions or per-image 64 MiB decoded limit exceeded: " + assetPath);
                            asset = new(assetPath, info.Width, info.Height);
                            result.Files.Add(assetPath, asset);
                        }
                        if (asset.Width % frames != 0)
                        {
                            throw new InvalidDataException("Strip width must divide evenly by frame count: " + id);
                        }
                        double width = args.Length > optional ? Number(args[optional]) : -1,
                            height = args.Length > optional + 1 ? Number(args[optional + 1]) : -1;
                        if (width == -1)
                        {
                            width = asset.Width / frames;
                        }
                        if (height == -1)
                        {
                            height = asset.Height;
                        }
                        if (width <= 0 || height <= 0 || width > 100000 || height > 100000)
                        {
                            throw new InvalidDataException("Invalid initial image size: " + id);
                        }
                        double lane = args.Length > optional + 2 ? Math.Round(Number(args[optional + 2]), MidpointRounding.AwayFromZero) : 0;
                        if (lane is < 0 or > 6)
                        {
                            throw new InvalidDataException("Lane must be 0..6.");
                        }
                        result.Items.Add(new(id, layer, layerPriority.Priority, priority, line, asset, frames, width, height, (int)lane) { Options = layerPriority.Options });
                        chart.ImageNames.Add(id);
                    }
                    else
                    {
                        throw new InvalidDataException("Expected #Layer or #Image section.");
                    }
                }
                catch (Exception ex) when (ex is IOException or InvalidDataException or ArgumentException or InvalidOperationException or UnauthorizedAccessException)
                {
                    chart.Diagnostics.Add(new(result.Path, line, ex.Message, true));
                }
            }
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException)
        {
            chart.Diagnostics.Add(new(result.Path, line, ex.Message, true));
        }
        var order = layers.Keys.Select((name, i) => (name, i)).ToDictionary(x => x.name, x => x.i);
        var sorted = result.Items.OrderBy(x => x.DrawPriority).ThenBy(x => order[x.Layer]).ThenBy(x => x.Priority).ThenBy(x => x.Order).ToArray();
        result.Items.Clear();
        result.Items.AddRange(sorted);
        return result;
    }
}
