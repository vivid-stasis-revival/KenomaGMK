# Kuroaki/Gimmick 接入

完整补丁基于 KG `79b6bcf9557ea3750358c78d23ed98702b85b666`。已在此提交的干净克隆检查补丁可用性，也在独立的源工作树副本中实际应用并验证内容。

## 引入固定版本

将 KenomaGMK 的可访问 Git 仓库添加到宿主的 `ThirdParty/KenomaGMK`，将宿主记录的 gitlink 固定在包含本补丁、引擎源文件、Shader 产物及 Rust crate 的同一提交。首次登记可在宿主根目录运行下列命令，`$KENOMA_REPOSITORY` 为团队自己的远端或本地仓库地址。

```sh
git submodule add "$KENOMA_REPOSITORY" ThirdParty/KenomaGMK
```

已登记该 Submodule 的宿主检出后运行 `git submodule update --init --recursive`。

## 应用和构建

在 KG 根目录应用一次完整补丁。

```sh
git apply ThirdParty/KenomaGMK/docs/integration/kg-complete.patch
```

`kg-complete.patch` 修改 58 个宿主文件，包含桌面项目、NuGet 锁文件、移动共用 props 和宿主调用点。目录中的按模块补丁供审查历史差异；完整补丁已经包含其最终效果。

```sh
dotnet build KuroakiGimmick.csproj -c Debug
dotnet run --no-build --project KuroakiGimmick.csproj -c Debug -- --mpf-test
```

在独立副本中，七组宿主诊断共 185 项通过。桌面项目与 `platform/mobile/Kuroaki.Mobile.props` 使用相对于宿主的 ProjectReference；移动端打包依赖各自的 SDK、workload 和宿主 SDL 原生输入。各平台的构建及设备验证记录见[平台状态](../PLATFORMS.md)。

## 调用边界

KG 的编辑器、Session、音频策略、导出与窗口循环继续调用原有入口。解析器的托管分支经 EngineChartAdapter 映射编辑器模型，保留 extra 字典及源顺序。共用 MPF、CustomTimeline、图像/字幕姿态、原生加速桥和 SDL 管线在引擎项目内编译。原版对象特有的绘制、宿主资源解析和计分模拟仍有调用方。详见 [Core 差分](../CORE_AUDIT.md)、[运行时验证](../RUNTIME_AUDIT.md)与[帧和 GPU 验证](../GRAPHICS_AUDIT.md)。

KG 源目录中的旧 MpfScriptLanguage 和 MpfLanguageChecks 已由项目排除，可从已切换的宿主删除。宿主 API 的薄包装保留原有签名，编辑器和诊断程序继续引用这些类型。原生加速启用方法、Rust 目标、离线 Shader 生成与运行测试命令见[引擎说明](../../README.md)。

## 完整补丁复验

在独立工作树应用整份补丁后，对全部 58 个结果文件与集成副本作逐字节比较。另在不带现成 bin/obj 的宿主副本应用同一补丁，从源码还原依赖、构建 Debug 并运行上述诊断。该次构建 0 个警告、0 个错误，185 项 MPF 检查通过。另从该副本的 rust/kenoma-native 源码离线构建 Release 动态库，使用真实动态库运行 --rust-engine-test，VSC、VSM、BPM 及诊断烟雾检查通过。
