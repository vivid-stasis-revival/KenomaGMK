namespace KenomaGMK.Core;

/// <summary>二进制全局和对象扩展轨道的编号协议。</summary>
public static class ModCatalog
{
    /// <summary>基础协议的 mod 名表：下标就是二进制 ID（0..127），插入或排序都会让旧 VSB 整体错位。</summary>
    private static readonly string[] Globals = ("unknown prx prxb prxc pry pryb pryc prsx pra przm przmb przx przy prrx prry prrz prrzb shxs shxp shxa shys shyp shya scrollspeed noterot velocity spinradius spiny spinx driven beat wave hom boost_distance boost_time yoffset notealp przmc prxd pryd prct prcb prcl prcr prvib shct shft shcb shfb shcl shfl shcr shfr scrollind0 scrollind1 scrollind2 scrollind3 scrollind4 scrollind5 scrollind6 drawdist pburstleft pburstright particlexpower particleypower uialpha fx_contrast fx_chroma_distort fx_film fx_glow fx_particleglow pburstspeed freeze drawuntil").Split(' ');
    /// <summary>协议定义的全局名称，按 VSB 编号排列。</summary>
    public static IReadOnlyList<string> GlobalNames { get; } = Array.AsReadOnly(Globals);

    /// <summary>
    /// 把二进制 mod ID 还原成名字。0..127 查 Globals；129 起按 id-129 查对象扩展表，表位置即编号。
    /// 无法识别时返回 global_N 或 obj:mod_N 占位，保留事件让报告能指出具体编号，不丢弃未知 mod。
    /// </summary>
    /// <param name="id">二进制 mod 编号。</param>
    /// <param name="obj">来源对象名。</param>
    /// <param name="extraMods">对象额外注册的控制名。</param>
    /// <returns>解析出的 mod 名。</returns>
    public static string Decode(int id, string obj, IReadOnlyList<string>? extraMods = null)
        => Decode(id, obj, extraMods, GlobalNames);

    /// <summary>对使用可编辑全局名称表的旧宿主执行相同的 ID 映射。高位编号仍按对象扩展表解析。</summary>
    public static string Decode(int id, string obj, IReadOnlyList<string>? extraMods, IReadOnlyList<string> globalNames)
    {
        if (id < 128)
        {
            return id >= 0 && id < globalNames.Count ? globalNames[id] : $"global_{id}";
        }
        if (id >= 129 && extraMods != null && id - 129 < extraMods.Count && !string.IsNullOrWhiteSpace(extraMods[id - 129]))
        {
            return extraMods[id - 129];
        }
        return $"{obj}:mod_{id}";
    }

    /// <summary>将全局或对象扩展 mod 名称反向编码为 VSB 二进制编号；无法表示为单字节编号时返回 null。</summary>
    public static byte? TryEncode(string name, IReadOnlyList<string>? extraMods = null)
        => TryEncode(name, extraMods, GlobalNames);

    /// <summary>使用指定的全局 mod 名表将名称编码为 VSB 二进制编号。</summary>
    public static byte? TryEncode(string name, IReadOnlyList<string>? extraMods, IReadOnlyList<string> globalNames)
    {
        for (int i = 0; i < globalNames.Count && i < 128; i++)
        {
            if (string.Equals(globalNames[i], name, StringComparison.Ordinal))
            {
                return (byte)i;
            }
        }
        if (extraMods != null)
        {
            for (int j = 0; j < extraMods.Count && 129 + j <= byte.MaxValue; j++)
            {
                if (!string.IsNullOrWhiteSpace(extraMods[j]) && string.Equals(extraMods[j], name, StringComparison.Ordinal))
                {
                    return (byte)(129 + j);
                }
            }
        }
        return null;
    }

}
