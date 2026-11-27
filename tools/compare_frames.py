"""按相对路径和 RGBA8 像素严格比较两组 PNG/PPM，打印不匹配帧的第一个像素。"""
import argparse
import sys
from pathlib import Path

from PIL import Image, ImageChops


def inventory(folder):
    return {
        path.relative_to(folder): path
        for path in folder.rglob("*")
        if path.is_file() and path.suffix.lower() in {".png", ".ppm"}
    }


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("reference", type=Path)
    parser.add_argument("actual", type=Path)
    args = parser.parse_args()
    expected, actual = inventory(args.reference), inventory(args.actual)
    if not expected:
        parser.error("参考目录没有 PNG 或 PPM")
    failed = False
    for name in sorted(expected.keys() | actual.keys()):
        if name not in expected or name not in actual:
            print(name, "缺少对应帧", file=sys.stderr)
            failed = True
            continue
        with Image.open(expected[name]) as left, Image.open(actual[name]) as right:
            if left.size != right.size:
                print(name, left.size, right.size, file=sys.stderr)
                failed = True
                continue
            a, b = left.convert("RGBA"), right.convert("RGBA")
            # RGBA 的 getbbox 默认可能只查看 alpha；逐通道检查，同时保留透明像素的 RGB。
            delta = ImageChops.difference(a, b)
            bounds = [box for band in delta.split() if (box := band.getbbox())]
            if bounds:
                y = min(box[1] for box in bounds)
                x = next(i for i in range(a.width) if a.getpixel((i, y)) != b.getpixel((i, y)))
                print(name, (x, y), a.getpixel((x, y)), b.getpixel((x, y)), file=sys.stderr)
                failed = True
    if failed:
        return 1
    print(f"{len(expected)} 帧的全部 RGBA8 像素一致")
    return 0


if __name__ == "__main__":
    sys.exit(main())
