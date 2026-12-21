using System.Globalization;
using System.Text;

namespace KenomaGMK.Core;

/// <summary>
/// GIMMICK 统计项用的演出权重：优先读取同名 .vmv 里的 [mods] weight，缺失时按 VSM 文本展开累加。
/// </summary>
public static class ModWeights
{
    /// <summary>6.2.0.1 原版 addGlobalMod 权重表。</summary>
    public static readonly IReadOnlyDictionary<string, double> Global = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase)
    {
        ["beat"] = 1.5,
        ["boost_distance"] = 2.5,
        ["boost_time"] = 2.5,
        ["drawdist"] = 0,
        ["drawuntil"] = 0,
        ["driven"] = 4,
        ["freeze"] = 2,
        ["fx_chroma_distort"] = 0.5,
        ["fx_contrast"] = 0.5,
        ["fx_film"] = 1,
        ["fx_glow"] = 1,
        ["fx_particleglow"] = 0.5,
        ["hom"] = 2,
        ["notealp"] = 1.5,
        ["noterot"] = 2.5,
        ["particlexpower"] = 0.5,
        ["particleypower"] = 0.5,
        ["pburstleft"] = 0.5,
        ["pburstright"] = 0.5,
        ["pburstspeed"] = 0.5,
        ["pra"] = 2,
        ["prcb"] = 1,
        ["prcl"] = 1,
        ["prcr"] = 1,
        ["prct"] = 1,
        ["prrx"] = 2,
        ["prry"] = 2,
        ["prrz"] = 2,
        ["prrzb"] = 2,
        ["prsx"] = 2,
        ["prvib"] = 1,
        ["prx"] = 2,
        ["prxb"] = 2,
        ["prxc"] = 2,
        ["prxd"] = 1,
        ["pry"] = 2,
        ["pryb"] = 2,
        ["pryc"] = 2,
        ["pryd"] = 1,
        ["przm"] = 2,
        ["przmb"] = 2,
        ["przmc"] = 1,
        ["przx"] = 2,
        ["przy"] = 2,
        ["scrollind0"] = 1.5,
        ["scrollind1"] = 1.5,
        ["scrollind2"] = 1.5,
        ["scrollind3"] = 1.5,
        ["scrollind4"] = 1.5,
        ["scrollind5"] = 1.5,
        ["scrollind6"] = 1.5,
        ["scrollspeed"] = 0,
        ["shcb"] = 1,
        ["shcl"] = 1,
        ["shcr"] = 1,
        ["shct"] = 1,
        ["shfb"] = 1,
        ["shfl"] = 1,
        ["shfr"] = 1,
        ["shft"] = 1,
        ["shxa"] = 1.5,
        ["shxp"] = 1.5,
        ["shxs"] = 1.5,
        ["shya"] = 1.5,
        ["shyp"] = 1.5,
        ["shys"] = 1.5,
        ["spinradius"] = 2,
        ["spinx"] = 2,
        ["spiny"] = 2,
        ["uialpha"] = 0,
        ["unknown"] = 0,
        ["velocity"] = 2,
        ["wave"] = 2.5,
        ["yoffset"] = 1.5,
    };

    /// <summary>第三方模组注册为全局零权重的演出名称。</summary>
    public static readonly IReadOnlyDictionary<string, double> External = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase)
    {
        ["custom_episode"] = 0,
        ["uimode"] = 0,
        ["bgparticles200"] = 0,
        ["changeskin"] = 0,
        ["reset_scrollspeed"] = 0,
        ["lr_slash"] = 0,
        ["lr_slash_color"] = 0,
    };

    /// <summary>先查原版表再查模组表，返回是否匹配及权重。</summary>
    public static bool TryWeight(string name, out double weight) =>
        Global.TryGetValue(name, out weight) || External.TryGetValue(name, out weight);

    /// <summary>GIMMICK 权重计算来源与未识别名摘要。</summary>
    public sealed record Result(double Weight, string Source, string? Vmv, string? Vsm, int ModCount, string[] UnknownMods);

    /// <summary>读取 .vmv 中 [mods] 段的 weight 字段，无效或缺失时返回 null。</summary>
    public static double? ReadVmv(string path, bool? unlimited = null)
    {
        try
        {
            if (ResourceLimits.Exceeds(new FileInfo(path).Length, ResourceLimits.ManifestBytes, unlimited)) return null;
            bool mods = false;
            foreach (string raw in File.ReadLines(path))
            {
                string line = raw.Trim();
                if (line.StartsWith('[') && line.EndsWith(']'))
                {
                    mods = line[1..^1].Trim().Equals("mods", StringComparison.OrdinalIgnoreCase);
                    continue;
                }
                int equals = line.IndexOf('=');
                if (!mods || equals < 0 || !line[..equals].Trim().Equals("weight", StringComparison.OrdinalIgnoreCase)) continue;
                return double.TryParse(line[(equals + 1)..].Trim(), NumberStyles.Float, CultureInfo.InvariantCulture,
                    out double weight) && double.IsFinite(weight) ? weight : null;
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
        return null;
    }

    /// <summary>按与 read_mods_file / VsmSyntax 一致的规则扫描 VSM 文本并累加重复区间权重。</summary>
    public static (double Weight, int ModCount, string[] Unknown) FromVsm(string text, bool? unlimited = null)
    {
        double total = 0;
        int count = 0;
        var unknown = new List<string>();
        string objectName = "obj_base_gimmick";
        bool perFrame = false;
        int maxEvents = ResourceLimits.CountLimit(ResourceLimits.MaxEvents, unlimited);
        bool isUnlimited = unlimited ?? ResourceLimits.Unlimited;
        using var reader = new StringReader(text);
        foreach (var line in SourceLines.Read(reader))
        {
            string trimmed = line.Text.Trim();
            int colon = trimmed.IndexOf(':');
            if (colon > 0 && trimmed[..colon].Trim() == "!obj")
            {
                objectName = trimmed[(colon + 1)..].Trim();
                continue;
            }
            string meaningful = VsmSyntax.StripComment(line.Text).Trim();
            if (meaningful == "mpf") { perFrame = true; continue; }
            if (perFrame || !VsmSyntax.TryParseClip(line.Text, out var clip, maxEvents)) continue;
            int repeats = clip.RepeatCount(isUnlimited);
            double weight;
            if (clip.Name is "lr_slash" or "lr_slash_color" && objectName != "obj_custom_gimmick") weight = 1;
            else if (!TryWeight(clip.Name, out weight))
            {
                weight = 1;
                if (!unknown.Contains(clip.Name, StringComparer.OrdinalIgnoreCase)) unknown.Add(clip.Name);
            }
            total += weight * repeats;
            count += repeats;
        }
        return (total, count, [.. unknown]);
    }

    /// <summary>按难度同名 .vmv → 同名 .vsm → GLOBAL.vsm 的优先级求权重。</summary>
    public static Result Resolve(string? chartPath, string difficulty, bool? unlimited = null)
    {
        string? dir = chartPath == null ? null : Path.GetDirectoryName(chartPath);
        if (dir == null || !Directory.Exists(dir)) return new(0, "none", null, null, 0, []);
        string? vmv = SongResources.Existing(dir, difficulty + ".vmv");
        string? vsm = SongResources.Existing(dir, difficulty + ".vsm", "GLOBAL.vsm");
        if (vmv != null && ReadVmv(vmv, unlimited) is { } cached) return new(cached, "vmv", vmv, vsm, 0, []);
        if (vsm != null)
        {
            try
            {
                var (_, text) = SourceEncoding.ReadAllText(vsm, ResourceLimits.VsmBytes, unlimited ?? ResourceLimits.Unlimited);
                var (weight, count, unknown) = FromVsm(text, unlimited);
                return new(weight, "vsm-derived", vmv, vsm, count, unknown);
            }
            catch (Exception ex) when (ex is IOException or InvalidDataException or DecoderFallbackException)
            {
                return new(0, "none", vmv, vsm, 0, []);
            }
        }
        return new(0, "none", vmv, vsm, 0, []);
    }
}
