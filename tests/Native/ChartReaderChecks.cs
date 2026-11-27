using KenomaGMK.Native;

internal static class ChartReaderChecks
{
    // 输入同时覆盖紧凑音符记录、对象扩展 ID、FF 尾部、UTF-16 VSM 与 BPM 锚点。
    internal static void Run(bool requireNative)
    {
        var temp = Directory.CreateTempSubdirectory();
        try
        {
            string vsc = Path.Combine(temp.FullName, "ENCORE.vsc");
            string vsm = Path.ChangeExtension(vsc, ".vsm");
            string vsb = Path.ChangeExtension(vsc, ".vsb");
            File.WriteAllText(vsc, "0,3,0,b:120\n500,0,0\n500,0,0\n");
            File.WriteAllText(vsm, "!obj:obj_probe\r0:2:1,1,linear,_,1,prx,-1\r", System.Text.Encoding.Unicode);
            using (var output = new BinaryWriter(File.Create(vsb)))
            {
                output.Write(new byte[] { 86,83,67,1,0,0xe0,0xe5 });
                output.Write("obj_probe\0"u8);
                output.Write(new byte[] { 0xe2,0xe9 });
                output.Write(0f); output.Write(1f); output.Write((byte)1);
                output.Write(0f); output.Write(1f); output.Write((byte)129); output.Write((sbyte)-1);
                output.Write(new byte[] { 0xe3,0xe1,0xff,0x84 });
            }

            var modes = requireNative ? Enum.GetValues<ChartEngineMode>() : [ChartEngineMode.Managed, ChartEngineMode.Auto];
            foreach (var mode in modes)
            {
                var reader = new ChartReader(mode);
                var chart = reader.LoadVsc(vsc);
                if (chart.Notes.Count != 3 || reader.CreateBpm(chart, 120, 25).Time(1) != .525)
                    throw new Exception($"VSC/BPM {mode}");
                reader.ReplaceMods(chart,vsm);
                if (chart.Mods.Count != 3 || chart.Mods[^1].Beat != 2 || chart.Mods[0].From != 573613)
                    throw new Exception($"VSM {mode}");
                reader.ReplaceModsText(chart,"mpf\n1,3,fn","fixture");
                if (chart.Mods.Count != 0 || chart.PerFrame.Single().Function != "fn")
                    throw new Exception($"内存 VSM {mode}");
                var binary = reader.LoadVsb(vsb, obj => obj == "obj_probe" ? ["track"] : []);
                if (binary.Mods.Single().Name != "track" || binary.BinaryPayloadLength != new FileInfo(vsb).Length - 1)
                    throw new Exception($"VSB {mode}");
            }
            // 多块文件使用托管的逐块对象 ID 注册，Auto 保留回退。
            File.WriteAllBytes(vsb,[86,83,67,1,0,0xe0,0xe1,0xe0,0xe1,0xff]);
            if (new ChartReader().LoadVsb(vsb).BinaryPayloadLength != 10) throw new Exception("多块 VSB 回退");
            Console.WriteLine($"谱面解析与 BPM 通过 {modes.Length} 种模式");
        }
        finally { temp.Delete(true); }
    }
}
