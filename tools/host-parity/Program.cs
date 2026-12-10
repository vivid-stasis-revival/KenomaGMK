using KenomaGMK.Graphics.Scene;
using KenomaGMK.Runtime.Timeline;
using KuroakiGimmick.Core;
using NullifiedVS.Gameplay;
using NullifiedVS.RhythmRendering;

if(args is ["--native-state",var projectFile,var secondsText,var output])
{
    var project=System.Text.Json.JsonSerializer.Deserialize<ViewerProject>(File.ReadAllText(projectFile))
        ?? throw new InvalidDataException(projectFile);
    double t=double.Parse(secondsText,System.Globalization.CultureInfo.InvariantCulture);
    var kgSession=new Session(project,projectFile);
    var input=project.Chart ?? throw new InvalidDataException("Native state probe needs a chart path.");
    var game=new RhythmSession(TextChartReader.Load(input),project.Bpm);
    var nvs=new NativeEffectTimeline(game,5,Path.GetFileNameWithoutExtension(input),
        new NativeEffectContext(SongId:project.NativeSongId,SongName:project.SongName,TrueEnding:false,
            DisablePause:false,ObscureInfo:false,InBetweenspace:false));
    var f=nvs.Evaluate(t*1000,seek:true);
    var kg=kgSession.Timeline;
    var keys=kg.Tracks.Keys.Where(k=>k.Proxy<0).Select(k=>k.Name).Concat(f.Globals.Keys).Distinct().Order();
    var pairs=keys.Select(key=>new{key,kg=kg.Get(key,t),nvs=f.Value(key)}).ToArray();
    var result=new{time=t,kgBeat=kg.Bpm.Beat(t),nvsBeat=f.Beat,pairs,
        rooms=f.RoomLayers.Select(l=>new{l.Name,l.Depth,l.Sprite,l.Alpha,l.Frame,l.Offset.X,l.Offset.Y}),
        multiply=f.Sprites.Where(s=>s.Stage=="multiply").Select(s=>new{s.Sprite,s.Frame,s.Alpha,s.Position.X,s.Position.Y}),
        post=f.PostPasses.Select(p=>new{p.Shader,p.Uniforms}),errors=kgSession.Chart.Diagnostics.Where(d=>d.Error)};
    File.WriteAllText(output,System.Text.Json.JsonSerializer.Serialize(result,new System.Text.Json.JsonSerializerOptions{
        NumberHandling=System.Text.Json.Serialization.JsonNumberHandling.AllowNamedFloatingPointLiterals}));
    return;
}

