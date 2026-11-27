# Shader 文件与绑定对照

在仓库根目录运行以下命令。两个输入均为只读工作树，输出目录可另选。扫描包括 Git 忽略的本地文件以及工程的构建产物，不同检出的统计会变化。

    python3 tools/inventory_shaders.py /path/to/KuroakiGimmick /path/to/ReVS docs/shaders

|清单|本次数据|读取方式|
|---|---:|---|
|[files.tsv](files.tsv)|8,092 个路径，KG 1,483，NVS 6,609|工程、研究与工具链参考、既有构建产物分别标记。含 GLSL、MSL、SPIR-V 以及 GameMaker 导出的 HLSL11 二进制。|
|[bindings.tsv](bindings.tsv)|4,054 种字节内容，120 种在双方出现|按 SHA-256 关联文件。文本列出可识别的 uniform 名和显式绑定。SPIR-V 列出 OpEntryPoint 阶段与 OpDecorate 的描述符集和槽。|
|[native-aliases.tsv](native-aliases.tsv)|43 个逻辑标识、75 条映射|以 KG manifest 的实际路径及 NVS Native/catalog.json 为依据。保留每个别名的多个来源路径。NVS offset 以 vec4 槽计，KG v1 包中 Offset 以字节计。|
|[embedded.tsv](embedded.tsv)|14 个 KG C# shader 文本或生成器文件|按宿主源码路径、行号和文件哈希定位嵌入或拼接的 shader。生成后的变体还应以 baker 输出为准。|

仓库仅收录文件名、摘要与绑定元数据。输入分类中 241 条为工程文件、5,464 条为研究或工具链参考、2,387 条为构建缓存或产物。相同字节仍须核对来源、授权与组装上下文，尤其要区分着色器工具链自己的测试向量和游戏需要的程序。

**绑定口径。** 文本匹配不会执行预处理、展开宏或反射 HLSL/Metal 二进制。未声明显式槽的 GameMaker GLSL 以宿主翻译器生成的槽或实际包为准。目录中缺少的 .kgsp/.kgms 由实际桌面 baker 在临时位置生成验证，故不出现在上述原工作树路径清单。非着色器文件中的动态生成逻辑需联合审阅。Rust gpu.rs 的 create_shader 从资源路径读取 Metal 或 SPIR-V。

**合并边界。** KG manifest 与 NVS 编译目录声明的原始源码哈希对应 51 条，22 条只有单方声明。两条 OLDTV Composite 映射同名但哈希不同。KG 的适配器在原 uniform 顺序上构造 16 字节槽，NVS 原生 shader 转换还追加 __nativeVertexColor，并为数组保留多个槽。即使源相同，产物 ABI 仍须通过 format、stage、资源槽、入口及 varyings 对照才能复用。KG 移动和 Switch 包均保留完整适配后源码参与身份核对。NVS 原有 native catalog 不使用该文件布局。当前公共 Proxy 管线的构建与设备验证范围见 [图形审计](../GRAPHICS_AUDIT.md)。
