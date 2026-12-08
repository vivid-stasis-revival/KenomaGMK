using System.Reflection;
using System.Text.RegularExpressions;
using KenomaGMK.Core;

namespace KenomaGMK.Runtime.Definitions;

/// <summary>对象定义的内容和相对资源根目录。</summary>
public sealed record GimmickDefinitionSource(string Location, string ResourceRoot, string Json, string Origin);

/// <summary>宿主可注册的内置对象清单条目（内嵌 manifest 集合或编译期 JSON 目录）。</summary>
public sealed record BuiltInGimmickEntry(string Name, string Json, GimmickDefinition Data);

/// <summary>按显式路径 → 曲包 → 外置共享目录 → 宿主注册内置定义 的顺序解析对象配置。</summary>
public static partial class GimmickCatalog
{
    static readonly object BuiltInGate = new();
    static Lazy<IReadOnlyList<BuiltInGimmickEntry>> registeredBuiltIns = new(() => []);

    [GeneratedRegex(@"^[A-Za-z0-9_]+$", RegexOptions.CultureInvariant)]
    private static partial Regex SafeObjectNameRegex();

    /// <summary>惰性注册宿主内置对象提供器；在首次查询 BuiltIns/Resolve/ReadExtraMods 时加载。</summary>
    public static void RegisterBuiltInProvider(Func<IReadOnlyList<BuiltInGimmickEntry>> provider)
    {
        var lazy = new Lazy<IReadOnlyList<BuiltInGimmickEntry>>(provider, LazyThreadSafetyMode.ExecutionAndPublication);
        lock (BuiltInGate) registeredBuiltIns = lazy;
    }

    /// <summary>从宿主嵌入 manifest 清单惰性注册内置定义（由宿主启动时注册）。</summary>
    public static void RegisterBuiltInManifests(Assembly assembly, string resourcePrefix, string resourceSuffix = ".manifest.json") =>
        RegisterBuiltInProvider(() =>
        {
            var list = new List<BuiltInGimmickEntry>();
            foreach (string name in assembly.GetManifestResourceNames()
                .Where(n => n.StartsWith(resourcePrefix, StringComparison.Ordinal) && n.EndsWith(resourceSuffix, StringComparison.Ordinal))
                .Order(StringComparer.Ordinal))
            {
                using Stream stream = assembly.GetManifestResourceStream(name)
                    ?? throw new InvalidDataException("Embedded definition is unavailable: " + name);
                using var reader = new StreamReader(stream);
                string json = reader.ReadToEnd();
                var data = GimmickDefinitionReader.Read(json);
                GimmickValidation.Validate(data);
                list.Add(new(name, json, data));
            }
            return list;
        });

    /// <summary>从数组 JSON 字符串（例如编译期汇总目录）惰性注册内置对象定义。</summary>
    public static void RegisterBuiltInCatalogJson(string jsonArray, string originPrefix = "catalog") =>
        RegisterBuiltInProvider(() =>
        {
            using var doc = System.Text.Json.JsonDocument.Parse(jsonArray);
            if (doc.RootElement.ValueKind != System.Text.Json.JsonValueKind.Array)
                throw new InvalidDataException("Built-in gimmick catalog must be a JSON array.");
            var list = new List<BuiltInGimmickEntry>();
            foreach (var element in doc.RootElement.EnumerateArray())
            {
                string itemJson = element.GetRawText();
                var data = GimmickDefinitionReader.Read(itemJson);
                GimmickValidation.Validate(data);
                list.Add(new(originPrefix + "/" + data.ObjectName, itemJson, data));
            }
            return list;
        });

    /// <summary>获取当前已注册的内置对象定义列表快照。</summary>
    public static IReadOnlyList<BuiltInGimmickEntry> BuiltIns
    {
        get
        {
            Lazy<IReadOnlyList<BuiltInGimmickEntry>> lazy;
            lock (BuiltInGate) lazy = registeredBuiltIns;
            return lazy.Value;
        }
    }

