using KenomaGMK.Runtime.Mpf;

/// <summary>用可观察的日志函数核对区间、暂停、回退重算与离线执行。</summary>
internal sealed class MpfPlaybackChecks : IMpfHost
{
    int writes, committed;
    public double BeatAt(double seconds) => seconds * 60;
    public void ResetSimulation() => writes = 0;
    public object? Invoke(string script, MpfFrame frame, MpfScriptLanguage.Context context, string function, object?[] args)
    {
        if (function != "write_log") throw new NotSupportedException(function);
        writes++;
        if (frame.AllowExternalEffects) committed++;
        return null;
    }
    public void EndTick(MpfFrame frame) { }
    public void ReportError(string script, MpfFrame frame, Exception error) => throw error;

    internal static void Run()
    {
        var source = MpfScriptLanguage.Parse("::Init::\nwrite_log(0);\n::Main::\nwrite_log(1);\n::Finish::\nwrite_log(2);");
        var programs = new Dictionary<string, MpfScriptLanguage> { ["s"] = source };
        MpfRange[] ranges = [new("s", 0, 3), new("s", 4, 6)];
        foreach (bool live in new[] { true, false })
        {
            var host = new MpfPlaybackChecks();
            var player = new MpfPlayback(programs, ranges, host, live);
            void Check(int w, int c)
            {
                if (host.writes != w || host.committed != (live ? c : 0))
                    throw new InvalidDataException($"Unexpected writes {host.writes}/{host.committed}");
            }
            player.Update(0);
            Check(0, 0);
            player.Update(3 / 60d);
            Check(4, 4);
            player.Update(3 / 60d);
            Check(4, 4);
            player.Seek(1 / 60d);
            Check(2, 4);
            player.Update(5 / 60d);
            Check(6, 6);
            player.Seek(6 / 60d);
            Check(7, 6);
            player.Reset();
            player.Update(1 / 60d);
            Check(2, 8);
        }
        Console.WriteLine("PASS MPF playback: 14 state checks");
    }
}
