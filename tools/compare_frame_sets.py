"""比较同一宿主版本、编码器配置与后端下的确定性 PNG 文件集合。"""
import argparse
import hashlib
import json
from pathlib import Path


def inspect(directory):
    """只读取当前目录的 PNG；禁止空目录让比较意外通过。"""
    result = {p.name: hashlib.sha256(p.read_bytes()).hexdigest() for p in sorted(directory.glob("*.png"))}
    if not result:
        raise ValueError(f"没有 PNG: {directory}")
    return result


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("baseline", type=Path)
    parser.add_argument("actual", type=Path)
    args = parser.parse_args()
    baseline, actual = inspect(args.baseline), inspect(args.actual)
    for key in sorted(baseline.keys() | actual.keys()):
        if baseline.get(key) != actual.get(key):
            raise SystemExit(f"PNG 不一致: {key} ({baseline.get(key)} / {actual.get(key)})")
    print(json.dumps(actual, indent=2))