string root=Directory.CreateTempSubdirectory("kenoma-both-hosts-").FullName;
try
{
    string chartPath=Path.Combine(root,"ENCORE.vsc"), mods=Path.Combine(root,"ENCORE.vsm");
    File.WriteAllText(chartPath,"12000,0,0\n");
    File.WriteAllText(mods,"""
        !obj:obj_custom_gimmick
        !proxies:1
        0,4,linear,0,1,cover2,-1
        0,0,linear,16711680,65280,sc_firework_color,-1
        0.5,0,linear,2,75,sc_firework,-1
        1,0,linear,2,2,pburstleft,-1
        3,0,linear,1,1,pburstright,-1
        1,0,linear,1,1,slash_anycol,-1
        0,0,linear,16711680,16711680,set_slash_col,-1
        mpf
        0,8,wave
        """);
    Directory.CreateDirectory(Path.Combine(root,"cmpf"));
    File.WriteAllText(Path.Combine(root,"cmpf","GLOBAL.wave.vsmpf"),"""
        ::Init::
        var ticks = 0;
        ::Main::
        ticks += 1;
        set_mod_val("cover1", ticks / 1000);
        """);
    var source=HostCharts.LoadVsc(chartPath);
    HostCharts.ReplaceMods(source,mods);
    var kg=HostTimeline.Create(source,new ViewerProject{Chart=chartPath,Gimmick=mods,Bpm=120,ScrollSpeed=2,Profile="core"},12);
    var game=new RhythmSession(TextChartReader.Load(chartPath),120);
    var nvs=new NativeEffectTimeline(game,5,"ENCORE");
    int steps=0,lines=0,fireSprites=0,burstCount=0;
    var consumed=new HashSet<long>();
    double last=0;
    // 60 Hz, paused samples, two-step playback, backward seek and replaying the same interval.
    var ticks=Enumerable.Range(0,121).Concat(new[]{120,120}).Concat(Enumerable.Range(1,30).Select(n=>120+2*n))
        .Concat(Enumerable.Range(15,76)).Concat(new[]{45,90,150,150}).ToArray();
    foreach(int tick in ticks)
    {
        double t=tick/60d, ms=t*1000;
        var f=nvs.Evaluate(ms,seek:t<last,frameDeltaMs:Math.Max(0,t-last)*1000);
        void Near(double a,double b,string key)
        {if(!double.IsFinite(a)||!double.IsFinite(b)||Math.Abs(a-b)>1e-7)throw new InvalidDataException($"{key}@{tick}: KG={a:R}, NVS={b:R}");}
        Near(kg.Bpm.Beat(t),f.Beat,"beat");
        foreach(string key in new[]{"cover1","cover2","set_slash_col"})Near(kg.Get(key,t),nvs.Value(key),key);
        if(tick==60 && kg.Get("cover1",t)<=0)throw new InvalidDataException("MPF path was not active");
        List<NativeLineCommand> expected=[];
        CustomGimmickEmitter.AppendSlashes(t,kg.Callbacks,kg.SlashSpans,at=>kg.Get("set_slash_col",at),expected);
        if(!expected.SequenceEqual(f.Lines))throw new InvalidDataException($"slash commands at {tick}");
        var fw=CustomGimmickEmitter.FireworkBatches(t,kg.Fireworks,kg.CustomFireworkColor);
        if(fw.Count!=f.Fireworks.Count)throw new InvalidDataException($"firework groups at {tick}");
        for(int i=0;i<fw.Count;i++)
        {
            if(fw[i].Rgb!=f.Fireworks[i].Rgb||!fw[i].Sprites.SequenceEqual(f.Fireworks[i].Sprites))
                throw new InvalidDataException($"firework commands at {tick}");
            fireSprites+=fw[i].Sprites.Count;
        }
        var newBursts=f.ParticleBursts.Where(b=>consumed.Add(b.Id)).ToArray();
        int expectedBursts = new[]{.5,1.5}.Count(at=>last<at && at<=t);
        if(newBursts.Length!=expectedBursts)throw new InvalidDataException($"Unexpected impulse count at {tick}");
        foreach(var burst in newBursts)
        {
            double born=burst.TimeMs/1000;
            var baked=kg.Particles.Where(p=>p.Burst && p.Time==born && p.FollowPower).ToArray();
            if(baked.Length!=2*(burst.Left+burst.Right)||burst.SourceOrder is not {} seed)
                throw new InvalidDataException($"Missing group/seed at {tick}");
            for(int i=0;i<baked.Length;i++)
            {
                var live=KenomaGMK.Runtime.Particles.AmbientDust.SideBirth(born,seed,i/2,i%2,burst.Left>0,burst.Speed,kg.Get("rainbow",born));
                if(live.X!=baked[i].X||live.Y!=baked[i].Y||live.Vx!=baked[i].Vx||live.Frame!=baked[i].Frame)
                    throw new InvalidDataException($"Different side impulse seed/initial state at {tick} child={i}, order={seed} speed={burst.Speed}: live {live}; baked {string.Join("; ",baked.Select(p=>p.ToString()))}");
            }
            burstCount++;
        }
        last=t;steps++;lines+=expected.Count;
    }
    if(lines==0||fireSprites==0||burstCount==0||source.Diagnostics.Any(d=>d.Error))throw new InvalidDataException("Incomplete fixture");
    Console.WriteLine($"PASS host differential: {steps} timeline/MPF/beat samples, {lines} lines, {fireSprites} firework sprites, {burstCount} distinct chart bursts, pause/variable delta/reverse seek");
}
finally {Directory.Delete(root,true);}
