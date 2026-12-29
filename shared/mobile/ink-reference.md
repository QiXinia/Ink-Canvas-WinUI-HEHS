# Windows 书写与 ENB 参考向量

在装有 .NET 11 SDK 的 Windows x64 上从仓库根目录执行以下命令。`--check` 会运行当前生产实现并比较 JSON 内容。确认 Windows 行为有意变更后，用 `--update` 更新三份向量并审查差异。仅更新五种随写风格时，使用 `--update-styles`，其他两份向量仍须通过比较。只有自然风格的旧 Windows 引擎可以检查同一批自然风格输入，工具会明确提示覆盖范围并保留五种风格的样例文件。Android 和鸿蒙的测试可以直接读取 JSON。

```powershell
node tools/check-mobile-ink.mjs --check
node tools/check-mobile-ink.mjs --update-styles
node tools/check-mobile-ink.mjs --update
```

## 回放书写

在 [ink-reference.json](ink-reference.json) 中，`pressure.cases` 和 `pressure.calibrationCases` 的结果均按 `pressure.inputs` 排列。输入的 `null` 表示非有限压力，C# 使用 `NaN` 触发回退。比较校准后的区间和灵敏度，再比较响应曲线。`style.calibration` 为 `null` 时使用默认校准。

每条 `strokes` 用全新的笔迹和指定 `style`，按 `sampleFields` 和原有顺序增加原始采样。每次增加后比较点数 `counts` 和稳定前缀长度 `stable`。比较 `beforeComplete`，再调用一次完笔操作并比较 `points`、`stableAfterComplete` 和 `usesHardwarePressure`。`pointFields` 包括保留压力、最终宽度、毫秒时间、硬件压力标识以及双轴倾角。所用坐标及宽度是画布单位，时间允许小数。保持输入中的重复点、相同时间和逆序时间，便于发现输入去抖、滤波或补点时机的差异。点数、枚举和布尔值应完全相同。几何与时间结果用 `0.002` 的绝对容差，归一化压力用 `0.00001`，以吸收各平台的浮点误差。历史 `.icink` 笔迹直接使用已存的采样和宽度。

### Android

- `board/BoardInput.kt` 的 `finish` 提交前应先冲刷路径缓冲。输入去重比较上一条原始事件，路径生成器产生的点只用于绘制和持久化。保持历史 `Sample.time` 整型输入可读取，新生成的 Modeled 时间需要保留小数精度。
- 在 `board/BrushDynamics.kt` 和 `board/BoardModel.kt` 衔接 `InkStyle` 的路径模式、压力曲线及校准。硬件压力经滤波后再映射宽度，虚拟压力也应用校准和曲线。普通线、荧光笔、真实压感和先手指后硬件的样例都应独立回放。

### Harmony

- 在 `core/ink/InkStroke.ts` 衔接 One Euro 滤波、硬件压力及 `Simple`、`Curved`、`Modeled` 路径的稳定前缀。Modeled 使用自己的重采样，并在 `complete()` 时冲刷路径。通过现有的 `hardwarePressureProbe` 和笔迹测试增加对逐采样点数、宽度和完成点的断言。
- 从 `core/settings/AppSettings.ts`、`core/persistence/SettingsCodec.ts` 和 `entry/Index.ets` 向新笔迹传递模式及校准。由保存的数值枚举恢复旧设置，缺少模式时采用 `Simple` 与 `Linear`。

## 回放 SmartScript

`smartScript.geometry` 回放带抖动的汉字折角和七组独立笔画。`axis-right`、`axis-left`、`axis-up`、`axis-down` 逐点检查不同强度下两种书写方向的横竖笔，端点附近不得反向折回。`axis-disabled`、`axis-diagonal`、`axis-short` 检查关闭拉直、偏离水平或竖直超过 12°、笔画过短三种情况。

当简化只剩两个端点时，用完整去噪轨迹计算弦长与弧长之比。比值低于 0.93 的笔画可能有折返，应保留其形状。独立直笔通过检查后，才将首尾与中间采样一起向目标线移动。对强度为 1 的 150 × 26 测试横笔，横向跨度仍为 150，纵向跨度应缩至 9.1。连接处锁定及阅读器批注的保护规则另行验收。

`smartScript.cases` 使用提交后的矢量点恢复笔迹，再按 `operation` 执行选区精修、间距调整或邻近笔迹在线精修。`expected` 只列出替换项，`index` 指原始 `strokes` 序号，`idPreserved` 比较修改前后的对象标识。同一用例还应比较图层、颜色、宽度、压力、时间和倾角。荧光笔、识别图形、异色、异层与远处笔迹由对应筛选用例覆盖。

在 Android `board/BoardEngine.kt` 和 Harmony `ink/InkController.ts` 的提交入口将新笔与邻笔替换放进同一笔历史操作，完整撤销或重做。选区精修和间距调整分别记录一笔操作。共享向量检查核心算法，界面测试另外确认取消输入、空闲时不改旧笔、撤销后新写一笔、换页和切换模式。

## 回放 ENB

[三端往返规则](enb-slides.md)另用同一视口下的三种纸张大小，覆盖固定底图、可编辑满页图片及空白页。

[ink-reference-enb.json](ink-reference-enb.json) 中，`input` 是导出前的画布数据。根据 `packageEntries` 以 `path` 创建临时 ZIP，对 `utf8` 内容直接编码，对 `base64` 内容解码。对比导入结果 `expected`，然后导出 `input` 并重新读取，比较页序、页标识、背景、笔迹颜色、荧光笔透明度、声明的笔宽、压力、对象间叠放顺序和图片变换。ZIP 压缩方式和时间戳可以不同。向量中 `Document.xml` 的创建和修改时间固定为 2000-01-01。两次使用的合成 PNG 在 ZIP 中共用一个资源条目。

ENB 的点时间读为采样序号，点宽读为笔迹声明的宽度，倾角读为零。图片以自身左上角为原点，平移写入变换矩阵。使用 `expected` 的语义比较往返结果，由 `.icink` 保留指定平台的原生细节。

- Android 的 `.enb` 验收要从 `DocumentRoute.kt` 和 `DocumentActions.kt` 的实际打开、替换与另存入口执行。分别测试未压缩和 Deflate 压缩的 XML 条目。单独回放坐标或单测 ZIP、XML 读取器仅能覆盖对应步骤。
- Harmony 在 `entry/Index.ets` 的 `loadBoard` 文件筛选及 `saveBoard` 流程接入 ENB。`platform/storage/BoardFiles.ts` 已提供带大小限制的文件读取和 ZIP 解压入口，核心解析后把页和矢量对象交给现有画布应用流程。
- 两端沿用档案输入大小限制，并检查重复条目、路径和 XML 解析边界。Windows 的 `EnbFormatTests.cs` 包含原生几何、幻灯片数字排序和非法归档测试，可用于第二轮扩展。
