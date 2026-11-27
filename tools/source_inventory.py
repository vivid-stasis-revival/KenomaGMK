"""对指定工作树中参与维护的源码和构建输入建立内容指纹，不复制游戏素材。"""
import hashlib
from pathlib import Path
import subprocess
import sys

extensions = set(".cs .csproj .sln .rs .toml .lock .props .targets .sh .ps1 .yml .yaml .metal .vert .frag .hlsl .glsl .spv .dksh .metallib .c .cpp .h .swift .kt .java .json".split())
for root_name in sys.argv[1:]:
    root = Path(root_name).resolve()
    paths = subprocess.check_output(["git", "-C", root, "ls-files", "-co", "--exclude-standard", "-z"]).decode().split("\0")
    for name in sorted(set(paths)):
        path = root / name
        if not path.is_file() or path.suffix.lower() not in extensions:
            continue
        if any(part in {"obj", "bin", "dist", "artifacts", "target", ".cache"} for part in Path(name).parts):
            continue
        print(root.name, name, path.stat().st_size, hashlib.file_digest(path.open("rb"), "sha256").hexdigest(), sep="\t")
