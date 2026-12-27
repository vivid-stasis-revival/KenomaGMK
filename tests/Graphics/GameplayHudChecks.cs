using System;
using Hud = KenomaGMK.Graphics.Scene.GameplayHudLayout;

static class GameplayHudChecks
{
    public static void Run()
    {
        static void Check(bool ok, string name)
        {
            if (!ok) throw new InvalidOperationException("Gameplay HUD: " + name);
        }

        Check(Hud.Score == new Hud.ScoreSlot(0,259,2,290,1) &&
              Hud.ExScore == new Hud.ScoreSlot(2,259,18,295,19), "score slots");
        Check(Hud.Whole(102.5) == "102" && Hud.Whole(103.5) == "104", "round to even");
        Check(Hud.Combo(double.PositiveInfinity) == new Hud.ComboPose(11,1,23), "no prior hit");
        Check(Hud.Combo(0) == new Hud.ComboPose(14,4,26) && Hud.Combo(.5).ModernY == 11.09375f,
            "combo bounce uses seconds and out-quint");
        Check(Hud.DustOffset(37) == 24.5, "combo dust offset");
        Check(Hud.Judgement(0,0,10,false,false) == new Hud.JudgementPose("sp_judgements_2",1,160,34,1.125f),
            "countdown offset and modern scale");
        Check(Hud.Judgement(4,0,0,true,false) == new Hud.JudgementPose("sp_judgements",5,160,27,1),
            "classic position pop");
        Check(Hud.Judgement(2,.25,0,false,true) == new Hud.JudgementPose("sp_judgements",3,160,24,1.00390625f),
            "legacy art keeps modern scale tween");
        Check(Hud.Judgement(1,.5,0,true,false).Y == 24 && Hud.Judgement(1,.5,0,false,false).Scale == 1,
            "half-second settling");
        Check(Hud.TextAlpha(2) == 1 && Hud.TextAlpha(2.125) == .25 && Hud.TextAlpha(3) == 0, "fade");
        Check(Hud.Text(0,4000) == "A.CRITICAL 4000" && Hud.TextRgb(0) == 0xFFA100 &&
              Hud.TextRgb(4) == 0xFF0000, "judgement label and RGB");
        Console.WriteLine("PASS GameplayHudChecks");
    }
}
