// 预先读入相同语料，计时不含磁盘 I/O；每轮轮换三个实现的测量顺序。
using System.Diagnostics;

var inputs = Directory.GetFiles(args.Single(), "*.vsb", SearchOption.AllDirectories)
    .Order(StringComparer.Ordinal)
    .Select(File.ReadAllBytes)
    .ToArray();

var readers = new (string Name, Func<byte[], int> Parse)[]
{
    ("原NVS", bytes => Baseline.VsbChartReader.Read(bytes).Notes.Count),
    ("CoreRaw", bytes => KenomaGMK.Core.VsbReader.ReadRaw(bytes).Notes.Count),
    ("NVS适配", bytes => NullifiedVS.Gameplay.VsbChartReader.Read(bytes).Notes.Count)
};

for (int round = 0; round < 12; round++)
{
    for (int index = 0; index < readers.Length; index++)
    {
        var reader = readers[(index + round) % readers.Length];
        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();

        long before = GC.GetAllocatedBytesForCurrentThread();
        var timer = Stopwatch.StartNew();
        long notes = 0;
        foreach (var bytes in inputs) notes += reader.Parse(bytes);
        timer.Stop();
        long allocated = GC.GetAllocatedBytesForCurrentThread() - before;

        // 前三轮仅预热，不参与统计。每批总数可用于检查各实现是否解码了同一批谱面。
        if (round >= 3)
            Console.WriteLine($"{round} {reader.Name} {timer.Elapsed.TotalMilliseconds:F1} ms {allocated / 1048576.0:F2} MiB {notes} notes");
    }
}
