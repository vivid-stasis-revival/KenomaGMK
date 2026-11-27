"""交替启动两个 NVS 副本，以同条件比较完整 --verify-gpu 进程耗时。"""
import argparse
import json
import statistics
import subprocess
import tempfile
import time
from pathlib import Path


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("baseline", type=Path, help="具有 Assets 和已构建 Debug 应用的原始 NVS 副本")
    parser.add_argument("integrated", type=Path, help="具有相同资源的集成副本")
    args = parser.parse_args()
    roots = {"baseline": args.baseline.resolve(), "integrated": args.integrated.resolve()}
    times = {key: [] for key in roots}
    with tempfile.TemporaryDirectory() as tmp:
        for round_index in range(5):
            order = list(roots)
            if round_index % 2:
                order.reverse()
            for key in order:
                root = roots[key]
                command = ["dotnet", root / "src/NullifiedVS/bin/Debug/net10.0/NullifiedVS.dll",
                           "--verify-gpu", "--hidden", "--mute", "--assets", root / "Assets",
                           "--output", Path(tmp) / key]
                start = time.perf_counter()
                result = subprocess.run(command, check=True, capture_output=True, text=True)
                elapsed = time.perf_counter() - start
                if "GPU effect checks: 52 passed" not in result.stdout:
                    raise RuntimeError(result.stdout + result.stderr)
                if round_index:
                    times[key].append(elapsed)
    print(json.dumps({"seconds": times, "median": {k: statistics.median(v) for k,v in times.items()}}, indent=2))


if __name__ == "__main__":
    main()
