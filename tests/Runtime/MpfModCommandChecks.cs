using KenomaGMK.Core;
using KenomaGMK.Runtime.Mpf;

/// <summary>从 MPF 参数验证回调的拍秒转换、源顺序和起始拍 BPM。</summary>
internal static class MpfModCommandChecks
{
    internal static void Run()
    {
        var bpm=new BpmMap(new Chart(),120,100);
        var events=new List<MpfCallback>();
        var writes=new List<(string Name,int Proxy,double Value)>();
        var queue=new MpfSchedule(MpfWriteOrder.Activation,1e-9,false,Easings.Eval,(n,p,v,_)=>writes.Add((n,p,v)),events.Add);
        var commands=new MpfModCommands(bpm,2,queue,(n,p,v)=>writes.Add((n,p,v)),(_,_,_)=>12,false);
        var frame=new MpfFrame(12,.2,"main",true);
        if(!commands.TryInvoke("get_mod_val",["m",1d],frame,out double value) || value!=12)
            throw new InvalidDataException("get_mod_val 未读取当前宿主数据。");
        commands.TryInvoke("call_callback_mod_at",["pulse",2d,1d,4d,7d],frame,out _);
        commands.TryInvoke("tween_mod_val_at",["a",2d,2d,"linear",0d,1d,1d],frame,out _);
        commands.TryInvoke("set_mod_val_at",["b",2d,9d],frame,out _);
        queue.Advance(1.6,3);
        if(events.Single()!=new MpfCallback("pulse",1.1,.5,4,7,0) || writes[0]!=("b",-1,9d) ||
            writes[1].Proxy!=1 || Math.Abs(writes[1].Value-.5)>1e-12)
            throw new InvalidDataException("同 tick 回调与轨道写入不一致。");
        Console.WriteLine("PASS MPF 轨道指令与定时回调");
    }
}
