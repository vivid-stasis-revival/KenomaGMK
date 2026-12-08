using System.Text.Json;

namespace KenomaGMK.Core;

/// <summary>从图像流读取像素宽高的宿主解码委托。</summary>
public delegate (int Width, int Height)? ImageSizeReader(Stream stream);

/// <summary>谱面与演出资源共用的标准容量、维度与条数限制策略，支持按异步作用域放开桌面无限制读取。</summary>
public static class ResourceLimits
{
    public const long ManifestBytes = 1024L * 1024;
    public const long VspBytes = 16L * 1024 * 1024;
    public const long ImageFileBytes = 32L * 1024 * 1024;
    public const long DecodedImageBytes = 128L * 1024 * 1024;
    public const long VsmBytes = 64L * 1024 * 1024;
    public const long ChartBytes = 128L * 1024 * 1024;
    public const long TextBytes = 4L * 1024 * 1024;
    public const int MaxEvents = 1_000_000;
    public const int MaxImageDimension = 4096;

    static readonly AsyncLocal<bool?> scopedUnlimited = new();

    /// <summary>宿主环境是否允许放开限制（移动端或主机平台可永久锁定为 false）。</summary>
    public static bool AllowUnlimited { get; set; } = true;

    /// <summary>宿主未在当前异步作用域显式覆盖时查询的无限制策略提供器。</summary>
    public static Func<bool>? DefaultUnlimitedProvider { get; set; }

    /// <summary>当前异步上下文是否启用了无限制大小策略。</summary>
    public static bool Unlimited => AllowUnlimited && (scopedUnlimited.Value ?? DefaultUnlimitedProvider?.Invoke() ?? false);

    /// <summary>检查当前策略下大小是否超出限制。</summary>
    public static bool Exceeds(long size, long limit, bool? unlimited = null) =>
        !(unlimited ?? Unlimited) && size > limit;

    /// <summary>无限制模式返回 int.MaxValue，否则返回指定上限。</summary>
    public static int CountLimit(int limit, bool? unlimited = null) =>
        (unlimited ?? Unlimited) ? int.MaxValue : limit;

    /// <summary>为当前异步作用域设置无限制策略，离开作用域时恢复原值。</summary>
    public static IDisposable OverrideUnlimited(bool unlimited)
    {
        bool? previous = scopedUnlimited.Value;
        scopedUnlimited.Value = unlimited;
        return new Scope(previous);
    }

    sealed class Scope(bool? previous) : IDisposable
    {
        public void Dispose() => scopedUnlimited.Value = previous;
    }
}

/// <summary>资源目录边界检查与受限文本读取公共助手。</summary>
public static class ResourcePaths
{
    /// <summary>判定异常是否属于可按组件记录并隔离的资源加载/格式错误。</summary>
    public static bool IsResourceError(Exception ex) =>
        ex is IOException or UnauthorizedAccessException or JsonException or InvalidDataException
            or ArgumentException or InvalidOperationException or KeyNotFoundException or FormatException or OverflowException;

    /// <summary>校验相对路径和符号链接不离开 <paramref name="root"/> 后返回真实文件路径。</summary>
    public static string ContainedFile(string root, string relative) =>
        VsbExtraMods.ContainedFile(root, relative);

    /// <summary>按字节上限读取非空文本文件。</summary>
    public static string ReadText(string path, long limit = ResourceLimits.ManifestBytes, bool? unlimited = null)
    {
        long length = new FileInfo(path).Length;
        if (length < 1 || ResourceLimits.Exceeds(length, limit, unlimited))
            throw new InvalidDataException($"Resource must contain 1..{limit} bytes: {path}");
        return File.ReadAllText(path);
    }
}

/// <summary>单次对象加载共用的图像解码预算器；同一路径只验证并计费一次。</summary>
public sealed class ImageResourceBudget(ImageSizeReader readImageSize, bool? unlimited = null)
{
    readonly Dictionary<string, (int Width, int Height)> checkedImages = new(StringComparer.Ordinal);
    long decodedBytes;

