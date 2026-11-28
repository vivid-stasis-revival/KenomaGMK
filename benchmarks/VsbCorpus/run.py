"""用两个宿主工作树和同一语料比较原始、引擎以及适配后的内存 VSB 读取。"""
import argparse
import os
from pathlib import Path
import shutil
import subprocess
import tempfile
import xml.etree.ElementTree as ET

parser = argparse.ArgumentParser(description=__doc__)
parser.add_argument("original", type=Path)
parser.add_argument("adapted", type=Path)
parser.add_argument("corpus", type=Path)
parser.add_argument("--dotnet", default="dotnet")
args = parser.parse_args()

here = Path(__file__).resolve().parent
with tempfile.TemporaryDirectory() as directory:
    work = Path(directory)
    project = ET.Element("Project", Sdk="Microsoft.NET.Sdk")
    properties = ET.SubElement(project, "PropertyGroup")
    for key, value in {"OutputType": "Exe", "TargetFramework": "net10.0",
                       "ImplicitUsings": "enable", "Nullable": "enable"}.items():
        ET.SubElement(properties, key).text = value
    items = ET.SubElement(project, "ItemGroup")
    ET.SubElement(items, "ProjectReference", Include=str(here.parents[1] / "src/KenomaGMK.Core/KenomaGMK.Core.csproj"))
    for name in ["VsbChart", "VsbChartReader"]:
        relative = Path("src/NullifiedVS/Gameplay") / (name + ".cs")
        source = (args.original / relative).read_text()
        (work / relative.name).write_text(source.replace("namespace NullifiedVS.Gameplay;", "namespace Baseline;"))
        ET.SubElement(items, "Compile", Include=str((args.adapted / relative).resolve()))
    ET.ElementTree(project).write(work / "Corpus.csproj", encoding="utf-8")
    shutil.copyfile(here / "Program.cs", work / "Program.cs")
    subprocess.run([args.dotnet, "run", "-c", "Release", "-p:NuGetAudit=false", "-p:UseSharedCompilation=false", "--", str(args.corpus.resolve())],
                   cwd=work, check=True, env={**os.environ, "DOTNET_TieredCompilation": "0"})
