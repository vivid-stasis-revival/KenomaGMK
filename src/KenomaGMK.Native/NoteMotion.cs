using System.Runtime.InteropServices;
using KenomaGMK.Core;

namespace KenomaGMK.Native;

/// <summary>本批次的歌曲拍数、判定线偏移（逻辑像素）、纵向驱动、每秒拍数、波动与横移强度。Custom 非零选择扩展 boost。</summary>
[StructLayout(LayoutKind.Sequential)]
public readonly record struct MotionParameters(double Beat, double Alignment, double Driven,
    double BeatsPerSecond, double Wave, double BeatMotion, uint Custom, uint Reserved = 0);

/// <summary>音符头尾时间差、纵向时间偏移与 boost 时长用毫秒表示，横移和 boost 位移使用逻辑像素。</summary>
[StructLayout(LayoutKind.Sequential)]
public readonly record struct MotionInput(double Distance, double EndDistance, double Scroll,
    double XOffset, double YOffset, double BoostTime, double BoostDistance);

/// <summary>相对轨道中心的横移、头尾纵坐标，单位为逻辑像素。</summary>
[StructLayout(LayoutKind.Sequential)]
public readonly record struct MotionOutput(double XOffset, double Y, double EndY);

/// <summary>批量计算已归一化的音符运动输入。函数不保留调用者的内存。</summary>
public static unsafe partial class NoteMotion
{
    [LibraryImport("kenoma_native", EntryPoint = "kg_core_abi_version")]
    private static partial uint Version();

    [LibraryImport("kenoma_native", EntryPoint = "kg_core_motion_batch")]
    private static partial int Batch(MotionParameters* parameters, MotionInput* inputs, nuint count, MotionOutput* outputs);

    /// <summary>首次访问时探测原生库和 ABI，探测结果在当前进程内复用。</summary>
    public static bool NativeAvailable { get; } = Probe();

    private static bool Probe()
    {
        try { return Version() == 0x00010000 && Batch(null, null, 0, null) == -1; }
        catch (Exception error) when (error is DllNotFoundException or EntryPointNotFoundException or BadImageFormatException)
        { return false; }
    }

    /// <summary>按输入顺序覆盖输出的前 inputs.Length 个槽。原生库不可用时执行托管公式。非重叠缓冲区可跨线程并行使用。</summary>
    public static void Evaluate(MotionParameters parameters, ReadOnlySpan<MotionInput> inputs, Span<MotionOutput> outputs,
        bool preferNative = true)
    {
        if (outputs.Length < inputs.Length) throw new ArgumentException("输出缓冲区过短。", nameof(outputs));
        if (MemoryMarshal.AsBytes(inputs).Overlaps(MemoryMarshal.AsBytes(outputs)))
            throw new ArgumentException("输入和输出内存重叠。", nameof(outputs));
        if (preferNative && NativeAvailable)
        {
            fixed (MotionInput* source = inputs)
            fixed (MotionOutput* destination = outputs)
                if (Batch(&parameters, source, (nuint)inputs.Length, destination) != 0)
                    throw new InvalidOperationException("音符批处理失败。");
            return;
        }
        for (int i = 0; i < inputs.Length; i++)
        {
            var n = inputs[i];
            double x = NoteMovement.XFromValues(parameters.Beat, n.Distance, n.XOffset, parameters.BeatMotion);
            outputs[i] = new(x, Y(parameters, n, n.Distance), Y(parameters, n, n.EndDistance));
        }
    }

    private static double Y(MotionParameters p, MotionInput n, double distance)
    {
        double y = p.Alignment + NoteMovement.YFromScroll(distance, n.YOffset, p.Driven, p.BeatsPerSecond, n.Scroll, p.Wave);
        if (p.Custom != 0) return y + NoteMovement.CustomBoost(distance, n.BoostTime, n.BoostDistance);
        return n.BoostTime == 0 ? y - n.BoostDistance : y - n.BoostDistance
            + n.BoostDistance * Math.Pow(Math.Clamp((n.BoostTime - distance) / n.BoostTime, 0, 1), 3);
    }
}
