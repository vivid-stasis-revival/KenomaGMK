using System;
using System.Numerics;

namespace KenomaGMK.Graphics;

/// <summary>在 320×180 逻辑画布上执行透视投影与齐次裁剪。调用方可以重用顶点缓冲。</summary>
/// <param name="Projection">使用行向量的源点到画布的齐次矩阵。</param>
/// <param name="Renderable">当前姿态是否通过宿主可见性检查。仅影响裁剪操作。</param>
public readonly record struct ProxyProjection(Matrix4x4 Projection, bool Renderable)
{
    /// <summary>计算尚未按 W 分量归一化的投影坐标。</summary>
    /// <param name="source">源画布上的二维点。</param>
    /// <returns>透视除法前的齐次坐标。</returns>
    public Vector4 Homogeneous(Vector2 source) => Vector4.Transform(new Vector4(source, 0, 1), Projection);
    /// <summary>将源点投影到画布，检查 W 分量和输出坐标的有效性。</summary>
    /// <param name="source">源画布上的点。</param>
    /// <param name="point">输出的画布投影坐标。</param>
    /// <returns>投影分量有限且 W 有效时为 true。</returns>
    public bool TryProject(Vector2 source, out Vector2 point)
    {
        var p = Homogeneous(source);
        point = new(p.X / p.W, p.Y / p.W);
        return p.W > .00001f && float.IsFinite(point.X) && float.IsFinite(point.Y);
    }
    /// <summary>反转投影矩阵以恢复源坐标，不可逆或投影无效时返回 false。</summary>
    /// <param name="point">画布中的投影点。</param>
    /// <param name="source">输出恢复的源坐标。</param>
    /// <returns>矩阵可逆且恢复坐标有效时为 true。</returns>
    public bool TryUnproject(Vector2 point, out Vector2 source)
    {
        source = default;
        if (!Matrix4x4.Invert(Projection, out var inverse)) return false;
        var p = Vector4.Transform(new Vector4(point, 0, 1), inverse);
        source = new(p.X / p.W, p.Y / p.W);
        return p.W > .00001f && float.IsFinite(source.X) && float.IsFinite(source.Y);
    }

    /// <summary>先裁剪再除以 W，避免跨过相机平面的透视边缘产生无穷坐标。</summary>
    /// <param name="sourceA">源线段起点。</param>
    /// <param name="sourceB">源线段终点。</param>
    /// <param name="a">输出裁剪后的起点。</param>
    /// <param name="b">输出裁剪后的终点。</param>
    /// <returns>裁剪后仍有有效可见线段时为 true。</returns>
    public bool ClipSegment(Vector2 sourceA, Vector2 sourceB, out Vector2 a, out Vector2 b)
    {
        var p = Homogeneous(sourceA);
        var q = Homogeneous(sourceB);
        a = b = default;
        if (!Renderable) return false;
        for (int plane = 0; plane < 5; plane++)
        {
            float Distance(Vector4 v) => plane switch
            { 0 => v.W - .00001f, 1 => v.X, 2 => 320 * v.W - v.X, 3 => v.Y, _ => 180 * v.W - v.Y };
            float dp = Distance(p), dq = Distance(q);
            if (dp < 0 && dq < 0) return false;
            if (dp < 0 || dq < 0)
            {
                var intersection = Vector4.Lerp(p, q, dp / (dp - dq));
                if (dp < 0) p = intersection;
                else q = intersection;
            }
        }
        a = new(p.X / p.W, p.Y / p.W);
        b = new(q.X / q.W, q.Y / q.W);
        return float.IsFinite(a.X) && float.IsFinite(a.Y) && float.IsFinite(b.X) && float.IsFinite(b.Y);
    }

    /// <summary>在齐次空间裁剪源区域的可见多边形，再进行透视除法。矩形依次裁剪到视口和相机平面后，九个顶点足以容纳结果。</summary>
    /// <param name="source">源画布上的矩形。</param>
    /// <param name="output">接收裁剪后多边形顶点的缓冲区。</param>
    /// <returns>有效可见顶点数，无可见区域时返回 0。</returns>
    /// <exception cref="ArgumentException">输出缓冲区无法容纳九个顶点。</exception>
    public int ClipRegion(ProxyCrop source, Span<Vector2> output)
    {
        if (output.Length < 9) throw new ArgumentException("Proxy clip output needs nine vertices.", nameof(output));
        if (!Renderable || source.Right <= source.Left || source.Bottom <= source.Top ||
            !float.IsFinite(source.Right) || !float.IsFinite(source.Bottom)) return 0;
        Span<Vector4> points = stackalloc Vector4[12], scratch = stackalloc Vector4[12];
        points[0] = Homogeneous(new(source.Left, source.Top));
        points[1] = Homogeneous(new(source.Right, source.Top));
        points[2] = Homogeneous(new(source.Right, source.Bottom));
        points[3] = Homogeneous(new(source.Left, source.Bottom));
        int count = 4;
        for (int plane = 0; plane < 5 && count > 0; plane++)
        {
            float Distance(Vector4 v) => plane switch
            { 0 => v.W - .00001f, 1 => v.X, 2 => 320 * v.W - v.X, 3 => v.Y, _ => 180 * v.W - v.Y };
            int nextCount = 0;
            var previous = points[count - 1];
            float previousDistance = Distance(previous);
            for (int i = 0; i < count; i++)
            {
                var current = points[i];
                float distance = Distance(current);
                if (previousDistance >= 0 != (distance >= 0))
                    scratch[nextCount++] = Vector4.Lerp(previous, current, previousDistance / (previousDistance - distance));
                if (distance >= 0) scratch[nextCount++] = current;
                previous = current;
                previousDistance = distance;
            }
            var swap = points;
            points = scratch;
            scratch = swap;
            count = nextCount;
        }
        float area = 0;
        for (int i = 0; i < count; i++)
        {
            output[i] = new(points[i].X / points[i].W, points[i].Y / points[i].W);
            if (!float.IsFinite(output[i].X) || !float.IsFinite(output[i].Y)) return 0;
        }
        for (int i = 0; i < count; i++)
        {
            var a = output[i];
            var b = output[(i + 1) % count];
            area += a.X * b.Y - a.Y * b.X;
        }
        return Math.Abs(area) > .0001f ? count : 0;
    }
}
