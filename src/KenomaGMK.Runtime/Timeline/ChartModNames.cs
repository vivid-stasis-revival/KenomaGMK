namespace KenomaGMK.Runtime.Timeline;

/// <summary>已登记且可进入 Custom 轨道/事件求值的基础名字；图片和文本名称另按带 ID 的模式检查。</summary>
public static class ChartModNames
{
    public const string ResetScrollSpeed = "reset_scrollspeed";

    static ChartModNames()
    {
        Supported.UnionWith("fx_inv cosp slash_anycol_close_time lr_slash_close_time lr_slash_col fx_crt fx_crt_tube fx_crt_scanline fx_crt_noise fx_crt_chromatic fx_crt_distortion fx_crt_bleeding fx_crt_sharpness fx_crt_dirt".Split(' '));
        Supported.Add("drawstop");
        Supported.Add("slash_anycol_new");
        Supported.Add("df_grid_col");
        Supported.Add("lr_slash");
        Supported.Add("lr_slash_color");
        foreach (string name in "lr_sides_blue lr_sides_red lr_sides_rev_blue lr_sides_rev_red df_countdown sc_firework sc_firework_color chorus_greenleft_overlay set_resolution".Split(' ')) Supported.Add(name);
        Supported.Add("fx_film");
        foreach (string name in new[] { "fx_twirl", "sg_endblip", "sg_endblip_destroy", "df_sideline2" }) Supported.Add(name);
        Supported.Add("playspeed");
        Supported.Add(ResetScrollSpeed);
        Supported.Add("prtrD");
        Supported.Add("prtrX");
        Supported.Add("prtrY");
        // 谱面侧 HUD 读数开关；隐藏 combo、判定信息及 combo 命中钻尘。
        Supported.Add("hide_combo");
        // Custom Episodes 模组注册的全局 mod：到点在谱面上浮出一段对白（story.json），
        // 不影响判定也不改任何演出参数。value1/value2 用不到，作者写 _ 即可。
        Supported.Add("custom_episode");
        // CGM legacy200: three independent callbacks, only changeskin is config-gated.
        Supported.Add("uimode");
        Supported.Add("bgparticles200");
        Supported.Add("changeskin");
        // freeze 是全局 mod，带 start/end 回调，把音符滚动用的时钟钉在事件起点上；默认 0 = 不冻结
        // （gml_Object_cc_Create_0.gml:153）。展开成闭锁轨道的逻辑在 Timeline 构造函数里。
        Supported.Add("freeze");
        // drawdist 同样是全局 mod，也照常 tween 进 cc.mod_drawdist，但 6767 里只有早已停用的
        // obj_noteNormal 实例池会读它（doVisualYCheck / OptimizedNotePoolingPlaudite，两者都没有调用方）；
        // 实时绘制走 obj_note_rendering，它用的是 drawuntil。cc 的 Create 里连 mod_drawdist 都没初始化，
        // 可见原版自己也读不到。这里登记名字让它别报成未知 mod，效果则如实为零，详见 Timeline 的诊断。
        Supported.Add("drawdist");
        Supported.Add("apocalypse_sidething");
        Supported.Add("astellion_sidething");
        foreach (string name in "fx_edge static df_sideline df_sideline_alpha df_grid_alpha df_grid_top df_grid_bottom unraveling_sidething sides jumpto_beat jumpto_s".Split(' ')) Supported.Add(name);
        foreach (string name in CustomScope.Stars) Supported.Add(name);
        foreach (string name in new[]
        {
            "angelstar_checker_alpha",
            "angelstar_checker_mode",
            "angelstar_checker_set"
        })
        {
            Supported.Add(name);
        }
        foreach (var name in "pburstleft pburstright prsy rotdir ditortedBG_alp ditortedBG_col_rgb BG_ditortScale BG_ditortAmount BG_blurRadius fx_chroma_distort fx_contrast fx_red fx_red_intensity recolor fx_hue_hue fx_hue_saturation fx_colorise_col_rgb fx_colorise_col_alpha fx_colorise_intensity sina sinp sino cosa coso tana tanp tano".Split(' '))
        {
            Supported.Add(name);
        }
        for (int i = 1; i <= 4; i++)
        {
            foreach (string name in new[]
            {
                "twx",
                "twy",
                "twa",
                "twr"
            })
            {
                Supported.Add(name + i);
            }
        }
        for (int i = 0; i < 7; i++)
        {
            foreach (string name in new[]
            {
                "xoffsetind",
                "yoffsetind",
                "boost_timeind",
                "boost_distanceind",
                "notealpind"
            })
            {
                Supported.Add(name + i);
            }
        }
    }

    /// <summary>宿主可按源兼容协议查询已知 mod 集合。</summary>
    public static readonly HashSet<string> Supported = new(("df_whitebg custom_jacket plaudite_jacket pburstspeed plaudite_pburst prx prxb prxc prxd pry pryb pryc pryd prsx pra przm przmb przmc przx przy prrx prry prrz prrzb prct prcb prcl prcr shxs shxp shxa shys shyp shya shct shft shcb shfb shcl shfl shcr shfr scrollspeed noterot velocity spinradius spiny spinx driven beat wave hom boost_distance boost_time yoffset xoffset notealp scrollind0 scrollind1 scrollind2 scrollind3 scrollind4 scrollind5 scrollind6 uialpha drawuntil holdoverlayalpha particle_alpha particlexpower particleypower slash_anycol set_slash_col col_convertion uhnoise vdistort bloom glitchamp glitchoffset barrelabx barrelaby posx posy fx_glow fx_particleglow fx_underwater fx_posterize fx_posterize_vis " + "gray barrel barrel2 hdistort fish vig abx aby aberamp cover1 cover2 cover3 wflash rainbow noteoverlayalp bgalph fxdist1 fxdist2 parttimer").Split(' '));
}
