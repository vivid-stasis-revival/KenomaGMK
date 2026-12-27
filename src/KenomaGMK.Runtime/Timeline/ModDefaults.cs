using KenomaGMK.Core;

namespace KenomaGMK.Runtime.Timeline;

/// <summary>原版与 CGMK 的协议初值及已知滤镜下限。对象定义覆盖由调用方在全局轨道上应用。</summary>
public static class ModDefaults
{
    /// <summary>Custom 烟花的两个全局颜色通道在首次写入前都为白色。</summary>
    public static double Initial(string name, int proxy, double scroll, bool custom, IReadOnlyDictionary<string, double>? overrides = null)
    {
        if (proxy == -1 && custom && name is "scfw_star_col" or "scfw_burst_col") return 16777215;
        return proxy == -1 && overrides != null && overrides.TryGetValue(name, out var value) ? value : Default(name, proxy, scroll);
    }

    /// <summary>两个 GameMaker 滤镜在非正数值下把画面绘为黑色，预览沿用 0.01 的保护阈值。</summary>
    public static double VisibleValue(string name, double value) =>
        name is "fx_underwater" or "fx_chroma_distort" ? Math.Max(.01, value) : value;

    /// <summary>
    /// 尚无事件时该 mod 的初值。回退优先级：自定义图片 → 自定义文本 → 逐轨道特例 → 名称表；
    /// 这些数值来自原版初始化，改动会让第一条 tween 的起点漂移。
    /// </summary>
    /// <param name="name">轨道名。</param>
    /// <param name="proxy">目标 proxy 编号。</param>
    /// <param name="scroll">工程滚动倍率。</param>
    /// <returns>事件首次写入前的初始值。</returns>
    public static double Default(string name, int proxy, double scroll = 3)
    {
        if (name.StartsWith("img", StringComparison.Ordinal) && VspImages.TryMod(name, out var kind, out _))
        {
            return VspImages.Default(kind);
        }
        if (name.StartsWith("text", StringComparison.Ordinal) && TextCues.TryMod(name, out var textKind, out var textId))
        {
            return TextCues.Default(textKind, textId == "");
        }
        if (name == "scrollspeed")
        {
            return scroll;
        }
        if (name.StartsWith("scrollind", StringComparison.Ordinal))
        {
            return 1;
        }
        if (name.StartsWith("notealpind", StringComparison.Ordinal))
        {
            return 1;
        }
        if (name.StartsWith("boost_timeind", StringComparison.Ordinal))
        {
            // 300 是原版 boost_time 的毫秒初值，逐轨道分量与全局项同值。
            return 300;
        }
        if (name.StartsWith("twr", StringComparison.Ordinal) && name.Length == 4 && name[3] is >= '1' and <= '4')
        {
            return .4;
        }
        return name switch
        {
            // 16777215 是 0xFFFFFF 白色；Base/Custom proxy 的 pra 都默认为 0（Custom Create 的初始化循环执行时 proxyCount 尚为 0）。
            "df_sideline_alpha" => 1,
            "df_grid_col" => 16777215,
            "playspeed" or "starspd_multiplier" or "startrans_alpha" or "starchgcol_alpha" => 1,
            "starchgcol_up_rgb" or "starchgcol_down_rgb" => 16777215,
            "przm" or "przmb" or "przmc" or "przx" or "przy" or "velocity" or "notealp" or "uialpha" or "bgalph" or "holdoverlayalpha" or "noteoverlayalp" => 1,
            "pra" => proxy >= 0 ? 0 : 1,
            "fxdist1" or "fxdist2" => 100,
            "parttimer" => 2,
            "fx_posterize" => 32,
            "fx_particleglow" => .5,
            "fx_underwater" or "fx_chroma_distort" => .01,
            "particle_alpha" or "pburstspeed" => 1,
            "plaudite_jacket" => 11,
            "fx_contrast" or "fx_red_intensity" or "fx_hue_saturation" or "fx_colorise_col_alpha" or "sinp" or "tanp" or "rotdir" => 1,
            "ditortedBG_col_rgb" or "fx_colorise_col_rgb" => 16777215,
            "set_slash_col" or "lr_slash_color" or "lr_slash_col" => 16777215,
            "cosp" or "lr_slash_close_time" or "slash_anycol_close_time" => 1,
            "fx_crt_tube" => .2,
            "fx_crt_scanline" => .75,
            "fx_crt_chromatic" or "fx_crt_bleeding" => .1,
            "fx_crt_distortion" => .07,
            "boost_time" => 300,
            "shxs" or "shys" => .2,
            "shxp" or "shyp" => 10,
            "prtrD" => 320,
            "prct" => .08,
            "prcl" or "prcr" => .35,
            "drawuntil" => double.MaxValue,
            "drawstop" => -double.MaxValue,
            _ => 0
        };
    }

    /// <summary>按原版实时运行时初值填充全局 mod 字典并叠加对象覆盖。</summary>
    public static void InitializeNativeGlobals(IDictionary<string, double> global, double scrollSpeed,
        IReadOnlyDictionary<string, double>? overrides = null)
    {
        global.Clear();
        foreach (string key in ModCatalog.GlobalNames) global[key] = 0;
        global["scrollspeed"] = scrollSpeed;
        global["velocity"] = global["notealp"] = global["uialpha"] = global["fx_contrast"] = global["pburstspeed"] = 1;
        // o_noteoverlay.Draw uses full opacity until a chart supplies this control.
        global["scorealph"] = global["holdoverlayalpha"] = global["noteoverlayalp"] = global["bgalph"] = 1;
        global["rainbow"] = -1;
        global["hide_combo"] = 0;
        global["boost_time"] = 300;
        global["drawuntil"] = double.PositiveInfinity;
        global["fx_particleglow"] = .5;
        for (int lane = 0; lane < 8; lane++)
        {
            global["scrollind" + lane] = 1;
            global["notealpind" + lane] = 1;
        }
        if (overrides != null)
            foreach (var pair in overrides)
                global[pair.Key] = pair.Value;
    }

    /// <summary>按原版实时运行时初值填充单个 proxy mod 字典。</summary>
    public static void InitializeNativeProxy(IDictionary<string, double> proxy)
    {
        proxy.Clear();
        foreach (string name in ModCatalog.GlobalNames) proxy[name] = 0;
        proxy["przm"] = proxy["przmb"] = proxy["przmc"] = proxy["przx"] = proxy["przy"] = 1;
        proxy["prct"] = .08;
        proxy["prcl"] = proxy["prcr"] = .35;
        proxy["shxs"] = proxy["shys"] = .2;
        proxy["shxp"] = proxy["shyp"] = 10;
    }
}
