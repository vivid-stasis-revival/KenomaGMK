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

    [LibraryImport("kenoma_native", EntryPoint = "kg_core_motion_indexed")]
    private static partial int Indexed(MotionParameters* parameters, NoteRuntimeData* notes, nuint noteCount,
        uint* indices, nuint count, MotionInput* lanes, nuint laneCount, double scrollTime, MotionOutput* outputs);

    /// <summary>首次访问时探测原生库和 ABI，探测结果在当前进程内复用。</summary>
    public static bool NativeAvailable { get; } = Probe();

    private static bool Probe()
    {
        try
        {
            return Version() == 0x00010000
                && Batch(null, null, 0, null) == -1
                && Indexed(null, null, 0, null, 0, null, 0, 0, null) == -1;
        }
        catch (Exception error) when (error is DllNotFoundException or EntryPointNotFoundException or BadImageFormatException)
        { return false; }
    }

    /// <summary>按输入顺序覆盖输出的前 inputs.Length 个槽。原生库不可用时执行托管公式。非重叠缓冲区可跨线程并行使用。</summary>
    public static void Evaluate(MotionParameters parameters, ReadOnlySpan<MotionInput> inputs, Span<MotionOutput> outputs,
        bool preferNative = true) =>
        Evaluate(parameters, inputs, outputs, preferNative ? ChartEngineMode.Auto : ChartEngineMode.Managed);

    /// <summary>按指定引擎策略批量计算已归一化的音符运动。</summary>
    public static void Evaluate(MotionParameters parameters, ReadOnlySpan<MotionInput> inputs, Span<MotionOutput> outputs,
        ChartEngineMode mode)
    {
        if (outputs.Length < inputs.Length) throw new ArgumentException("输出缓冲区过短。", nameof(outputs));
        if (MemoryMarshal.AsBytes(inputs).Overlaps(MemoryMarshal.AsBytes(outputs)))
            throw new ArgumentException("输入和输出内存重叠。", nameof(outputs));
        if (mode == ChartEngineMode.Required && !NativeAvailable)
            throw new InvalidOperationException("Kenoma native library is unavailable for required motion evaluation.");

        if (mode != ChartEngineMode.Managed && NativeAvailable)
        {
            fixed (MotionInput* source = inputs)
            fixed (MotionOutput* destination = outputs)
                if (Batch(&parameters, source, (nuint)inputs.Length, destination) != 0)
                    throw new InvalidOperationException("音符批处理失败。");
            if (mode == ChartEngineMode.Verify) VerifyBatch(parameters, inputs, outputs);
            return;
        }
        EvaluateManaged(parameters, inputs, outputs);
    }

    /// <summary>按轨道输入数组与可见音符索引批量求值音符运动；避免调用方在托管侧展开每个音符的输入。</summary>
    public static void EvaluateIndexed(MotionParameters parameters, ReadOnlySpan<NoteRuntimeData> notes,
        ReadOnlySpan<uint> indices, ReadOnlySpan<MotionInput> lanes, double scrollTime, Span<MotionOutput> outputs,
        ChartEngineMode mode = ChartEngineMode.Auto)
    {
        if (outputs.Length < indices.Length) throw new ArgumentException("输出缓冲区过短。", nameof(outputs));
        var outputBytes = MemoryMarshal.AsBytes(outputs);
        if (MemoryMarshal.AsBytes(notes).Overlaps(outputBytes)
            || MemoryMarshal.AsBytes(indices).Overlaps(outputBytes)
            || MemoryMarshal.AsBytes(lanes).Overlaps(outputBytes))
            throw new ArgumentException("输入和输出内存重叠。", nameof(outputs));
        if (mode == ChartEngineMode.Required && !NativeAvailable)
            throw new InvalidOperationException("Kenoma native library is unavailable for required indexed motion evaluation.");

        if (mode != ChartEngineMode.Managed && NativeAvailable)
        {
            fixed (NoteRuntimeData* notePtr = notes)
            fixed (uint* indexPtr = indices)
            fixed (MotionInput* lanePtr = lanes)
            fixed (MotionOutput* destination = outputs)
            {
                int rc = Indexed(&parameters, notePtr, (nuint)notes.Length, indexPtr, (nuint)indices.Length,
                    lanePtr, (nuint)lanes.Length, scrollTime, destination);
                if (rc == -2) throw new ArgumentOutOfRangeException(nameof(indices), "音符或轨道索引越界。");
                if (rc != 0) throw new InvalidOperationException($"索引音符批处理失败 ({rc})。");
            }
            if (mode == ChartEngineMode.Verify) VerifyIndexed(parameters, notes, indices, lanes, scrollTime, outputs);
            return;
        }
        EvaluateIndexedManaged(parameters, notes, indices, lanes, scrollTime, outputs);
    }

    private static void EvaluateManaged(MotionParameters parameters, ReadOnlySpan<MotionInput> inputs, Span<MotionOutput> outputs)
    {
        for (int i = 0; i < inputs.Length; i++)
            outputs[i] = EvaluateOne(parameters, inputs[i]);
    }

    private static void EvaluateIndexedManaged(MotionParameters parameters, ReadOnlySpan<NoteRuntimeData> notes,
        ReadOnlySpan<uint> indices, ReadOnlySpan<MotionInput> lanes, double scrollTime, Span<MotionOutput> outputs)
    {
        for (int i = 0; i < indices.Length; i++)
        {
            uint index = indices[i];
            if (index >= (uint)notes.Length) throw new ArgumentOutOfRangeException(nameof(indices), "音符索引越界。");
            var note = notes[(int)index];
            if (note.Lane >= (uint)lanes.Length) throw new ArgumentOutOfRangeException(nameof(notes), "音符轨道索引越界。");
        }
        for (int i = 0; i < indices.Length; i++)
        {
            var note = notes[(int)indices[i]];
            var input = lanes[(int)note.Lane] with
            {
                Distance = (note.Time - scrollTime) * 1000,
                EndDistance = (note.End - scrollTime) * 1000
            };
            outputs[i] = EvaluateOne(parameters, input);
        }
    }

    private static MotionOutput EvaluateOne(MotionParameters parameters, MotionInput n) =>
        new(NoteMovement.XFromValues(parameters.Beat, n.Distance, n.XOffset, parameters.BeatMotion),
            Y(parameters, n, n.Distance),
            Y(parameters, n, n.EndDistance));

    private static void VerifyBatch(MotionParameters parameters, ReadOnlySpan<MotionInput> inputs, ReadOnlySpan<MotionOutput> actual)
    {
        for (int i = 0; i < inputs.Length; i++)
            AssertClose(EvaluateOne(parameters, inputs[i]), actual[i], i, "motion");
    }

    private static void VerifyIndexed(MotionParameters parameters, ReadOnlySpan<NoteRuntimeData> notes,
        ReadOnlySpan<uint> indices, ReadOnlySpan<MotionInput> lanes, double scrollTime, ReadOnlySpan<MotionOutput> actual)
    {
        for (int i = 0; i < indices.Length; i++)
        {
            var note = notes[(int)indices[i]];
            var input = lanes[(int)note.Lane] with
            {
                Distance = (note.Time - scrollTime) * 1000,
                EndDistance = (note.End - scrollTime) * 1000
            };
            AssertClose(EvaluateOne(parameters, input), actual[i], i, "indexed motion");
        }
    }

    private static void AssertClose(MotionOutput expected, MotionOutput actual, int index, string label)
    {
        if (!Near(expected.XOffset, actual.XOffset) || !Near(expected.Y, actual.Y) || !Near(expected.EndY, actual.EndY))
            throw new InvalidDataException($"Native {label} mismatch at index {index}: expected=({expected.XOffset:R}, {expected.Y:R}, {expected.EndY:R}) actual=({actual.XOffset:R}, {actual.Y:R}, {actual.EndY:R}).");
    }

    private static bool Near(double a, double b)
    {
        if (a == b || (double.IsNaN(a) && double.IsNaN(b))) return true;
        if (!double.IsFinite(a) || !double.IsFinite(b)) return false;
        return Math.Abs(a - b) <= 1e-8 * Math.Max(1, Math.Max(Math.Abs(a), Math.Abs(b)));
    }

    private static double Y(MotionParameters p, MotionInput n, double distance)
    {
        if (p.Custom != 0) distance -= n.YOffset;
        double y = p.Alignment + NoteMovement.YFromScroll(distance, p.Custom != 0 ? 0 : n.YOffset, p.Driven, p.BeatsPerSecond, n.Scroll, p.Wave);
        return y + (p.Custom != 0
            ? NoteMovement.CustomBoost(distance, n.BoostTime, n.BoostDistance)
            : NoteMovement.BaseBoost(distance, n.BoostTime, n.BoostDistance));
    }
}
