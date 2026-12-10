"""离线构建 Vulkan Proxy 管线，验证产物绑定及阶段后原子替换。"""
import argparse
import hashlib
import json
import os
from pathlib import Path
import struct
import subprocess
from tempfile import TemporaryDirectory

ROOT = Path(__file__).resolve().parents[1] / "assets/shaders"
STAGES = {"vert": (0, set()), "frag": (4, {(2, 0), (3, 0)})}
FLAGS = ["--target-env=vulkan1.0", "-O"]


def digest(data):
    return hashlib.sha256(data).hexdigest()


def validate(data, stage, expected_bindings=None):
    """读取 SPIR-V 的入口、DescriptorSet 和 Binding 装饰。"""
    words = struct.unpack(f"<{len(data)//4}I", data)
    if len(words) < 5 or words[0] != 0x07230203:
        raise ValueError("SPIR-V header")
    entries, sets, bindings = [], {}, {}
    pos = 5
    while pos < len(words):
        size, op = divmod(words[pos], 65536)
        if size == 0 or pos + size > len(words):
            raise ValueError("SPIR-V instruction length")
        args = words[pos+1:pos+size]
        if op == 15:
            entries.append(args[0])
        if op == 71 and args[1] in (33, 34):
            (bindings if args[1] == 33 else sets)[args[0]] = args[2]
        pos += size
    model, expected = STAGES[stage]
    if expected_bindings is not None:
        expected = expected_bindings
    if entries != [model] or sets.keys() != bindings.keys() or {(s, bindings[k]) for k, s in sets.items()} != expected:
        raise ValueError(f"unexpected {stage} resource layout")


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--check", action="store_true", help="无需编译器即可检查已入库的产物")
    args = parser.parse_args()
    directory = ROOT / "compiled"
    manifest = directory / "proxy.json"
    prior = json.loads(manifest.read_text()) if manifest.exists() else {}
    compiler = os.environ.get("GLSLC", "glslc")
    version = prior.get("compiler") if args.check else subprocess.check_output([compiler, "--version"], text=True)
    result = {"compiler": version, "flags": FLAGS, "stages": {}}
    directory.mkdir(exist_ok=True)
    with TemporaryDirectory(dir=directory) as tmp:
        for key_name, program, stage, expected in [
            ("vert", "proxy", "vert", None),
            ("frag", "proxy", "frag", None),
            ("fullscreen.vert", "fullscreen", "vert", None),
            ("firework_cutout.frag", "firework_cutout", "frag", {(2, 0), (2, 1)}),
            ("firework_composite.frag", "firework_composite", "frag", {(2, 0), (3, 0)}),
            ("proxy_projective.vert", "proxy_projective", "vert", {(1, 0)}),
        ]:
            source = ROOT / "source" / f"{program}.{stage}"
            target = directory / (source.name + ".spv")
            extra = (source.parent / "firework.glsl").read_bytes() if program.startswith("firework_") else b""
            key = digest(source.read_bytes() + extra + json.dumps([version, FLAGS, stage]).encode())
            previous = prior.get("stages", {}).get(key_name, {})
            if previous.get("key") != key or not target.exists() or digest(target.read_bytes()) != previous.get("sha256"):
                if args.check:
                    raise ValueError(f"stale shader: {target.name}")
                dest = Path(tmp) / target.name
                subprocess.run([compiler, *FLAGS, source, "-o", dest], check=True)
            else:
                dest = target
            data = dest.read_bytes()
            validate(data, stage, expected)
            result["stages"][key_name] = {"key": key, "sha256": digest(data)}
        if args.check and result != prior:
            raise ValueError("stale manifest")
        if result != prior or any(Path(tmp).iterdir()):
            for item in Path(tmp).iterdir():
                item.replace(directory / item.name)
            stage_manifest = Path(tmp) / manifest.name
            stage_manifest.write_text(json.dumps(result, indent=2) + "\n")
            stage_manifest.replace(manifest)


if __name__ == "__main__":
    main()
