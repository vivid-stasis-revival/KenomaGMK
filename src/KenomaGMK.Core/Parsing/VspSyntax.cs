using System.Text.RegularExpressions;

namespace KenomaGMK.Core;

/// <summary>VSP 图片声明文档的词法解析、唯一标识生成及引用路径改写规则。</summary>
public static partial class VspSyntax
{
    [GeneratedRegex(@"[^\r\n]+", RegexOptions.CultureInvariant)]
    private static partial Regex RowRegex();

    [GeneratedRegex(@"[^A-Za-z0-9_]", RegexOptions.CultureInvariant)]
    private static partial Regex InvalidIdCharsRegex();

    /// <summary>从单行 #Image 条目提取图片 ID，仅识别 static 与 animated 声明。</summary>
    public static string? ImageDeclarationId(string trimmedLine)
    {
        string[] fields = trimmedLine.Split(',', 3, StringSplitOptions.TrimEntries);
        return fields.Length >= 2 && fields[0] is ("static" or "animated") && fields[1].Length > 0 ? fields[1] : null;
    }

    /// <summary>读取层名和优先级，保留后续可选的 stage、混合模式和因子。</summary>
    public static bool TryParseLayerRow(string trimmedLine, out string name, out string depthToken)
    {
        int comma = trimmedLine.IndexOf(',');
        if (comma > 0)
        {
            name = trimmedLine[..comma].Trim();
            int end = trimmedLine.IndexOf(',', comma + 1);
            depthToken = trimmedLine[(comma + 1)..(end < 0 ? trimmedLine.Length : end)].Trim();
            return name.Length > 0;
        }
        name = "";
        depthToken = "";
        return false;
    }

    /// <summary>枚举 VSP #Image 段中声明的全部图片 ID。</summary>
    public static IEnumerable<string> EnumerateDeclaredIds(string text)
    {
        string section = "";
        foreach (Match row in RowRegex().Matches(text))
        {
            string line = row.Value.Trim();
            if (line.StartsWith('#')) section = line;
            else if (section == "#Image" && !line.EndsWith(':') && ImageDeclarationId(line) is { } id) yield return id;
        }
    }

    /// <summary>收集大小写无关的已声明图片 ID 集合。</summary>
    public static HashSet<string> DeclaredIdSet(string text) => new(EnumerateDeclaredIds(text), StringComparer.OrdinalIgnoreCase);

    /// <summary>由原始文件名生成在 VSP 中合法且与已有标识不冲突的唯一图片 ID。</summary>
    public static string GenerateUniqueId(string originalFileName, IEnumerable<string> existingOrReservedIds)
    {
        string basis = InvalidIdCharsRegex().Replace(Path.GetFileNameWithoutExtension(originalFileName), "_").Trim('_');
        if (basis.Length == 0) basis = "image";
        if (basis.Length > 40) basis = basis[..40];
        if (char.IsDigit(basis[0])) basis = "image_" + basis;
        var used = new HashSet<string>(existingOrReservedIds, StringComparer.OrdinalIgnoreCase);
        string id = basis;
        int i = 2;
        while (used.Contains(id)) id = basis + "_" + i++;
        return id;
    }

    /// <summary>替换 CSV 单元格内容同时保留两侧原有空白。</summary>
    public static string ReplaceCell(string token, string value)
    {
        int left = token.Length - token.TrimStart().Length, right = token.Length - token.TrimEnd().Length;
        return token[..left] + value + (right > 0 ? token[^right..] : "");
    }

    /// <summary>逐行将 static/animated 声明的相对路径字段交给 <paramref name="map"/> 重写，保留其他行和单元格空白。</summary>
    public static string RewritePaths(string text, Func<string, string, string> map)
    {
        return RowRegex().Replace(text, m =>
        {
            string[] cells = m.Value.Split(',');
            string kind = cells[0].Trim();
            if (kind is not ("static" or "animated")) return m.Value;
            if (cells.Length < (kind == "animated" ? 5 : 4)) throw new InvalidDataException("Malformed VSP image declaration.");
            string id = cells[1].Trim(), token = cells[2];
            string result = map(id, token.Trim()).Replace('\\', '/');
            if (result.Contains(',') || result.Contains('\n') || result.Contains('\r'))
                throw new IOException("Image path cannot be represented by VSP CSV.");
            cells[2] = ReplaceCell(token, result);
            return string.Join(',', cells);
        });
    }
}
