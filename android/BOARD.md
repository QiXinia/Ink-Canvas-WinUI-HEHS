# Android 画板与文稿互通

`hehs.inkcanvas.qiqi.board.InkBoard` 是平板工作区与手机速记共用的原生 View。编辑器以页为单位保存不可变状态。一次笔画、擦除拖动、选区变换或整组课件导入各占一个撤销步骤。平移、缩放、切页与切换当前图层只更新视图或活动位置。取消手势会丢弃尚未提交的笔画和擦除预览。

- 用 `board.snapshot()` 取得独立于后续书写的快照。后台可调用 `snapshot.save(output)`、`exportPageBitmap(index, width, height, includeInk)` 和 `exportStrokes(index, width, height)`。导出图片与 PDF 可编辑墨迹使用同一居中等比矩阵。
- 在后台用 `BackgroundPages.prepare(images, ink)` 校验整批图片与可选墨迹。墨迹坐标为各页图片的原始像素。回到主线程核对 `revision`、`isSideBoard` 和 `pageIndex` 后应用 `board.addBackgroundPages(prepared)`。课件底图不会被选中、擦除或清页移除。新版创建的页面使用 ICINK v4 的页幅和固定底图标记，其他端可继续在底图上批注。只有旧安卓锁定标记、没有有效页幅的课件，在其他端仍按普通图片处理。
- `.icink` 默认保存 v4 ZIP，可读取旧版 JSON 和独立笔迹。支持主板、侧板、空图层、媒体、形状来源、文本和公式数据。文稿上限为各板 99 页、每页 64 层，合计 25 万采样点、3.2 万对象和 64 MiB 媒体。ZIP 清单上限 12 MiB。
- UInk 使用与鸿蒙共用的离线 JS 编解码器。带图片的文稿还需同目录同名的 `.uink.extra`。侧板、视频、原生文本及公式应保存为 `.icink`。UInk 导出不会改变原文稿的未保存标记。
- 打开或导出 [EasiNote ENB](../shared/mobile/enb-slides.md) 时，页面尺寸独立于当前窗口。ENB 固定底图在 ICINK v4 中有跨平台标记。普通满页照片仍可移动和删除。要保留板中板、视频、文字和公式，请同时保存 ICINK 原稿。

## 选区与 PDF 底图