    /// <summary>校验证书目录中图像的字节数、宽高上限与累积解码预算。</summary>
    public (int Width, int Height) Check(string path)
    {
        if (checkedImages.TryGetValue(path, out var known)) return known;
        if (ResourceLimits.Exceeds(new FileInfo(path).Length, ResourceLimits.ImageFileBytes, unlimited))
            throw new InvalidDataException("Image exceeds 32 MiB: " + path);
        using var stream = File.OpenRead(path);
        var info = readImageSize(stream) ?? throw new InvalidDataException("Invalid image: " + path);
        if (info.Width < 1 || info.Height < 1
            || ResourceLimits.Exceeds(info.Width, ResourceLimits.MaxImageDimension, unlimited)
            || ResourceLimits.Exceeds(info.Height, ResourceLimits.MaxImageDimension, unlimited))
            throw new InvalidDataException("Image dimensions must be 1..4096: " + path);
        long bytes = checked((long)info.Width * info.Height * 4);
        if (ResourceLimits.Exceeds(checked(decodedBytes + bytes), ResourceLimits.DecodedImageBytes, unlimited))
            throw new InvalidDataException("Object images exceed the 128 MiB decoded budget.");
        decodedBytes += bytes;
        return checkedImages[path] = info;
    }
}

/// <summary>大小写无关但拒绝歧义重复键的 JSON schema 字段读取器。</summary>
public static class JsonSchemaMembers
{
    /// <summary>按名称查找字段并拒绝同名多键大小写歧义。</summary>
    public static bool TryGet(JsonElement value, string name, out JsonElement result)
    {
        result = default;
        if (value.ValueKind != JsonValueKind.Object)
            throw new InvalidDataException("Expected a JSON object while reading field " + name + ".");
        bool found = false;
        foreach (var property in value.EnumerateObject())
        {
            if (!property.Name.Equals(name, StringComparison.OrdinalIgnoreCase)) continue;
            if (found) throw new InvalidDataException("Ambiguous duplicate JSON field: " + name);
            found = true;
            result = property.Value;
        }
        return found;
    }

    /// <summary>读取必需字段，缺失或非对象时抛出 InvalidDataException。</summary>
    public static JsonElement Get(JsonElement value, string name) => TryGet(value, name, out var result)
        ? result : throw new InvalidDataException("Missing JSON field: " + name);
}

/// <summary>规范化与顺序化原版难度的公共约定，独立于 UI 文案或目录结构。</summary>
public static class SongDifficulty
{
    /// <summary>固定难度先后顺序。</summary>
    public static readonly string[] Order = ["OPENING", "MIDDLE", "FINALE", "ENCORE", "SHATTER"];

    /// <summary>统一大写并剥离 _STORY 后缀。</summary>
    public static string Normalize(string difficulty) => difficulty.ToUpperInvariant().Replace("_STORY", "");

    /// <summary>映射为原版 difficulty_display_N 槽位（BACKSTAGE 共用第 4 槽，未知归 0）。</summary>
    public static int Slot(string difficulty) => Normalize(difficulty) switch
    {
        "OPENING" => 1,
        "MIDDLE" => 2,
        "FINALE" => 3,
        "ENCORE" or "BACKSTAGE" => 4,
        "SHATTER" => 5,
        _ => 0
    };
}

/// <summary>原版教程与输入提示面板使用的四轨设备与按键/图标上下文。</summary>
public sealed record NativeInputContext(string Device = "keyboard", string[]? KeyboardLabels = null, int[]? GamepadIcons = null)
{
    /// <summary>原版 define_options 默认四轨键位。</summary>
    public static readonly string[] DefaultKeys = ["S", "D", "J", "K"];

    /// <summary>校验设备名称以及四轨按键文字或手柄图标编号范围。</summary>
    public void Validate()
    {
        if (Device is not ("keyboard" or "xbox" or "playstation") ||
            KeyboardLabels is { } keys && (keys.Length != 4 || keys.Any(s => string.IsNullOrWhiteSpace(s) || s.Length > 64)) ||
            GamepadIcons is { } icons && (icons.Length != 4 || icons.Any(i => i is < 0 or > 14)))
            throw new InvalidDataException("Native input context requires four keyboard labels or four gamepad icon indices (0..14).");
    }
}
