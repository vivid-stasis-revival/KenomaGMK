"""递归对照两份本地工作树的 shader，输出哈希、资源标识、接口位置和打包来源，不复制程序文本。"""
import argparse
from collections import defaultdict
import csv
import hashlib
import json
import os
from pathlib import Path
import re
import struct

EXTENSIONS = set(".frag .vert .comp .geom .tesc .tese .glsl .vsh .fsh .hlsl .metal .wgsl .spv .dxil .dxbc .air .metallib .kgsp .kgms .dksh .mesh .task .rgen .rchit .rmiss .rahit .rint .rcall".split())


def sha(data):
    return hashlib.sha256(data).hexdigest()


def category(path):
    parts = path.parts
    if any(x in parts for x in ("bin","obj","dist","target",".cache","artifacts","capture")):
        return "构建缓存或产物"
    if parts[0] in ("analysis","reference") or "NativeSource" in parts or "reference" in parts or "reference-only" in parts:
        return "研究、工具链或参考"
    return "工程文件"


def declarations(data):
    source = re.sub(r"/\*[\s\S]*?\*/|//[^\r\n]*", "", data.decode("utf8", errors="replace"))
    uniforms = []
    for typ, names in re.findall(r"\buniform\s+(?:(?:lowp|mediump|highp)\s+)?(\w+)\s+([^;{}]+);", source):
        for field in names.split(","):
            token = re.match(r"\s*([A-Za-z_]\w*)(?:\s*\[\s*(\d+)\s*\])?", field)
            if token:
                uniforms.append(typ+" "+token[1]+("["+token[2]+"]" if token[2] else ""))
    slots = re.findall(r"\blayout\s*\(([^()]{1,140})\)", source)
    # 只保留接口位置和标准布局名；不记录表达式或 shader 逻辑。
    binding = [re.sub(r"\s+", "", s) for s in slots if re.fullmatch(r"[\w\s,=]+",s)
               and re.search(r"\b(binding|set|location|std140|std430)\b",s)]
    binding += re.findall(r"\[\[\s*((?:buffer|texture|sampler|attribute|user)\(\w+\))\s*\]\]", source)
    binding += re.findall(r"\bregister\(\s*([tsbu]\d+(?:\s*,\s*space\d+)?)\s*\)", source, re.I)
    return ";".join(dict.fromkeys(uniforms)), ";".join(dict.fromkeys(binding))


def spirv(data):
    if len(data)<20 or len(data)%4 or data[:4]!=b"\x03\x02\x23\x07":
        return "非小端 SPIR-V 二进制"
    words=struct.unpack(f"<{len(data)//4}I",data)
    pos=5
    sets, bindings, entries = {}, {}, []
    while pos<len(words):
        size, op=divmod(words[pos],65536)
        if size<1 or pos+size>len(words):return "指令边界无效"
        args=words[pos+1:pos+size]
        if op==15 and len(args)>=2:entries.append(f"stage={args[0]}")
        if op==71 and len(args)>=3 and args[1] in (33,34):
            (bindings if args[1]==33 else sets)[args[0]]=args[2]
        pos+=size
    return ";".join(entries+[f"set={sets.get(k,'?')},binding={v}" for k,v in sorted(bindings.items())])


def table(directory, name, header, rows):
    with (directory/name).open("w",newline="",encoding="utf8") as f:
        writer=csv.writer(f,delimiter="\t",lineterminator="\n")
        writer.writerow(header)
        writer.writerows(rows)


