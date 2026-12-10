"""用未迁与已迁 NVS 工作树比较两个真实自制谱在固定时间点的公开命令。"""
import argparse
import json
import os
from pathlib import Path
import shutil
import subprocess
import tempfile
import xml.etree.ElementTree as ET

parser = argparse.ArgumentParser(description=__doc__)
parser.add_argument("original", type=Path, help="未迁移的 NVS 根目录")
parser.add_argument("adapted", type=Path, help="已接入的 NVS 根目录")
parser.add_argument("samples", type=Path, help="KG Samples 目录")
parser.add_argument("original_kg", type=Path, help="原始 KG 程序集输出目录")
parser.add_argument("--dotnet", default="dotnet")
args = parser.parse_args()


def capture(host, temporary, original):
    temporary.mkdir()
    project = ET.Element("Project", Sdk="Microsoft.NET.Sdk")
    properties = ET.SubElement(project, "PropertyGroup")
    for key, value in {"OutputType": "Exe", "TargetFramework": "net10.0",
                       "ImplicitUsings": "enable", "Nullable": "enable"}.items():
        ET.SubElement(properties, key).text = value
    items = ET.SubElement(project, "ItemGroup")
    for name in ("Gameplay", "RhythmRendering"):
        ET.SubElement(items, "Compile", Include=str(host.resolve() / "src/NullifiedVS" / name / "**/*.cs"))
    old_project = host / "tests/GameplayChecks/GameplayChecks.csproj"
    if old_project.exists():
        for entry in ET.parse(old_project).getroot().findall("Import"):
            ET.SubElement(project, "Import", Project=str((old_project.parent / entry.attrib["Project"]).resolve()))
    else:
        ET.SubElement(project, "Import", Project=str((host / "integrations/KuroakiRuntime.props").resolve()))
    ET.ElementTree(project).write(temporary / "Capture.csproj", encoding="utf-8")
    shutil.copyfile(Path(__file__).with_name("Program.cs"), temporary / "Program.cs")
    env = {**os.environ, "KG_RUST_ENGINE": "off", "MSBUILDDISABLENODEREUSE": "1"}
    extra = [f"-p:KuroakiRuntimeDir={args.original_kg.resolve()}"] if original else []
    subprocess.run([args.dotnet, "build", "-m:1", "-p:UseSharedCompilation=false", "-p:NuGetAudit=false", *extra],
                   check=True, cwd=temporary, env=env)
    output = temporary / "frames.json"
    subprocess.run([args.dotnet, str(temporary / "bin/Debug/net10.0/Capture.dll"), str(args.samples.resolve()), str(output)],
                   check=True, cwd=temporary, env=env)
    return json.loads(output.read_bytes())


with tempfile.TemporaryDirectory() as tmp:
    root = Path(tmp)
    expected = capture(args.original, root / "original", True)
    actual = capture(args.adapted, root / "adapted", False)
    if len(expected) != 16 or len(actual) != len(expected):
        raise SystemExit(f"场景数不同或缺少输入：{len(expected)}, {len(actual)}")
    for first, second in zip(expected, actual):
        if first != second:
            keys = [key for key in first if first[key] != second.get(key)]
            raise SystemExit(f"{first['sample']} {first['ms']} ms 字段不同：{keys}")
    print("16 个时间点的全部指定字段一致。")
