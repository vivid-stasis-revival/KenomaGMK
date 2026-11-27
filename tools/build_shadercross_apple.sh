#!/usr/bin/env bash
# 从锁定的上游源码构建 Apple 平台的 shadercross；开发工具仅在此步骤使用。
set -euo pipefail
rid=${1:?usage: build_shadercross_apple.sh osx-arm64|osx-x64|ios-arm64}
: "${SHADERCROSS_SOURCE:?SDL_shadercross 源码目录}" "${SPIRVCROSS_SOURCE:?SPIRV-Cross 源码目录}" "${SDL_INCLUDE_DIR:?包含 SDL3/SDL.h 的目录}"
case "$rid" in
    ios-arm64) sdk=iphoneos; arch=arm64; minimum=-miphoneos-version-min=15.0 ;;
    osx-arm64) sdk=macosx; arch=arm64; minimum=-mmacosx-version-min=12.0 ;;
    osx-x64) sdk=macosx; arch=x86_64; minimum=-mmacosx-version-min=12.0 ;;
    *) echo "不支持的目标 $rid" >&2; exit 2 ;;
esac
root=$(cd "$(dirname "$0")/.." && pwd)
out="$root/runtimes/$rid/native"
work=$(mktemp -d)
trap 'rm -rf "$work"' EXIT
sdkroot=$(xcrun --sdk "$sdk" --show-sdk-path)
cmake -S "$SPIRVCROSS_SOURCE" -B "$work/build" -DCMAKE_BUILD_TYPE=Release \
  -DCMAKE_OSX_ARCHITECTURES="$arch" -DCMAKE_OSX_SYSROOT="$sdkroot" -DCMAKE_CXX_FLAGS="$minimum" \
  -DSPIRV_CROSS_CLI=OFF -DSPIRV_CROSS_ENABLE_TESTS=OFF -DSPIRV_CROSS_SHARED=OFF
cmake --build "$work/build" --target spirv-cross-c --parallel
xcrun --sdk "$sdk" clang -arch "$arch" -isysroot "$sdkroot" "$minimum" -O2 -fPIC \
  -I"$SHADERCROSS_SOURCE/include" -I"$SDL_INCLUDE_DIR" -I"$SPIRVCROSS_SOURCE" \
  -c "$SHADERCROSS_SOURCE/src/SDL_shadercross.c" -o "$work/cross.o"
mkdir -p "$out"
if [[ "$sdk" == iphoneos ]]; then
    xcrun libtool -static -o "$out/libkenoma_shadercross.a" "$work/cross.o" "$work/build/"*.a
else
    : "${SDL_LIBRARY_DIR:?指定目标架构的 SDL3 动态库目录}"
    file="$out/libSDL3_shadercross.dylib"
    xcrun clang++ -arch "$arch" "$minimum" -dynamiclib "$work/cross.o" "$work/build/"*.a \
      -L"$SDL_LIBRARY_DIR" -lSDL3 -install_name @rpath/libSDL3_shadercross.dylib -o "$file"
    sdl=$(otool -L "$file" | awk '/libSDL3[.]/ {print $1; exit}')
    install_name_tool -change "$sdl" @loader_path/libSDL3.dylib "$file"
    codesign --force --sign - "$file"
fi
