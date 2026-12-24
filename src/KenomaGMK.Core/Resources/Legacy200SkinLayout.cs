namespace KenomaGMK.Core;

/// <summary>CGM 的可选 4 号皮肤。两端帽沿用 chip；条身为几何绘制，不占用贴图槽位。</summary>
public sealed class Legacy200SkinLayout
{
    readonly int[] first = new int[9];

    /// <summary>供从嵌入资源、图集等按名称取帧的宿主使用，不读取磁盘。</summary>
    public static Legacy200SkinLayout Default { get; } = new();
    public static IReadOnlyList<Legacy200SpriteGroup> RequiredSprites => Legacy200AssetManifest.RequiredGroups;
    public static IReadOnlyList<Legacy200SpriteGroup> AllSprites => Legacy200AssetManifest.AllGroups;
    public static bool ValidateRequiredSprites(Func<string, int, bool> hasFrame) => Legacy200AssetManifest.ValidateRequired(hasFrame);
    public IReadOnlyList<NoteSkinFrame> Frames { get; }

    /// <param name="spriteDirectory">可选 PNG 所在目录，例如 Assets/Legacy200。
    /// 给出时 File 为目录内已校验的文件路径，否则为相对文件名。</param>
    public Legacy200SkinLayout(string? spriteDirectory = null)
    {
        var frames = new List<NoteSkinFrame>();
        Array.Fill(first, -1);
        Add(0, "sp_lg_chip", 22, 11, 2);
        Add(6, "sp_lg_chip_mine", 22, 11, 2);
        Add(1, "sp_lg_bumper", 107, 53, 3);
        Add(7, "sp_lg_bumper_mine", 45, 22, 3);
        Add(8, "sp_lg_bumper_timing", 107, 53, 3);
        Frames = frames.AsReadOnly();

        void Add(int type, string sprite, int width, int pivot, int count)
        {
            first[type] = frames.Count;
            for (int i = 0; i < count; i++)
            {
                string key = sprite + "_" + i, file = key + ".png";
                frames.Add(new NoteSkinFrame
                {
                    Key = key, File = spriteDirectory == null ? file : ResourcePaths.ContainedFile(spriteDirectory, file),
                    SourceSprite = sprite, SourceFrame = i, Width = width, Height = 7,
                    LocalX = -pivot, LocalY = -3, ExpectedTextureWidth = width, ExpectedTextureHeight = 7
                });
            }
        }
    }

    /// <summary>按谱面音符类型及轨道求 Frames 下标。无对应贴图时返回 -1。</summary>
    public int FrameIndex(int type, int lane)
    {
        if (type == 2) type = 0;
        if ((uint)type >= (uint)first.Length || first[type] < 0) return -1;
        if (type is 0 or 6) return (uint)lane < 4 ? first[type] + lane / 2 : -1;
        return (uint)lane < 3 ? first[type] + lane : -1;
    }
}
