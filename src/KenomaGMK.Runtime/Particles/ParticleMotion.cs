namespace KenomaGMK.Runtime.Particles;

/// <summary>两端确定性视觉效果共用的随机与运动规则。状态由具体发射器持有，回放时须恢复其种子。</summary>
public static class ParticleMotion
{
    /// <summary>推进一次 xorshift32 并返回 [0,1) 的双精度值。</summary>
    public static double Next(ref uint state)
    {
        state ^= state << 13;
        state ^= state >> 17;
        state ^= state << 5;
        return state / 4294967296d;
    }

    /// <summary>按原预览的无符号散列生成可随机访问的视觉值。单精度除法保留原边界取整。</summary>
    public static float Hash(uint n)
    {
        unchecked
        {
            n = (n ^ n >> 16) * 0x45d9f3b;
            n = (n ^ n >> 16) * 0x45d9f3b;
            return (n ^ n >> 16) / 4294967296f;
        }
    }

    /// <summary>原版循环包含终点。正除数下 count=1、divisor=1 生成两个实例。</summary>
    public static int Count(int count, double divisor) => divisor <= 0 ? 0 : (int)Math.Floor(count / divisor) + 1;

    /// <summary>每组方向性钻尘只抽取一次起始高度，范围为逻辑像素 [5,75]。</summary>
    public static int DirectionalY(ref uint seed) => 5 + (int)(Next(ref seed) * 71);

    /// <summary>同组各实例独立抽取初速度和动画帧，包括 image_number 后再对四帧取余。</summary>
    public static (double X, double Velocity, int Frame) DirectionalChild(bool fromLeft, ref uint seed)
    {
        double velocity = Next(ref seed) * 4 * (fromLeft ? 1 : -1);
        int frame = (int)(Next(ref seed) * 5) % 4;
        return (fromLeft ? -10 : 330, velocity, frame);
    }

    /// <summary>进入中央窗口时回收反遮罩粒子，两端点都在窗口内。</summary>
    public static bool InInverseMask(double x) => x is >= 120 and <= 200;

    /// <summary>普通尘埃越过 320×180 画布外 50 像素的边缘后回收。</summary>
    public static bool OutsideField(double x, double y) => x is < -50 or > 370 || y is < -50 or > 230;
}
