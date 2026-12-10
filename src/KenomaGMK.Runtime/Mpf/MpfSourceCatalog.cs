using KenomaGMK.Core;

namespace KenomaGMK.Runtime.Mpf;

/// <summary>播放和导出共用的 CGMK 脚本查找与加载规则，独立于编辑器工作副本的文件名。</summary>
public static class MpfSourceCatalog
{
    /// <summary>按脚本名索引的路径及目录级错误。错误发生时清空文件集。</summary>
    public sealed record Result(string? Root, string Difficulty,
        IReadOnlyDictionary<string, string> Files, IReadOnlyList<string> Errors);

    /// <summary>已通过安全上限并解析的 MPF 脚本条目。</summary>
    public sealed record LoadedScript(string Name, string Path, MpfScriptLanguage Language);

    /// <summary>公共加载结果：去重解析后的脚本字典与按源序保留的激活拍区间。</summary>
    public sealed record LoadResult(IReadOnlyDictionary<string, LoadedScript> Scripts, IReadOnlyList<MpfRange> Ranges);

    /// <summary>按已发现的 cmpf 目录结果与谱面逐帧条目统一加载、限制并缓存解析 .vsmpf 脚本。</summary>
    public static LoadResult LoadScripts(Result catalog, IEnumerable<FrameEvent> perFrame,
        Func<string, bool>? isSkipped, Action<string, string, bool> diagnostic,
        bool reportMissingScript, bool throwOnInvalidOrOversized)
    {
        string dir = Path.Combine(catalog.Root ?? "", "cmpf");
        foreach (string error in catalog.Errors) diagnostic(dir, error, true);
        var files = catalog.Files;
        var scripts = new Dictionary<string, LoadedScript>(StringComparer.Ordinal);
        var ranges = new List<MpfRange>();
        var invalid = new HashSet<string>(StringComparer.Ordinal);
        foreach (var source in perFrame)
        {
            if (isSkipped?.Invoke(source.Function) == true) continue;
            if (!files.TryGetValue(source.Function, out string? file))
            {
                if (reportMissingScript) diagnostic(dir, "Missing MPF " + source.Function, true);
                continue;
            }
            if (invalid.Contains(source.Function)) continue;
            if (!scripts.TryGetValue(source.Function, out var script))
            {
                try
                {
                    var info = new FileInfo(file);
                    if (info.Length > 1024 * 1024)
                        throw new InvalidDataException("MPF script exceeds 1 MiB safety limit: " + file);
                    var lang = MpfScriptLanguage.Parse(File.ReadAllText(file));
                    script = new(source.Function, file, lang);
                    scripts.Add(source.Function, script);
                }
                catch (Exception e) when (!throwOnInvalidOrOversized && (e is IOException or UnauthorizedAccessException or InvalidDataException or FormatException))
                {
                    invalid.Add(source.Function);
                    diagnostic(file, "Invalid MPF " + source.Function + ": " + e.Message, true);
                    continue;
                }
            }
            ranges.Add(new(source.Function, source.StartBeat, source.EndBeat));
        }
        return new(scripts, ranges);
    }

    /// <summary>在歌曲的 cmpf 目录中枚举脚本。难度优先于 GLOBAL。传入 null 上限允许读取超过 256 个文件。</summary>
    public static Result FindFiles(string? root, string difficulty, int? maxFiles = 256)
    {
        if (maxFiles < 0) throw new ArgumentOutOfRangeException(nameof(maxFiles));
        var files = new Dictionary<string, string>(StringComparer.Ordinal);
        var errors = new List<string>();
        if (root == null) return new(root, difficulty, files, errors);
        string dir = Path.Combine(root, "cmpf");
        try
        {
            // 直接枚举目录，使无访问权限的错误能向外传播；Directory.Exists 会隐藏此类错误。
            string[] candidates;
            try
            {
                var entries = Directory.EnumerateFiles(dir)
                    .Where(path => path.EndsWith(".vsmpf", StringComparison.OrdinalIgnoreCase));
                candidates = maxFiles is >= 0 and < int.MaxValue
                    ? entries.Take(maxFiles.Value + 1).ToArray() : entries.ToArray();
            }
            catch (DirectoryNotFoundException) when (!File.Exists(dir))
            {
                return new(root, difficulty, files, errors);
            }
            if (candidates.Length > maxFiles)
                throw new InvalidDataException($"cmpf contains too many MPF files ({maxFiles} maximum).");
            Array.Sort(candidates, StringComparer.Ordinal);
            foreach (int pass in new[] { 0, 1 })
                foreach (string path in candidates)
                {
                    string stem = Path.GetFileName(path)[..^6];
                    int dot = stem.IndexOf('.');
                    if (dot < 1 || dot == stem.Length - 1) continue;
                    string selector = stem[..dot], name = stem[(dot + 1)..];
                    if (pass == 0 && selector.Equals("GLOBAL", StringComparison.OrdinalIgnoreCase)) files[name] = path;
                    if (pass == 1 && selector.Equals(difficulty, StringComparison.OrdinalIgnoreCase)) files[name] = path;
                }
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException or ArgumentException)
        {
            files.Clear();
            errors.Add("Cannot discover MPF scripts in " + dir + ": " + ex.Message);
        }
        return new(root, difficulty, files, errors);
    }

    /// <summary>同时收集按难度生效及被覆盖前的 GLOBAL 脚本路径，供工程封装和独立导出使用。</summary>
    public static IEnumerable<string> FindProjectFiles(string root, string difficulty)
    {
        var specific = FindFiles(root, difficulty);
        var global = FindFiles(root, "GLOBAL");
        if (specific.Errors.Concat(global.Errors).FirstOrDefault() is { } error) throw new IOException(error);
        return specific.Files.Values.Concat(global.Files.Values).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal);
    }
}
