"""由同一份 SPIR-V 离线生成 Metal 或 Direct3D 资源。"""
import argparse
import ctypes as c
import json
import os
from pathlib import Path
import struct
import subprocess
import tempfile

from build_proxy_shaders import ROOT, STAGES, digest, validate


class CrossCompiler:
    """SPIRV-Cross C ABI；context 持有本次翻译全部临时对象。"""

    def __init__(self, path):
        self.library = c.CDLL(path)
        ptr = c.c_void_p
        out = c.POINTER(ptr)
        self.bind("spvc_context_create", c.c_int, out)
        self.bind("spvc_context_destroy", None, ptr)
        self.bind("spvc_context_get_last_error_string", c.c_char_p, ptr)
        self.bind("spvc_context_parse_spirv", c.c_int, ptr, ptr, c.c_size_t, out)
        self.bind("spvc_context_create_compiler", c.c_int, ptr, c.c_int, ptr, c.c_int, out)
        self.bind("spvc_compiler_create_compiler_options", c.c_int, ptr, out)
        self.bind("spvc_compiler_options_set_uint", c.c_int, ptr, c.c_uint, c.c_uint)
        self.bind("spvc_compiler_install_compiler_options", c.c_int, ptr, ptr)
        self.bind("spvc_compiler_compile", c.c_int, ptr, c.POINTER(c.c_char_p))

    def bind(self, name, result, *args):
        fn = getattr(self.library, name)
        fn.argtypes, fn.restype = args, result

    def translate(self, spirv, platform):
        lib = self.library
        context, ir, compiler, options = (c.c_void_p() for _ in range(4))
        if lib.spvc_context_create(c.byref(context)):
            raise RuntimeError("spvc_context_create failed")

        def check(status):
            if status:
                raise RuntimeError(lib.spvc_context_get_last_error_string(context).decode())

        try:
            data = (c.c_uint32 * (len(spirv)//4)).from_buffer_copy(spirv)
            check(lib.spvc_context_parse_spirv(context, data, len(data), c.byref(ir)))
            metal = platform != "windows"
            check(lib.spvc_context_create_compiler(context, 3 if metal else 2, ir, 1, c.byref(compiler)))
            check(lib.spvc_compiler_create_compiler_options(compiler, c.byref(options)))
            if metal:
                check(lib.spvc_compiler_options_set_uint(options, 0x8000011, 20100))
                check(lib.spvc_compiler_options_set_uint(options, 0x800001f, int(platform == "macos")))
            else:
                check(lib.spvc_compiler_options_set_uint(options, 0x400000d, 60))
            check(lib.spvc_compiler_install_compiler_options(compiler, options))
            source = c.c_char_p()
            check(lib.spvc_compiler_compile(compiler, c.byref(source)))
            return source.value
        finally:
            lib.spvc_context_destroy(context)


def bindings(source, platform, stage):
    """校验 SDL_GPU 在各目标语言中要求的输入布局与资源槽。"""
    if platform == "windows":
        needed = [b"main(", b"TEXCOORD0", b"TEXCOORD1", b"TEXCOORD2"] if stage == "vert" else [
            b"main(", b"register(t0, space2)", b"register(s0, space2)", b"register(b0, space3)"]
    else:
        needed = [b"main0(", b"[[stage_in]]"]
        needed += [b"[[attribute(0)]]", b"[[attribute(1)]]", b"[[attribute(2)]]"] if stage == "vert" else [
            b"[[texture(0)]]", b"[[sampler(0)]]", b"[[buffer(0)]]"]
    for token in needed:
        if token not in source:
            raise ValueError(f"{platform}/{stage}: missing {token!r}")


def validate_binary(data, platform):
    """验证容器类型和 DXIL 数据块的长度，避免错误地将文本当成离线程序。"""
    if platform != "windows":
        if data[:4] != b"MTLB":
            raise ValueError("invalid metallib")
        return
    if len(data) < 32 or data[:4] != b"DXBC":
        raise ValueError("invalid DXIL container")
    length, count = struct.unpack_from("<II", data, 24)
    if length != len(data) or count > (len(data)-32)//4:
        raise ValueError("invalid DXIL header")
    kinds = set()
    for offset in struct.unpack_from(f"<{count}I", data, 32):
        kind, size = struct.unpack_from("<4sI", data, offset)
        if offset+8+size > length:
            raise ValueError("invalid DXIL chunk")
        kinds.add(kind)
    if b"DXIL" not in kinds:
        raise ValueError("missing DXIL program")


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("platform", choices=["macos", "ios", "windows"])
    parser.add_argument("--cross", default=os.getenv("SPIRV_CROSS_LIBRARY"),
                        help="SPIRV-Cross C shared library")
    parser.add_argument("--binary", action="store_true", help="进一步调用 SDK 生成 MetalLib 或 DXIL")
    parser.add_argument("--check", action="store_true", help="核对已生成代码、绑定和输入哈希")
    args = parser.parse_args()
    platform = args.platform
    out = ROOT / "compiled" / platform
    manifest = out / "proxy.json"
    previous = json.loads(manifest.read_text()) if manifest.exists() else {}
    extension = "hlsl" if platform == "windows" else "metal"
    out.mkdir(exist_ok=True)
    if args.check:
        for stage in STAGES:
            spv = (ROOT / "compiled" / f"proxy.{stage}.spv").read_bytes()
            record = previous["stages"][stage]
            if digest(spv) != record["spirv"]:
                raise ValueError(f"{platform}/{stage}: stale SPIR-V")
            source = (out / f"proxy.{stage}.{extension}").read_bytes()
            bindings(source, platform, stage)
            if digest(source) != record["text"]:
                raise ValueError(f"{platform}/{stage}: stale translation")
            if args.binary:
                suffix = "dxil" if platform == "windows" else "metallib"
                data = (out / f"proxy.{stage}.{suffix}").read_bytes()
                validate_binary(data, platform)
                if digest(data) != record.get("binary"):
                    raise ValueError(f"{platform}/{stage}: stale binary")
        return

    if not args.cross:
        parser.error("--cross or SPIRV_CROSS_LIBRARY required")
    cross = CrossCompiler(args.cross)
    result = {"cross_sha256": digest(Path(args.cross).read_bytes()), "stages": {}}
    # 交叉编译选项和 SDK 版本参与缓存身份，切换平台或升级工具会失效。
    generator = digest(Path(__file__).read_bytes())
    version = ""
    if args.binary:
        sdk = "iphoneos" if platform == "ios" else "macosx"
        version_cmd = ([os.getenv("DXC", "dxc"), "--version"] if platform == "windows"
                       else ["xcrun", "-sdk", sdk, "metal", "--version"])
        version = subprocess.check_output(version_cmd, text=True).strip()
        if platform != "windows":
            version += " SDK " + subprocess.check_output(["xcrun", "-sdk", sdk, "--show-sdk-version"], text=True).strip()
    with tempfile.TemporaryDirectory(dir=out) as tmp:
        for stage in STAGES:
            spv = (ROOT / "compiled" / f"proxy.{stage}.spv").read_bytes()
            validate(spv, stage)
            before = previous.get("stages", {}).get(stage, {})
            text_file = out / f"proxy.{stage}.{extension}"
            key = digest(json.dumps([digest(spv), generator, platform, stage, result["cross_sha256"]]).encode())
            if before.get("key") == key and text_file.is_file() and digest(text_file.read_bytes()) == before.get("text"):
                source = text_file.read_bytes()
            else:
                source = cross.translate(spv, platform)
            bindings(source, platform, stage)
            record = {"key": key, "spirv": digest(spv), "text": digest(source)}
            path = Path(tmp) / f"proxy.{stage}.{extension}"
            path.write_bytes(source)
            existing = out / f"proxy.{stage}.{'dxil' if platform == 'windows' else 'metallib'}"
            binary_key = digest(json.dumps([key, version, record["text"]]).encode())
            if args.binary and binary_key == before.get("binary_key") and existing.is_file() and digest(existing.read_bytes()) == before.get("binary"):
                validate_binary(existing.read_bytes(), platform)
                record.update(binary=before["binary"], binary_key=binary_key, compiler=version)
            elif args.binary:
                if platform == "windows":
                    binary = path.with_suffix(".dxil")
                    profile = "vs_6_0" if stage == "vert" else "ps_6_0"
                    subprocess.run([os.getenv("DXC", "dxc"), "-T", profile, "-E", "main",
                                    "-Fo", binary, path], check=True)
                else:
                    sdk = "iphoneos" if platform == "ios" else "macosx"
                    binary = path.with_suffix(".metallib")
                    air = path.with_suffix(".air")
                    subprocess.run(["xcrun", "-sdk", sdk, "metal", "-c", path, "-o", air], check=True)
                    subprocess.run(["xcrun", "-sdk", sdk, "metallib", air, "-o", binary], check=True)
                    air.unlink()
                data = binary.read_bytes()
                validate_binary(data, platform)
                record.update(binary=digest(data), binary_key=binary_key, compiler=version)
            else:
                # 仅重译文本时保留与本次文本完全一致并通过校验的已有二进制。
                before = previous.get("stages", {}).get(stage, {})
                suffix = "dxil" if platform == "windows" else "metallib"
                existing = out / f"proxy.{stage}.{suffix}"
                if before.get("text") == record["text"] and existing.exists():
                    data = existing.read_bytes()
                    if digest(data) == before.get("binary"):
                        validate_binary(data, platform)
                        record.update({k: before[k] for k in ("binary", "binary_key", "compiler") if k in before})
            result["stages"][stage] = record
        # 仅在两个阶段都成功时更新，避免误用旧二进制。
        for stage in STAGES:
            if "binary" not in result["stages"][stage]:
                suffix = "dxil" if platform == "windows" else "metallib"
                stale = out / f"proxy.{stage}.{suffix}"
                stale.unlink(missing_ok=True)
        for f in Path(tmp).iterdir():
            target = out / f.name
            if not target.exists() or target.read_bytes() != f.read_bytes():
                f.replace(target)
        staged = Path(tmp) / manifest.name
        staged.write_text(json.dumps(result, indent=2) + "\n")
        if result != previous:
            staged.replace(manifest)


if __name__ == "__main__":
    main()
