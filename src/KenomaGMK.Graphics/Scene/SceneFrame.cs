#nullable enable
using System.Collections.Generic;
using System.Numerics;

namespace KenomaGMK.Graphics.Scene;

/// <summary>渲染一帧所需的公共命令。时间以毫秒表示；列表按引用传入，生成者应在消费者绘制完成前保持内容有效。</summary>
public record SceneFrame(double TimeMs, double Beat, bool ApplyProxies, bool ProxyMode00,
    IReadOnlyList<ProxyEffectFrame> Proxies, IReadOnlyDictionary<string, double> Globals,
    IReadOnlyList<NativeSpriteCommand> Sprites, IReadOnlyList<string> Unimplemented)
{
    /// <summary>房间各深度层的图像、平铺和独立特效配置。</summary>
    public IReadOnlyList<NativeRoomLayerFrame> RoomLayers { get; init; } = [];
    /// <summary>场景后处理，顺序为提交顺序。</summary>
    public IReadOnlyList<NativeShaderPass> PostPasses { get; init; } = [];
    /// <summary>应用目标合成阶段的 shader 列表。</summary>
    public IReadOnlyList<NativeShaderPass> CompositePasses { get; init; } = [];
    /// <summary>独立桌面窗口目标使用的滤镜。</summary>
    public NativeShaderPass? DesktopWindowShader { get; init; }
    /// <summary>是否启用应用目标合成。</summary>
    public bool CompositeEnabled { get; init; } = true;
    /// <summary>按 Stage 和 DrawOrder 参与合成的矩形。</summary>
    public IReadOnlyList<NativeRectCommand> Rectangles { get; init; } = [];
    /// <summary>带独立混合模式的线段。</summary>
    public IReadOnlyList<NativeLineCommand> Lines { get; init; } = [];
    /// <summary>谱面声明的图片实例。</summary>
    public IReadOnlyList<NativeCustomImage> CustomImages { get; init; } = [];
    /// <summary>字体与换行参数由每个文字命令指定。</summary>
    public IReadOnlyList<NativeTextCommand> Text { get; init; } = [];
    /// <summary>对已命名 Surface 的引用及合成变换。</summary>
    public IReadOnlyList<NativeSurfaceCommand> Surfaces { get; init; } = [];
}

/// <summary>目标代理的二维变换、源区域四个端点、透明度、波形及软遮罩。</summary>
public sealed record ProxyEffectFrame(int Index, Matrix3x2 Transform, Vector4 SourceRect,
    float Alpha, Vector3 WaveX, Vector3 WaveY, Vector4 MaskStart, Vector4 MaskFade);

/// <summary>Shader 参数与采样器绑定。字符串键保留源 shader 的大小写。</summary>
public sealed record NativeShaderPass(string Shader, IReadOnlyDictionary<string, double[]> Uniforms,
    IReadOnlyDictionary<string, string> Samplers, IReadOnlyList<string> LinearSamplers,
    IReadOnlyList<string> ClampSamplers);

/// <summary>逻辑画布中的精灵。Stage、Depth 和 SortOrder 决定合成位置，ColorBgr 采用 GameMaker 颜色顺序。</summary>
public sealed record NativeSpriteCommand(string Sprite, Vector2 Position, Vector2 Scale,
    float Angle, float Alpha, int Frame, uint ColorBgr, string Stage, int Depth, int SortOrder, bool NotesOnly)
{
    /// <summary>该精灵的局部滤镜。</summary>
    public NativeShaderPass? Effect { get; init; }
    /// <summary>按全屏尺寸伸缩图像。</summary>
    public bool StretchToScreen { get; init; }
    /// <summary>可选裁剪区域。</summary>
    public Vector4? Clip { get; init; }
    /// <summary>阶段内绘制序号。</summary>
    public int DrawOrder { get; init; }
    /// <summary>单独执行滤镜时的目标尺寸，例如 N7 的 320×180 背景目标。</summary>
    public Vector2? EffectSurfaceSize { get; init; }
    /// <summary>在滤镜输出上应用 tint。</summary>
    public bool TintAfterShader { get; init; }
    /// <summary>局部特效先绘制到不透明黑底。</summary>
    public bool EffectOpaqueBlack { get; init; }
}

/// <summary>独立房间层的深度、平铺方式、位移和可选滤镜。</summary>
public sealed record NativeRoomLayerFrame(string Name, string? Sprite, int Depth, Vector2 Offset,
    float Alpha, int Frame, uint ColorBgr, bool Stretch, bool TileHorizontal, bool TileVertical,
    bool FilterOnly, NativeShaderPass? Effect);

/// <summary>变换后的自定义图片帧。File 由宿主资源提供者解析。</summary>
public sealed record NativeCustomImage(string File, int Width, int Height, int Frames, int Frame,
    Matrix3x2 Matrix, uint Rgb, float Alpha, double Priority);

/// <summary>纯色矩形命令，支持局部变换。</summary>
public sealed record NativeRectCommand(Vector4 Rect, uint ColorBgr, float Alpha, string Stage)
{
    /// <summary>阶段内绘制序号。</summary>
    public int DrawOrder { get; init; }
    /// <summary>附加的局部二维变换。</summary>
    public Matrix3x2? Transform { get; init; }
}

/// <summary>在指定阶段按给定线宽和混合模式连接两个逻辑点。</summary>
public sealed record NativeLineCommand(Vector2 Start, Vector2 End, float Width, uint ColorBgr,
    float Alpha, string Stage, string Blend = "alpha")
{
    /// <summary>阶段内绘制序号。</summary>
    public int DrawOrder { get; init; }
}

/// <summary>文本实例及其布局参数，字体名由宿主解析。</summary>
public sealed record NativeTextCommand(string Text, float X, float Y, string Font, float Scale,
    uint ColorBgr, float Alpha, int Align, string Stage)
{
    /// <summary>换行宽度。</summary>
    public float WrapWidth { get; init; }
    /// <summary>相邻文本行的间距。</summary>
    public float LineHeight { get; init; } = 10;
    /// <summary>阶段内绘制序号。</summary>
    public int DrawOrder { get; init; }
    /// <summary>局部二维变换。</summary>
    public Matrix3x2? Transform { get; init; }
    /// <summary>文字垂直渐变的底色。</summary>
    public uint? BottomColorBgr { get; init; }
    /// <summary>请求宿主绘制文字描边。</summary>
    public bool Outline { get; init; }
}

/// <summary>以变换矩阵合成指定源 Surface，不转移纹理或 GPU 资源所有权。</summary>
public sealed record NativeSurfaceCommand(string Source, Matrix3x2 Transform, Vector4 SourceRect,
    float Alpha, string Stage)
{
    /// <summary>阶段内绘制序号。</summary>
    public int DrawOrder { get; init; }
}
