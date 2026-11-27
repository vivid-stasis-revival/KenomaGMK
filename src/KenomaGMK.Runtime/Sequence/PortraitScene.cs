using KenomaGMK.Core;

namespace KenomaGMK.Runtime.Sequence;

/// <summary>改变立绘姿态、背景或色调的动作数据。</summary>
public interface IPortraitAction
{
    /// <summary>选择背景、立绘、着色或播放控制操作的动作键。</summary>
    string Kind { get; }
    /// <summary>要操作的立绘或场景实例标识。</summary>
    string? Id { get; }
    /// <summary>动作引用的精灵键。</summary>
    string? Sprite { get; }
    /// <summary>要显示的精灵帧号。</summary>
    int Frame { get; }
    /// <summary>动作给出的可选逻辑横坐标。</summary>
    double? X { get; }
    /// <summary>动作给出的可选逻辑纵坐标。</summary>
    double? Y { get; }
    /// <summary>绘制立绘时使用的缩放倍率。</summary>
    double Scale { get; }
    /// <summary>是否水平翻转立绘。</summary>
    bool Mirror { get; }
    /// <summary>可选的渐变起值。</summary>
    double? From { get; }
    /// <summary>动作的渐变终值。</summary>
    double To { get; }
    /// <summary>动作持续秒数。</summary>
    double Duration { get; }
    /// <summary>着色动作使用的原版 BGR 颜色。</summary>
    uint ColorBgr { get; }
    /// <summary>立绘动作是否使用弹跳表现。</summary>
    bool Bounce { get; }
}

/// <summary>按时间顺序接收已发生的场景动作。一个实例属于一次重放，不调用宿主也不触发音频。</summary>
public sealed class PortraitScene(string? initialBackground = null)
{
    readonly Dictionary<string, PortraitState> portraits = new(StringComparer.Ordinal);
    string? background = initialBackground;
    uint tintColor = 0xffffff;
    Tween tint = new(0, 0, 0, 0, "linear");

    /// <summary>当前背景名，销毁后为 null。</summary>
    public string? Background => background;
    /// <summary>全屏叠色，GameMaker BGR 格式。</summary>
    public uint TintColor => tintColor;
    /// <summary>按歌曲时间（秒）采样叠色强度。</summary>
    public double TintAt(double seconds) => tint.At(seconds);
    /// <summary>在 at 秒注册动作，后续动作从该时刻的插值位置继续。</summary>
    public void Apply(IPortraitAction action, double at)
    {
        portraits.TryGetValue(action.Id ?? "", out var portrait);
        switch (action.Kind)
        {
            case "background":
                background = action.Sprite;
                break;
            case "portrait-create":
                if (action.Id != null && action.Sprite != null) portraits[action.Id] = new(action.Sprite, action.X ?? 0, action.Y ?? 0, action.Scale, action.Mirror) { Frame = action.Frame };
                break;
            case "portrait-frame" when portrait != null:
                portrait.Frame = action.Frame;
                break;
            case "portrait-flip" when portrait != null:
                portrait.Mirror = !portrait.Mirror;
                if (action.Bounce)
                {
                    portrait.X = new(portrait.X.At(at), portrait.DestinationX, at, 2.0 / 3, "outExpo");
                    portrait.Y = new(portrait.Y.At(at) + 10, portrait.DestinationY, at, 2.0 / 3, "outExpo");
                }
                break;
            case "portrait-change" when portrait != null:
                if (action.Sprite != null) portrait.Sprite = action.Sprite;
                if (action.Bounce)
                {
                    portrait.X = new(portrait.X.At(at), portrait.DestinationX, at, 2.0 / 3, "outExpo");
                    portrait.Y = new(portrait.Y.At(at) + 10, portrait.DestinationY, at, 2.0 / 3, "outExpo");
                }
                break;
            case "portrait-move" when portrait != null:
                double x = action.X ?? portrait.X.At(at), y = action.Y is null or 0 ? portrait.Y.At(at) : action.Y.Value;
                portrait.X = new(portrait.X.At(at), x, at, action.Duration, "outQuint");
                portrait.Y = new(portrait.Y.At(at), y, at, action.Duration, "outQuint");
                portrait.DestinationX = x;
                portrait.DestinationY = y;
                if (action.Mirror)
                {
                    portrait.Mirror = !portrait.Mirror;
                    portrait.X = new(portrait.X.At(at), portrait.DestinationX, at, 2.0 / 3, "outExpo");
                    portrait.Y = new(portrait.Y.At(at) + 10, portrait.DestinationY, at, 2.0 / 3, "outExpo");
                }
                break;
            case "portrait-alpha" when portrait != null:
                portrait.Alpha = new(action.From ?? portrait.Alpha.At(at), action.To, at, action.Duration, "linear");
                break;
            case "portrait-destroy":
                if (action.Id == null) portraits.Clear();
                else portraits.Remove(action.Id);
                break;
            case "tint-color":
                tintColor = action.ColorBgr;
                break;
            case "tint":
                tint = new(action.From ?? tint.At(at), action.To, at, action.Duration, "linear");
                break;
            case "background-destroy":
                background = null;
                break;
        }
    }
    /// <summary>在指定秒取得存活立绘的插值姿态，枚举期间不应修改本实例。</summary>
    public IEnumerable<NativeInterludePortrait> At(double seconds)
    {
        foreach (var p in portraits.Values)
            yield return new(p.Sprite, p.X.At(seconds), p.Y.At(seconds), p.Scale, p.Mirror, p.Alpha.At(seconds), p.Frame);
    }

    sealed record Tween(double From, double To, double Start, double Duration, string Ease)
    {
        public double At(double time) => Duration <= 0 ? To : From + (To - From) * Easings.Eval(Ease, (time - Start) / Duration);
    }
    sealed class PortraitState(string sprite, double x, double y, double scale, bool mirror)
    {
        public string Sprite = sprite;
        public Tween X = new(x, x, 0, 0, "linear"), Y = new(y, y, 0, 0, "linear"), Alpha = new(1, 1, 0, 0, "linear");
        public double Scale = scale, DestinationX = x, DestinationY = y;
        public bool Mirror = mirror;
        public int Frame;
    }
}

/// <summary>当前采样时刻的剧情立绘。</summary>
/// <param name="Sprite">精灵键。</param>
/// <param name="X">逻辑横坐标。</param>
/// <param name="Y">逻辑纵坐标。</param>
/// <param name="Scale">缩放倍率。</param>
/// <param name="Mirror">是否水平镜像。</param>
/// <param name="Alpha">不透明度。</param>
/// <param name="Frame">当前精灵帧号。</param>
public sealed record NativeInterludePortrait(string Sprite, double X, double Y, double Scale, bool Mirror, double Alpha, int Frame = 0);
