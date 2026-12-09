using Slot=KenomaGMK.Graphics.Scene.RenderPipeline.Attachment;
using System;
using System.Collections.Generic;
using KenomaGMK.SDL3;

// 故障注入不依赖 GPU 运气：分别在扩容、整体替换和宿主清空旧引用时抛出。
internal static class SurfaceChecks
{
    internal static void Run()
    {
        int next = 0, failAt = 0;
        bool failBeforeRelease = false;
        var live = new HashSet<int>();
        using var surfaces = new SurfaceGroup<int>((_, _) =>
        {
            if (next+1 == failAt) throw new OutOfMemoryException("模拟部分分配失败");
            live.Add(++next);
            return next;
        }, id =>
        {
            if (!live.Remove(id)) throw new Exception("重复释放");
        }, _ =>
        {
            if (failBeforeRelease) throw new InvalidOperationException("模拟提交失败");
        });

        surfaces.Ensure(320, 180, 3);
        surfaces.Ensure(320, 180, 3);
        if (next != 3) throw new Exception("同尺寸错误重建");
        failAt = 6;
        try { surfaces.Ensure(320, 180, 7); throw new Exception("应在扩容时失败"); }
        catch (OutOfMemoryException) { }
        Previous();
        failAt = next + 2;
        try { surfaces.Ensure(640, 360, 3); throw new Exception("应在调整尺寸时失败"); }
        catch (OutOfMemoryException) { }
        Previous();
        failAt = 0;
        failBeforeRelease = true;
        try { surfaces.Ensure(640, 360, 3); throw new Exception("应在宿主释放前失败"); }
        catch (InvalidOperationException) { }
        Previous();
        failBeforeRelease = false;
        surfaces.Ensure(320, 180, 7);
        if (surfaces.Count != 7 || surfaces[2] != 3 || live.Count != 7) throw new Exception("扩容丢失固定槽");
        surfaces.Ensure(640, 360, 3);
        if (live.Count != 3 || surfaces.Width != 640 || surfaces.Height != 360 || live.Contains(1))
            throw new Exception("替换后仍持有旧附件");
        surfaces.Dispose();
        surfaces.Dispose();
        if (live.Count != 0) throw new Exception("有附件泄漏");
        Console.WriteLine("SurfaceGroup: reuse, lazy growth, rollback, retry and disposal passed");

        var released=new HashSet<int>();
        int identity=0;
        using(var frames=new FrameTargets<int>((_,w,h)=>{if(w*9!=h*16)throw new Exception("aspect");return ++identity;},
                   handle=>{if(!released.Add(handle))throw new Exception("double release");}))
        {
            int world=frames[Slot.World], history=frames[Slot.ProxyHistory], mask=frames[Slot.Mask];
            frames.SetApplication(new(640,360));
            if(frames[Slot.World]==world||frames[Slot.ProxyHistory]!=history||frames[Slot.Mask]!=mask||!released.SetEquals([world]))
                throw new Exception("Application resize lost fixed-grid resources or retained old world.");
            int post=frames.ForPass(Slot.PostA,new(1280,720));
            int resized=frames.ForPass(Slot.PostA,new(640,360));
            if(resized==post||!released.Contains(post)||frames[Slot.ProxyHistory]!=history)throw new Exception("Pass grid resize failed.");
        }
        if(released.Count!=identity)throw new Exception("Frame attachments leaked.");
        Console.WriteLine("FrameTargets: source resize, pass grid, stable history/mask, ownership passed");

        void Previous()
        {
            if (!live.SetEquals([1,2,3]) || surfaces.Count != 3 || surfaces.Width != 320 ||
                surfaces.Height != 180 || surfaces[0] != 1 || surfaces[2] != 3)
                throw new Exception("失败后旧附件或其内容身份发生变化");
        }
    }
}