    /// <summary>解析匹配的对象定义来源；文件存在时视为权威来源。</summary>
    public static GimmickDefinitionSource? Resolve(string objectName, string? songRoot = null, string? explicitPath = null,
        string profile = "auto", string? assetsRoot = null, bool? unlimited = null)
    {
        GimmickDefinitionSource FileSource(string path, string origin)
        {
            string full = Path.GetFullPath(path);
            return new(full, Path.GetDirectoryName(full)!, ResourcePaths.ReadText(full, ResourceLimits.ManifestBytes, unlimited), origin);
        }
        if (explicitPath != null)
        {
            if (!File.Exists(explicitPath)) throw new FileNotFoundException("Object definition is missing.", explicitPath);
            return FileSource(explicitPath, "explicit");
        }
        if (songRoot != null && File.Exists(Path.Combine(songRoot, "gimmick-object.json")))
            return FileSource(ResourcePaths.ContainedFile(songRoot, "gimmick-object.json"), "song");

        string shared = assetsRoot != null ? Path.Combine(assetsRoot, "Gimmicks") : "";
        bool alias = profile is not ("auto" or "core");
        if (alias && shared.Length > 0 && Directory.Exists(shared))
        {
            foreach (string path in Directory.EnumerateDirectories(shared).Select(directory => Path.Combine(directory, "manifest.json"))
                .Where(File.Exists).Order(StringComparer.Ordinal))
            {
                try
                {
                    var candidate = FileSource(ResourcePaths.ContainedFile(shared,
                        Path.GetRelativePath(shared, path).Replace(Path.DirectorySeparatorChar, '/')), "shared");
                    var data = KenomaJson.Deserialize<GimmickDefinition>(candidate.Json);
                    if (data?.ProfileAliases?.Contains(profile, StringComparer.OrdinalIgnoreCase) == true)
                        return candidate;
                }
                catch (Exception ex) when (ResourcePaths.IsResourceError(ex))
                {
                    continue;
                }
            }
        }
        if (!alias)
        {
            if (!SafeObjectNameRegex().IsMatch(objectName)) return null;
            if (shared.Length > 0 && File.Exists(Path.Combine(shared, objectName, "manifest.json")))
                return FileSource(ResourcePaths.ContainedFile(shared, objectName + "/manifest.json"), "shared");
        }
        if (!alias && objectName is "obj_base_gimmick" or "obj_custom_gimmick") return null;
        var builtIns = BuiltIns;
        foreach (var item in builtIns)
        {
            if (alias ? item.Data.ProfileAliases.Contains(profile, StringComparer.OrdinalIgnoreCase) : item.Data.ObjectName == objectName)
                return new("embedded://" + item.Name, shared.Length > 0 ? Path.Combine(shared, item.Data.ObjectName) : "", item.Json, "embedded");
        }
        if (alias) throw new InvalidDataException("Unknown object profile alias: " + profile);
        return null;
    }

    /// <summary>按公共顺序读取 VSB 对象扩展 ID 表（id >= 129）。</summary>
    public static string[] ReadExtraMods(string objectName, string? songRoot = null, string? explicitPath = null,
        string profile = "auto", string? assetsRoot = null, bool? unlimited = null)
    {
        var builtIns = BuiltIns;
        if (explicitPath == null && profile is "auto" or "core")
        {
            var table = VsbExtraMods.Resolve(objectName, songRoot,
                assetsRoot != null ? Path.Combine(assetsRoot, "Gimmicks") : "",
                name => builtIns.FirstOrDefault(x => x.Data.ObjectName == name)?.Data.ExtraMods ?? [],
                unlimited ?? ResourceLimits.Unlimited, static (json, name) =>
                {
                    var definition = GimmickDefinitionReader.Read(json);
                    return definition.ObjectName == name && definition.ExtraMods is { Length: <= 127 } ids ? ids : [];
                });
            return table is string[] values ? (string[])values.Clone() : table.ToArray();
        }
        try
        {
            var source = Resolve(objectName, songRoot, explicitPath, profile, assetsRoot, unlimited);
            if (source == null) return [];
            var definition = GimmickDefinitionReader.Read(source.Json);
            if ((profile is "auto" or "core") && definition.ObjectName != objectName
                || definition.ExtraMods == null || definition.ExtraMods.Length > 127)
                return [];
            return definition.ExtraMods;
        }
        catch (Exception ex) when (ResourcePaths.IsResourceError(ex))
        {
            return [];
        }
    }
}
