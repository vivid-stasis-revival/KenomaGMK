using System;
using System.Numerics;
using KenomaGMK.Graphics.Notes;
using KenomaGMK.Graphics.Scene;

internal static class NoteGeometryChecks
{
    internal static void Run()
    {
        foreach (int type in new[] { 1, 7, 8 })
            Check(NoteGeometry.LogicalLane(type, 2) == 6 && NoteGeometry.LaneX(type, 2) == 183 &&
                NoteGeometry.CoveredLanes(type, 2) == (2, 3) && !NoteGeometry.IsChartLane(type, 3), "宽键轨道");
        Check(NoteGeometry.LogicalLane(0, 3) == 3 && NoteGeometry.LaneX(0, 3) == 195, "普通轨道");
        Check(NoteGeometry.IsVerticallyVisible(-25, -25, false) &&
            !NoteGeometry.IsVerticallyVisible(Math.BitDecrement(-25), -26, false) &&
            NoteGeometry.IsVerticallyVisible(205, 205, false) &&
            !NoteGeometry.IsVerticallyVisible(206, Math.BitIncrement(205), false) &&
            NoteGeometry.IsVerticallyVisible(206, 210, true) &&
            NoteGeometry.IsVerticallyVisible(300, -100, false), "裁剪边界与跨屏长条");
        var ordinary = new HoldGeometry(120, 40, false);
        Check(ordinary.Upper == 46 && ordinary.Lower == 120 && ordinary.BodyTop == 50 &&
            ordinary.BodyBottom == 117 && ordinary.BodyLength == 67, "常规长押位置");
        var reversed = new HoldGeometry(30, 90, false);
        Check(reversed.Upper == 30 && reversed.Lower == 96 && reversed.BodyLength == 59, "反向端点");
        var pressed = new HoldGeometry(150, 80, true);
        Check(pressed.Lower == 140 && pressed.Upper == 86 && pressed.BodyBottom == 144 &&
            pressed.BodyLength == 54, "按住时判定线夹取");
        Check(new HoldGeometry(143, 145, true).BodyLength == 0 &&
            new HoldGeometry(100, 94, false).BodyLength == 0, "重合端帽");
        var tall = new HoldGeometry(250, -46, false);
        Check(tall.ClipBody(-8,188,out var y,out var height,out var relY,out var relH) &&
            y == -8 && height == 196 && relY == 28f/283 && relH == 196f/283, "本体裁剪后正确缩放 UV");
        Check(!ordinary.ClipBody(118,200,out _,out _,out _,out _), "视口外不提交本体");
        foreach(var angle in new[]{-450d,-270d,-180d,-90d,0d,90d,180d,270d,360d,
                                   Math.BitDecrement(90d),89.99999999999994})
        {
            var anchor=NoteGeometry.SpriteAnchor(100,50,angle,true);
            Check(anchor.X==100+(((angle%360+450)%360)>=180?1:0) &&
                  anchor.Y==50+(((angle%360+360)%360)>=180?1:0),"原版旋转分组");
        }
        Check(NoteGeometry.SpriteAnchor(1,1,90,false).X==1,"芯片不接受横向补正");
        Check(NoteGeometry.ResolveSpriteY(136.5f,0,1)==136 &&
              NoteGeometry.ResolveSpriteY(20.4f,0,1)==20.4f &&
              NoteGeometry.ResolveSpriteY(136.5f,10,1)==136.5f &&
              NoteGeometry.ResolveSpriteY(136.5f,0,2)==136.5f,"6222 point-sampled note anchor");

        var range=new LayerRange(50,350);
        Check(range.Includes(50)&&!range.Includes(350)&&!range.Includes(49)&&range.Includes(double.NaN),
            "图片边界与历史排除条件");
        var depth=LayerRange.FromDescendingDepth(int.MinValue,300);
        Check(depth.Includes(-300)&&!depth.Includes(-301)&&!depth.Includes(-(double)int.MinValue),
            "深度边界及取负溢出");
        // Track a single crossing pixel: a line between notes and feedback cannot cover an opaque hit,
        // while a genuinely higher-priority decoration is still allowed to cover it.
        static (int pixel,int visits) Crossing(double priority)
        {
            int pixel=0, visits=0;
            PlayfieldLayerBands.Draw(layer=>{
                if(layer==PlayfieldLayerBands.Layer.Rails) pixel=0xFFFFFF;
                if(layer==PlayfieldLayerBands.Layer.Notes) pixel=0xAAAAFF;
                if(layer==PlayfieldLayerBands.Layer.HitFeedback) pixel=0xFFFF00;
            },(low,high)=>{if(new LayerRange(low,high).Includes(priority)) {pixel=0xFFFFFF;visits++;}});
            return (pixel,visits);
        }
        Check(Crossing(360)==(0xFFFF00,1) && Crossing(374.999)==(0xFFFF00,1) &&
            Crossing(375)==(0xFFFFFF,1) && Crossing(390)==(0xFFFFFF,1),"6222 命中反馈深度及半开区间");
        var quad=ImageQuad.Transform(Matrix3x2.CreateScale(4,8)*Matrix3x2.CreateTranslation(10,20));
        Check(quad.TopLeft==new Vector2(8,16)&&quad.BottomRight==new Vector2(12,24)&&
            quad.BottomLeft==new Vector2(8,24)&&quad.TopRight==new Vector2(12,16),"VSP 归一化四角");
        Console.WriteLine("PASS note anchors, hold caps/body/UV and layer composition");
    }

    private static void Check(bool condition,string detail)
    {
        if(!condition)throw new InvalidOperationException(detail);
    }
}
