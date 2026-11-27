using System.Text.Json;

namespace KenomaGMK.Core;

/// <summary>按曲包、宿主共享目录和已编译协议表的顺序查找 VSB 对象的扩展 ID。</summary>
public static class VsbExtraMods
{
    /// <summary>
    /// 文件存在时优先采用它。无效表返回空集合以保留原始编号；不对表内条目排序或删除空项。
    /// 共享目录由宿主传入，可以不存在。songRoot 可以为空。
    /// </summary>
    public static IReadOnlyList<string> Resolve(string objectName, string? songRoot, string sharedDirectory,
        Func<string,IReadOnlyList<string>> embedded, bool unlimited = false,
        Func<string,string,IReadOnlyList<string>>? decode = null)
    {
        try
        {
            string? file = null;
            if (songRoot != null && File.Exists(Path.Combine(songRoot, "gimmick-object.json")))
                file = ContainedFile(songRoot, "gimmick-object.json");
            else
            {
                if (objectName.Length == 0 || objectName.Any(c => !char.IsAsciiLetterOrDigit(c) && c != '_')) return [];
                if (File.Exists(Path.Combine(sharedDirectory, objectName, "manifest.json")))
                    file = ContainedFile(sharedDirectory, objectName + "/manifest.json");
            }
            if (file == null) return objectName is "obj_base_gimmick" or "obj_custom_gimmick" ? [] : embedded(objectName);
            long length = new FileInfo(file).Length;
            if (length == 0 || !unlimited && length > 1024L * 1024) return [];
            string text = File.ReadAllText(file);
            if (decode != null) return decode(text, objectName);
            using var json = JsonDocument.Parse(text);
            var root = json.RootElement;
            if (Property(root, "objectName").GetString() != objectName) return [];
            var legacy = Property(root, "perFrameFunctions");
            if (legacy.ValueKind != JsonValueKind.Undefined && (legacy.ValueKind != JsonValueKind.Array ||
                legacy.GetArrayLength() > 32 || legacy.EnumerateArray().Any(x => x.ValueKind != JsonValueKind.String || string.IsNullOrWhiteSpace(x.GetString())))) return [];
            var entries = Property(root, "extraMods");
            if (entries.ValueKind != JsonValueKind.Array || entries.GetArrayLength() > 127) return [];
            return entries.EnumerateArray().Select(x => x.GetString()!).ToArray();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or InvalidDataException
            or ArgumentException or InvalidOperationException or KeyNotFoundException or FormatException or OverflowException)
        {
            return [];
        }
    }

    static JsonElement Property(JsonElement obj, string name)
    {
        JsonElement value = default;
        foreach (var property in obj.EnumerateObject())
            if (property.Name.Equals(name, StringComparison.OrdinalIgnoreCase)) value = property.Value;
        return value;
    }

    /// <summary>
    /// 把 relative 逐段拼到 root 上并跟随符号链接，任何一段解析后离开 root 都报错。
    /// 先拒绝绝对路径、反斜杠、盘符以及 "." / ".." / 空段；返回解析后的真实文件路径。
    /// 缺文件抛 FileNotFoundException（调用方可据此试下一个候选），越界抛 InvalidDataException（不可当作缺失处理）。
    /// </summary>
    /// <param name="root">允许访问的根目录。</param>
    /// <param name="relative">资源的相对路径。</param>
    /// <returns>通过边界检查的完整路径。</returns>
    /// <exception cref="InvalidDataException">路径不符合相对资源约定，或符号链接逃出根目录。</exception>
    /// <exception cref="FileNotFoundException">所需资源不存在。</exception>
    public static string ContainedFile(string root, string relative)
    {
        if (string.IsNullOrWhiteSpace(relative) || Path.IsPathRooted(relative) || relative.Contains('\\') || relative.Contains(':')
            || relative.Split('/').Any(part => part is ".." or "." or ""))
        {
            throw new InvalidDataException("Expected a relative resource path: " + relative);
        }
        var directory = new DirectoryInfo(root);
        string canonicalRoot = directory.ResolveLinkTarget(true)?.FullName ?? directory.FullName;
        string current = canonicalRoot;
        string[] pieces = relative.Split('/');
        for (int index = 0; index < pieces.Length; index++)
        {
            current = Path.Combine(current, pieces[index]);
            FileSystemInfo item = index == pieces.Length - 1 ? new FileInfo(current) : new DirectoryInfo(current);
            if (!item.Exists)
            {
                throw new FileNotFoundException("Missing resource: " + relative, current);
            }
            current = item.ResolveLinkTarget(true)?.FullName ?? item.FullName;
            string local = Path.GetRelativePath(canonicalRoot, current);
            if (Path.IsPathRooted(local) || local == ".." || local.StartsWith(".." + Path.DirectorySeparatorChar, StringComparison.Ordinal))
            {
                throw new InvalidDataException("Resource symlink escapes its declared directory: " + relative);
            }
        }
        if (!File.Exists(current))
        {
            throw new FileNotFoundException("Missing resource: " + relative, current);
        }
        return current;
    }

}
