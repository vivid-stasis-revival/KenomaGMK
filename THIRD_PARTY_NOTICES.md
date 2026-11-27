# 来源与许可

KG 托管读取、缓动、MPF、剧情、几何、原生计算和移植测试来自 Kuroaki/Gimmick，使用原项目 WTFPL v2，原文见 licenses/KuroakiGimmick-LICENSE。Rust ABI 保留原入口标识以便原公式、基准和布局对照。

NVS 的二进制记录语义、判定门控、帧描述和 Proxy shader 源于本地 NullifiedVS 工作树。源项目 THIRD_PARTY_NOTICES.md 保留游戏内容权属；该文件没有为整个 NVS 工作树授予新许可证。本项目没有为 NVS 派生代码另行授权。原版图像、字体、音乐、对白素材包和商业谱面未纳入仓库。

SDL3 GPU P/Invoke 结构依据 SDL_gpu.h 与 SDL3-CS 的 C ABI 整理，当前绑定是提取后的子集。SDL3-CS 原声明见 licenses/SDL3-CS-LICENSE。SPIRV-Cross 是离线构建 MSL/HLSL 使用的工具，其许可见 licenses/SPIRV-Cross-LICENSE。使用 DXC 与 glslc 时由构建机提供编译器。

macOS ARM64 的 SDL_shadercross 动态库来自 libsdl-org/SDL_shadercross 的 1ff05bec，静态链接 SPIRV-Cross 57e4efcc，不包含 DXC。两项依赖的许可分别位于 licenses/SDL_shadercross-LICENSE 和 licenses/SPIRV-Cross-LICENSE。

Windows 包含相应架构的 SDL_shadercross、SPIRV-Cross 和 Microsoft DirectX Shader Compiler (2026-02-20)。DXC 的发行许可见 licenses/LICENSE-MS.txt、LICENSE-MIT.txt、LICENSE-LLVM.txt。iOS 的原生库静态链接 SPIRV-Cross，由应用的 SDL3 提供 SDL 符号。
