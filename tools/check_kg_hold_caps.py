"""用宿主自带 stopmotion 皮肤，验证改造后的 KG 在原始逻辑 Y 上选择正确的长押端帽。"""
import argparse
import json
import os
from pathlib import Path
import subprocess
import tempfile


def main():
    parser=argparse.ArgumentParser(description=__doc__)
    parser.add_argument("dll",type=Path,help="可以运行且带有 NotesExact 资源包的 KG 程序集")
    args=parser.parse_args()
    with tempfile.TemporaryDirectory() as tmp:
        folder=Path(tmp)
        (folder/"TEST.vsc").write_text("0,3,0,b:120\n1000,2,1,1250\n")
        (folder/"TEST.vsm").write_text("!obj:obj_custom_gimmick\n!proxies:0\n0,0,linear,1,1,changeskin,-1\n")
        (folder/"TEST_cgmk_config.json").write_text('{"ENABLE_SKIN_CHANGE":true}')
        spec={"Version":1,"Title":"Hold cap regression","Chart":"TEST.vsc","Gimmick":"TEST.vsm",
              "Bpm":120,"Profile":"core","RoomPreset":"none","GameUiEnabled":False,"RenderWidth":320,
              "Notes":True,"PostProcessing":False}
        project=folder/"fixture.sgv.json"
        project.write_text(json.dumps(spec))
        # 蓝色端帽的实心角是 (0,148,255)。只检查两种来源精灵确实有区别的位置。
        for time,rows in [("0.9",{45:False,51:True,114:True,120:False}),("1.1",{105:False,111:True})]:
            frame=folder/(time+".ppm")
            subprocess.run(["dotnet",args.dll.resolve(),"--snapshot",project,"--scene","--time",time,"--out",frame],
                           env=dict(os.environ,KG_RUST_ENGINE="off",KG_RUST_BRIDGE="off"),check=True)
            magic,shape,limit,pixels=frame.read_bytes().split(b"\n",3)
            if (magic,shape,limit)!=(b"P6",b"320 180",b"255") or len(pixels)!=320*180*3:
                raise ValueError("预期 320×180 RGB8 PPM")
            for y,ink in rows.items():
                for x in (139,158):
                    at=(320*y+x)*3
                    rgb=tuple(pixels[at:at+3])
                    if (rgb==(0,148,255))!=ink:
                        raise ValueError(f"长押端帽错误 t={time} 像素=({x},{y}) RGB={rgb}")
    print("stopmotion: unpressed and pressed cap pixels passed")


if __name__=="__main__":
    main()
