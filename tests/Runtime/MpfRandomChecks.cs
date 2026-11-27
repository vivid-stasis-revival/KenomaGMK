using KenomaGMK.Runtime.Mpf;

/// <summary>两个脚本共享显式 seed，变量刷新保留随机序列并严格执行整数区间限制。</summary>
internal static class MpfRandomChecks
{
    internal static void Run()
    {
        int notices=0;
        var stream=new MpfRandomStream(()=>notices++);
        var a=new MpfScriptLanguage.Context(stream);
        var b=new MpfScriptLanguage.Context(stream);
        MpfScriptLanguage.Parse("::Main::\nrandom_set_seed(123); var a=random(2);").Run(a,"main");
        a.Reset();
        MpfScriptLanguage.Parse("::Main::\nvar b=irandom(9); var e=ease(\"linear\",3,5,0.25);").Run(b,"main");
        var expected=new Random(123);
        _=expected.NextDouble();
        if(!Equals(b.Variables["b"],(double)expected.Next(10)) || !Equals(b.Variables["e"],3.5d) || notices!=1)
            throw new InvalidDataException("跨脚本随机数或缓动函数不一致。");
        try
        {
            MpfScriptLanguage.Parse("::Main::\nvar b=irandom(-1);").Run(b,"main");
        }
        catch(InvalidDataException)
        {
            Console.WriteLine("PASS MPF random streams and easing");
            return;
        }
        throw new InvalidDataException("负整数上限未被拒绝。");
    }
}
