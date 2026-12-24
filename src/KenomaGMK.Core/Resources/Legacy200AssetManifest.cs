namespace KenomaGMK.Core;

/// <summary>Legacy 2.0.0 精灵组清单项：包含必选帧数、可选总帧数、规范尺寸、GML 原点及预构造的文件名表。</summary>
public readonly record struct Legacy200SpriteGroup(
    string Name,
    int RequiredFrames,
    int MaxFrames,
    int Width,
    int Height,
    int OriginX,
    int OriginY,
    IReadOnlyList<string> FileNames)
{
    public bool IsRequired => RequiredFrames > 0;
    public string FileName(int frame) => FileNames[frame];
}

/// <summary>零堆分配的 Legacy 2.0.0 精灵帧存在性探针接口。</summary>
public interface ILegacy200FrameProbe
{
    bool HasFrame(string spriteName, int frame, string fileName);
}

/// <summary>
/// Legacy 2.0.0 权威精灵清单（12 组必选共 123 帧 + 7 组可选及扩展帧共 144 帧），
/// 含与 CGM <c>cgm_legacy200.gml</c> 完全一致的规范 GML 原点与零堆分配校验辅助。
/// </summary>
public static class Legacy200AssetManifest
{
    public const int RequiredGroupCount = 12;
    public const int RequiredFrameCount = 123;
    public const int OptionalGroupCount = 7;
    public const int AllGroupCount = 19;
    public const int MaxTotalFrameCount = 144;

    static Legacy200SpriteGroup Make(string name, int required, int max, int width, int height, int originX, int originY)
    {
        var files = new string[max];
        for (int i = 0; i < max; i++)
            files[i] = $"{name}_{i}.png";
        return new Legacy200SpriteGroup(name, required, max, width, height, originX, originY, Array.AsReadOnly(files));
    }

    static readonly Legacy200SpriteGroup[] requiredGroups =
    [
        Make("sp_lg_asset_frame", 1, 2, 320, 180, 0, 0),
        Make("sp_lg_asset_receptors", 1, 5, 320, 180, 0, 0),
        Make("sp_lg_press", 2, 2, 22, 144, 11, 144),
        Make("sp_lg_chip", 2, 2, 22, 7, 11, 3),
        Make("sp_lg_holdbody", 2, 2, 24, 1, 12, 0),
        Make("sp_lg_bumper", 3, 3, 107, 7, 53, 3),
        Make("sp_lg_bumper_timing", 3, 3, 107, 7, 53, 3),
        Make("sp_lg_chip_mine", 2, 2, 22, 7, 11, 3),
        Make("sp_lg_bumper_mine", 3, 3, 45, 7, 22, 3),
        Make("sp_lg_noteparticle", 5, 5, 4, 4, 2, 2),
        Make("sp_lg_diamonddust", 4, 4, 9, 9, 4, 4),
        Make("sp_lg_combofont", 95, 95, 32, 32, 0, 0)
    ];

    static readonly Legacy200SpriteGroup[] optionalGroups =
    [
        Make("sp_lg_coursescore_overlay", 0, 1, 75, 31, 0, 0),
        Make("sp_lg_frame_lower", 0, 1, 320, 180, 0, 0),
        Make("sp_lg_frame_upper", 0, 1, 320, 180, 0, 0),
        Make("sp_lg_holdFill", 0, 3, 24, 1, 0, 0),
        Make("sp_lg_notetypes", 0, 8, 120, 8, 13, 0),
        Make("sp_lg_playfield_frame", 0, 1, 320, 180, 0, 0),
        Make("sp_lg_receptors", 0, 1, 320, 180, 0, 0)
    ];

    static readonly Legacy200SpriteGroup[] allGroups = [.. requiredGroups, .. optionalGroups];

    static readonly Dictionary<string, Legacy200SpriteGroup> byName =
        allGroups.ToDictionary(static g => g.Name, StringComparer.Ordinal);

    public static IReadOnlyList<Legacy200SpriteGroup> RequiredGroups { get; } = Array.AsReadOnly(requiredGroups);
    public static IReadOnlyList<Legacy200SpriteGroup> OptionalGroups { get; } = Array.AsReadOnly(optionalGroups);
    public static IReadOnlyList<Legacy200SpriteGroup> AllGroups { get; } = Array.AsReadOnly(allGroups);

    public static ReadOnlySpan<Legacy200SpriteGroup> RequiredGroupsSpan => requiredGroups;
    public static ReadOnlySpan<Legacy200SpriteGroup> AllGroupsSpan => allGroups;

    /// <summary>按规范精灵名查询清单项（O(1) 无堆分配）。</summary>
    public static bool TryGetGroup(string spriteName, out Legacy200SpriteGroup group) =>
        byName.TryGetValue(spriteName, out group);

    /// <summary>返回指定 Legacy200 精灵的规范 GML 原点；未知名称返回 (0, 0)。</summary>
    public static (int OriginX, int OriginY) GetOrigin(string spriteName) =>
        byName.TryGetValue(spriteName, out var group) ? (group.OriginX, group.OriginY) : (0, 0);

    /// <summary>零堆分配校验全部 12 组（123 帧）必选 Legacy200 精灵帧是否齐备。</summary>
    public static bool ValidateRequired<TProbe>(in TProbe probe)
        where TProbe : struct, ILegacy200FrameProbe
    {
        for (int g = 0; g < requiredGroups.Length; g++)
        {
            ref readonly var group = ref requiredGroups[g];
            for (int f = 0; f < group.RequiredFrames; f++)
            {
                if (!probe.HasFrame(group.Name, f, group.FileNames[f]))
                    return false;
            }
        }
        return true;
    }

    /// <summary>按 (spriteName, frame) 委托校验全部 123 帧必选资源；不拼接临时字符串，零每次调用堆分配。</summary>
    public static bool ValidateRequired(Func<string, int, bool> hasFrame)
    {
        ArgumentNullException.ThrowIfNull(hasFrame);
        for (int g = 0; g < requiredGroups.Length; g++)
        {
            ref readonly var group = ref requiredGroups[g];
            for (int f = 0; f < group.RequiredFrames; f++)
            {
                if (!hasFrame(group.Name, f))
                    return false;
            }
        }
        return true;
    }

    /// <summary>按预缓存的 PNG 文件名（如 <c>sp_lg_chip_0.png</c>）校验全部 123 帧必选资源，零每次调用堆分配。</summary>
    public static bool ValidateRequiredFiles(Func<string, bool> hasFileName)
    {
        ArgumentNullException.ThrowIfNull(hasFileName);
        for (int g = 0; g < requiredGroups.Length; g++)
        {
            ref readonly var group = ref requiredGroups[g];
            for (int f = 0; f < group.RequiredFrames; f++)
            {
                if (!hasFileName(group.FileNames[f]))
                    return false;
            }
        }
        return true;
    }
}