def main():
    ap=argparse.ArgumentParser(description=__doc__)
    ap.add_argument("kg",type=Path)
    ap.add_argument("nvs",type=Path)
    ap.add_argument("output",type=Path)
    args=ap.parse_args()
    roots={"KG":args.kg.resolve(),"NVS":args.nvs.resolve()}
    files=[]
    contents={}
    owners=defaultdict(set)
    for host,root in roots.items():
        for directory,dirs,names in os.walk(root):
            dirs[:]=sorted(d for d in dirs if d!=".git")
            for name in sorted(names):
                p=Path(directory)/name
                ext=p.suffix.lower()
                exported_d3d = bool(re.fullmatch(r"HLSL\d+_(?:Pixel|Vertex)Data\.bin",name,re.I))
                tool_fixture = "spirv-cross" in str(p).lower() and ext in {".lib",".vk",".multi",".asm"} and "shader" in str(p.parent).lower()
                if not (ext in EXTENSIONS or exported_d3d or tool_fixture) or not p.is_file():continue
                rel=p.relative_to(root)
                data=p.read_bytes()
                h=sha(data)
                files.append((host,category(rel),str(rel),len(data),h))
                owners[h].add(host)
                if h not in contents:
                    if ext==".spv": bindings=("",spirv(data))
                    elif exported_d3d or ext in {".dxil",".dxbc",".air",".metallib",".kgsp",".kgms"}:bindings=("","独立二进制，见对应编译元数据")
                    else:bindings=declarations(data)
                    contents[h]=(ext,*bindings)
    args.output.mkdir(parents=True,exist_ok=True)
    table(args.output,"files.tsv",["宿主","分类","相对路径","字节","SHA256"],sorted(files))
    table(args.output,"bindings.tsv",["SHA256","后缀","相同字节出现于","词法_uniform","接口槽_或_SPIRV反射"],
          ((h,ext,",".join(sorted(owners[h])),uniforms,bindings) for h,(ext,uniforms,bindings) in sorted(contents.items())))

    # runtime 声明的逻辑名称有别于 basename。保持同一 KG 别名映射多个路径的全部记录。
    kg_alias=defaultdict(list)
    for manifest in sorted((roots["KG"]/"Assets/Gimmicks").glob("*/manifest.json")):
        for name,rel in json.loads(manifest.read_text()).get("shaders",{}).items():
            p=manifest.parent/rel
            kg_alias[name].append((str(p.relative_to(roots["KG"])),sha(p.read_bytes()) if p.is_file() else "缺失"))
    custom=roots["KG"]/"Assets/Shaders/custom.frag"
    if custom.is_file():kg_alias["shader_custom_gimmick"].append(("Assets/Shaders/custom.frag",sha(custom.read_bytes())))
    catalog=json.loads((roots["NVS"]/"Assets/Shaders/Native/catalog.json").read_text())
    nvs_alias={s["name"]:s for s in catalog}
    rows=[]
    for name in sorted(kg_alias.keys()|nvs_alias.keys()):
        n=nvs_alias.get(name,{})
        samplers=";".join(n.get("samplers",[]))
        fields=";".join(f'{x["type"]} {x["name"]}@{x["offset"]}x{x["count"]}' for x in n.get("fields",[]))
        for k,kh in kg_alias.get(name,[("","")]):
            nh=n.get("sourceSha256","")
            state=("同源字节，绑定仍需核对" if kh and nh and kh==nh else
                   "别名相同，源码哈希不同" if kh and nh else "单方声明")
            rows.append((name,k,kh,nh,samplers,fields,state))
    table(args.output,"native-aliases.tsv",["标识","KG路径","KG_SHA256","NVS编译目录声明的源码_SHA256","NVS_sampler顺序","NVS_uniform_以vec4槽计","判定"],rows)

    # 在维护的 C#/Rust 源中记录 shader 文本/生成器位置。拼接、条件分支及 Rust include! 须按编译配置复核。
    embedded=[]
    for host,root in roots.items():
        for code_root in ("src","rust","platform","mobile"):
            base=root/code_root
            if not base.exists():continue
            for directory,dirs,names in os.walk(base):
                dirs[:]=sorted(d for d in dirs if d not in {"target","bin","obj",".git"})
                for name in sorted(names):
                    p=Path(directory)/name
                    if p.suffix not in {".cs",".rs"}:continue
                    text=p.read_text(errors="replace")
                    hits=[str(i) for i,line in enumerate(text.splitlines(),1)
                          if re.search(r'#version\s+[0-9]|void\s+main\s*\(|\b(?:vertex|fragment)\s+\w+\s+\w+\s*\(|include_(?:str|bytes)!\([^)]*\.(?:frag|vert|metal|spv)',line)]
                    if hits:embedded.append((host,str(p.relative_to(root)),",".join(hits),sha(p.read_bytes())))
    table(args.output,"embedded.tsv",["宿主","相对路径","文本或生成入口行号","容器源码_SHA256"],sorted(embedded))
    print(f"{len(files)} files, {len(contents)} unique payloads, {len(rows)} alias rows, {len(embedded)} embedded-source files")


if __name__ == "__main__":
    main()
