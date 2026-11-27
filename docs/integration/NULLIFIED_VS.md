# NullifiedVS 接入

补丁以 ReVS 工作树为基线，其 HEAD 为 `0df45b725b07d9b6aff675c64cd2cd26273aa279`。该工作树含尚未提交的 LiveMpf、CustomGimmickPlayback、移动项目和 MSBuild 集成文件。在纯 HEAD 克隆上实测缺少这些文件。请从包含这批开发改动的同版源码应用；完整补丁只携带引擎迁移差异。

## 引入固定版本

将 KenomaGMK 的可访问 Git 仓库添加到宿主的 `ThirdParty/KenomaGMK`，将宿主记录的 gitlink 固定在包含本补丁、引擎源文件、Shader 产物及 Rust crate 的同一提交。首次登记可在宿主根目录运行下列命令，`$KENOMA_REPOSITORY` 为团队自己的远端或本地仓库地址。

```sh
git submodule add "$KENOMA_REPOSITORY" ThirdParty/KenomaGMK
```

已登记该 Submodule 的宿主检出后运行 `git submodule update --init --recursive`。

## 应用和构建

在 ReVS 根目录应用一次完整补丁。

```sh
git apply ThirdParty/KenomaGMK/docs/integration/nvs-complete.patch
```

`nvs-complete.patch` 修改 39 个宿主文件，包含桌面、移动项目的公共引用、NVS 宿主适配器、旧 KG 引用移除和相应测试。模块补丁仅用于逐项审查。

```sh
dotnet build src/NullifiedVS/NullifiedVS.csproj -c Debug
dotnet run --project tests/GameplayChecks -- Assets/Original/Charts
dotnet run --project tests/EffectChecks -- Assets/Original/Charts effect-coverage.json
```

NVS 构建前的 AtlasPack 需要宿主自己的 Assets 目录。实测桌面构建打包 3077 张纹理为 618 页。GameplayChecks 通过 121 项，EffectChecks 在 274 张含 Mod 的真实谱面上覆盖 29 个对象，同时通过 35 项 fixture 检查。独立产物已运行 `--version`，同时核对程序集元数据、deps 和输出文件以确认移除 KuroakiGimmick.dll。验证数据和许可受限的游戏素材由宿主提供。见[运行时审计](../RUNTIME_AUDIT.md)与[渲染验证](../GRAPHICS_AUDIT.md)。

## 调用边界

桌面项目、测试与 mobile/shared/Game.props 通过共同的 MSBuild props 获取引擎项目和各自需要的 NuGet 包。旧的相邻 KG 路径、独立 C# 链接和预编译 KG DLL 引用从构建路径移除。Runtime 与 Graphics 管理自制谱轨道和可重放状态，RhythmSession 继续提供判定、输入、当前分数和设备操作。SDL 后端接收宿主设备，绘制到宿主指定目标。

VsbChartReader 接收公共 VSB 解码器的记录，继续暴露原有 VsbChart、浮点原始值、源偏移及尾部数据。真实 VSB 验证见[解析审计](../CORE_AUDIT.md)。移动端编译范围与设备状态见[平台状态](../PLATFORMS.md)。

## 完整补丁复验

在独立工作树应用整份补丁后，对全部 39 个结果文件与集成副本作逐字节比较。另在不带现成 bin/obj 的宿主副本应用同一补丁，从源码还原依赖、构建 Debug 并运行上述诊断。该次构建 0 个错误、2 个 SDL3.Core.cs 原有的可空性警告，版本命令输出 `v0.2.1 [0df45b72]`。离线维护工具从宿主 Assets 或 `KENOMA_DECLARATION_ASSETS` 读取声明包。
