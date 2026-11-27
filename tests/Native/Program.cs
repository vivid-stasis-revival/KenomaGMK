using KenomaGMK.Native;

// 对照两种 boost、负拍、长条头尾、反向滚动以及零时长过渡。
if (args.Contains("--require-native") && !NoteMotion.NativeAvailable)
    throw new Exception("测试要求真实 Rust 动态库。");
var inputs = Enumerable.Range(0, 4096).Select(i => new MotionInput(i-1000, i-500, i%5-2, 4, 10, i%7==0 ? 0 : 128, i%10)).ToArray();
var managed = new MotionOutput[inputs.Length];
var accelerated = new MotionOutput[inputs.Length];
foreach (uint custom in new uint[] { 0, 1 })
{
    var parameters = new MotionParameters(-1.5, 3, 2, 2.5, -17, 33, custom);
    NoteMotion.Evaluate(parameters, inputs, managed, false);
    NoteMotion.Evaluate(parameters, inputs, accelerated);
    for (int i = 0; i < inputs.Length; i++)
    {
        var a = managed[i];
        var b = accelerated[i];
        if (!(Math.Abs(a.Y-b.Y) < 1e-8 && Math.Abs(a.EndY-b.EndY) < 1e-8 && Math.Abs(a.XOffset-b.XOffset) < 1e-8))
            throw new Exception($"差分不匹配 {custom}/{i}");
    }
}
Console.WriteLine($"8192 motion comparisons passed; native={NoteMotion.NativeAvailable}");

// 同刻片段按声明顺序覆盖。在同一快照上来回查询，不应改变求值结果。
TrackRange[] tracks = [new(0, 2, -2), new(2, 0, 7)];
TrackSegment[] segments = [new(2, 0, 1, 0, 0), new(2, 2, 4, 8, TrackSnapshot.EaseId("inQuad"))];
foreach (bool preferNative in new[]{false, true})
{
    using var snapshot = new TrackSnapshot(tracks, segments, preferNative);
    var frame = new double[2];
    foreach (var (time, expected) in new[]{(3d,5d),(9,8),(double.NaN,-2),(2,4),(1,-2)})
    {
        snapshot.Evaluate(time, frame);
        if (frame[0] != expected || frame[1] != 7) throw new Exception("轨道快照回退或同刻求值错误。");
    }
}
ChartReaderChecks.Run(args.Contains("--require-native"));