- 点选择工具可切换套索和矩形。选中后可从浮动工具栏打开变换、随写美化与更多操作。旋转、镜像和缩放支持撤销。另存 PNG 只绘制选中的对象，空白处保持透明。打开文件选择器后若切换页面、图层或重新选择对象，请从新选区再次发起导出。
- 从 PDF 阅读器导入页面时，先准备整批预览，再把合格的单页 PDF 附到对应的锁定底图。放大时按视口重绘。保存画板后可以离线重开。独立阅读和批注另存继续走 PDF 阅读器。容量、回退条件和跨端验证见[PDF 导入画板](../docs/PDF.md#pdf-导入画板)。
- 大文件提取使用独立的本地页面 `pdf-fallback/board.html`。仅允许本次选中的页码，源文件分块读取，产物经独立单页校验后才写入画板。设备测试使用 `screenDeviceProbe` 隔离包和合成文档，分别验证 200 MiB 文件和 2,000 页文件的末页、旋转、归档与原生重绘。

## 原生公式

`FormulaParser` 和 `FormulaLayout` 用纯 Kotlin 识别常用 LaTeX 并计算排版，`FormulaDrawing` 用 Android 字体测量和 Canvas 绘制。编辑预览、主板、侧板、PNG 与 PDF 底图共用这一套绘制逻辑。PDF 中手写墨迹仍可作为批注独立隐藏，公式随底图保留。需要继续编辑公式时请保存 ICINK。

- 支持分式、带指数根号、上下标、求和与积分、成对定界符、矩阵、希腊字母、常见运算符和函数。符号表来自 Windows，与鸿蒙共用 [样例与上限](../shared/formula/cases.json)。
- 解析器最多处理 4096 个 UTF-16 码元、48 层嵌套、512 个节点。未知命令、未完成的表达式或超限输入会显示源文本。不会执行宏、访问文件或发起网络请求。
- 编辑及助教插入最多接受 20000 个 UTF-16 码元。既有文稿中更长的公式使用省略预览。原始 `FormulaObjects[].Latex` 仍保留在对象内，重存时完整写回。只有明确输入新公式并点击「替换」才会覆盖它。
- 助教识别网关公式事件、Markdown 数学分隔符、LaTeX 代码块和单行数学表达式。每条回答最多提供 12 条候选，插入需用户点选。保存会话时只记录可见原文与事件位置，恢复后可重新选择公式。
- 助教的「捕获选区」只取当前页已选中的对象，选择范围下方的其他对象、未选中的底图和其他页不会随附。要一并识别底图时请选择整页截图。照片与截图在本地转为最长边 1600 像素的 JPEG，点缩略图可检查本次实际图片。移除最后一张图片后回到问答模式，缩略图不写入会话或模型请求。
- 手工插入的 `Source` 为 `manual`，助教贴回为 `ai`。编辑保留对象标识、变换、图层顺序、来源及原有扩展字段。一次插入、一次修改或一次拖动各占一个撤销步骤。
- 旧公式缺少尺寸时默认使用 200 × 80 和 30 号字。没有颜色时按纸张选择深浅墨色。网格纸或横线纸跨端显示时底色可能不同，墨色和纸色过于接近时会加描边，文稿颜色不变。

## 验证

在 Windows 项目根目录执行下列命令。先还原 Windows 向量生成器依赖。三端测试需要 Node 24、.NET 11、JDK 17、Kotlin 2.x 及单测的 org.json 依赖，默认查找项目构建缓存，也可通过 `-Java`、`-KotlinCompilerDirectory`、`-JsonJar` 指定。

```powershell
pwsh -NoProfile -File android/check-board-interop.ps1
.\android\gradlew.bat -p android :app:testDebugUnitTest
```

只验公式可在项目根目录执行 `.\android\gradlew.bat -p android :app:testDebugUnitTest --tests "*Formula*Test"`。原生视图测试在 Robolectric API 35 上覆盖窄屏大字体、手机横竖屏及平板，并验证触控、回贴、撤销与分享文件。它没有覆盖硬件手写笔和厂商输入法。

通过 `tools/android-build.ps1 -Evidence` 生成样例后，装有 PyMuPDF 与 Pillow 的环境可以运行 `python.exe android/check-formula-render.py`。该检查会读取 ICINK 源、关闭 PDF 批注，核对分数线和 PNG、PDF 的实际着色区域。

三端脚本在 `artifacts/current-android-board` 生成独立文稿并核对 ENB 页幅和底图，由 Windows 与鸿蒙写入样例，Kotlin 修改侧板及变换后的 UInk 图片，再分别用 .NET 与 ArkTS 验证。Windows 读取器同时核对已有的鸿蒙 PDF 对照样例。该脚本不覆盖系统文件选择器、Android WebView、手写笔硬件与逐像素渲染。

公式往返样例保存在该目录的 `interop` 子目录。鸿蒙先写入含主板、侧板和扩展字段的 `harmony-formulas.icink`，Kotlin 选中并编辑旋转后的公式、向侧板插入公式，得到 `android-from-harmony-formulas.icink`。鸿蒙读取并修改侧板公式，撤销、重做，再写出 `harmony-from-android-formulas.icink` 供 Kotlin 复读。两端都会检查长度 20000 和 20001 的源，包含横跨限制边界的 Unicode 字符。

Windows 读入前三份文稿，修改主板第一条公式并生成 `windows-from-harmony-android-formulas.icink`。最后鸿蒙和安卓分别读取 Windows 输出，核对六条公式的源文本、变换、分组和扩展字段。`-SkipWindowsBuild` 适用于已编译含 `--verify-formula-boards` 与 `--slide-interop` 的 Windows 向量工具的本地环境。
