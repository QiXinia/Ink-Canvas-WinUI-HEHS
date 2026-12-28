# Android 离线课件设备验收

这套检查在独立的 Android 应用里运行仓库的 `OfficeBridge`、`OfficeSession` 和 PDF 导出代码。专用宿主使用包名 `hehs.inkcanvas.qiqi.officeprobe`，Instrumentation 使用 `hehs.inkcanvas.qiqi.officeprobe.test`。两个包共用本机调试签名，都不申请联网权限。宿主没有桌面入口，也不打开用户白板。工具不会安装或覆盖常规包 `hehs.inkcanvas.qiqi`。

## 只在电脑上验证

从仓库根目录运行。需要 PowerShell 7、JDK 17、Android SDK 35 和 Build Tools 35.0.0、Python 3.10 以上、Node.js 24。Gradle 首次还原依赖后可以离线使用。已备好项目缓存的 Windows 环境可追加 `-UseProjectCache -Offline`。

```powershell
pwsh -NoProfile -File tools/android-office-device.ps1 -Suite smoke
```

默认只构建和检查，不启动 ADB。脚本核对 APK 签名、独立包名、权限、课件资源和样本隔离，运行版式与文字指标单测、结果解析器自测。Node.js 从两份 APK 读取真实的转换脚本、WASM 与合成文档，将旧格式转换为 OOXML，并检查每份文档的文字标记。此步骤只能证明本地转换器和数据完整性，无法证明设备 WebView、字体排版或 PDFium 的实际效果。

- 宿主输出到 `android/app/build/outputs/apk/officeProbe/app-officeProbe.apk`。
- 测试输出到 `android/app/build/outputs/apk/androidTest/officeProbe/app-officeProbe-androidTest.apk`。
- 只有显式传入 `-PofficeDeviceSuite=smoke` 或 `full` 才会启用专用 Gradle 构建类型。两套样本仅打入测试 APK，每次构建替换同一路径的测试包。
- [共享小样本](../shared/courseware/fixtures/manifest.json) 包含 8 份自制 DOC、DOCX、PPT、PPTX 和 18 张逐页参照图，覆盖中英文混排、三页 Word 和四页幻灯片。文件作者字段已清除或替换为项目测试名。
- `-Suite full` 读取 `artifacts/current-office` 和 `artifacts/current-office-holdout` 下已审查的两组纯合成清单，共 146 份、194 页，包括 PPS 和 PPSX。构建过程不调用 Windows COM，也不扫描文档目录。脚本核对清单、文档和参照图的联合摘要，拒绝缺失、改动或来自其他来源的文件。仓库新副本没有这两组本地产物时可直接使用 smoke。更新整组素材前应先复核来源、作者元数据和外部关系，再更新 [校验值](../tools/android-office-cases.py)。

## 在指定设备上执行

使用已授权的测试设备或自有模拟器。需要 Android 8.0 以上、可用的 Android System WebView 和 SDK Platform Tools。保持屏幕已解锁并允许测试窗口显示。将示例序列号替换成这台测试机的 ADB 序列号。仅在传入 `-RunDevice` 和 `-Serial` 后，脚本才通过 ADB 在该设备安装或更新两个独立测试包并运行检查。脚本不清除应用数据，不卸载现有应用，也不收集 logcat 或设备文件。

```powershell
pwsh -NoProfile -File tools/android-office-device.ps1 -Suite smoke -RunDevice -Serial emulator-5554
pwsh -NoProfile -File tools/android-office-device.ps1 -Suite full -RunDevice -Serial emulator-5554 -First 82 -Count 64 -BatchSize 4
```

`-First` 为从 0 开始的清单序号，`-Count` 默认为剩余全部文档。全量的前 82 份来自第一组，接下来 64 份来自第二组。每批默认 8 份，单批默认超时为 900 秒，可使用 `-TimeoutSeconds` 调整。每批重新启动测试进程，减少大型课件长时间累积的内存占用。若返回的文档次序、数量或结束标志不符，工具将判为失败。

## 设备上检查的内容

1. 宿主以应用内资源构造真实 WebView，通过既有的本地请求白名单加载网页。DOC、PPT 和 PPS 经同一 WASM 转换链打开。测试逐页翻页、获取全部动画展开后的帧、提取文字、搜索合成标记、生成末页缩略图，并在多页文件中返回首页。
2. 必须与清单页数一致。文字按 NFKC 归一化后的相邻字符对计算召回率，每页至少 90%。将参照图和实际帧缩放成 288×288 像素，按 36×36 网格计算印迹密度，在相邻一格内计算覆盖 F1，要求至少 0.65。宽高比相对误差最多 5%，页面必须存在可见印迹。参照图至少有 150 个明显彩色像素时，按主色通道估计颜色重叠，要求至少 20%。这些指标用于发现空白、偏移、漏字和严重失色，不能代表像素级一致。
3. 每页添加独立的压感、倾角和图层样本，调用应用的批注 PDF 导出。系统 PDF 阅读器逐页重开，核对页数、可见内容和与原画面的覆盖 F1，要求至少 0.60。随后使用共享 PDF 解析脚本回读可编辑笔迹，检查 ID、绘制顺序、图层、颜色、粗细、采样坐标、时间、压感和倾角。临时 PDF 位于宿主私有缓存，用后删除。
4. 本地结果存入 `artifacts/android-office-device/<suite>-<first>-<count>.json`，包含 APK 摘要、Android API、WebView 版本、样本名、分数和失败阶段。报告不含设备序列号、文档正文、截图或文件内容。仅电脑构建不会生成设备报告。

工具未提供登录、共享或上传逻辑。测试包的 WebView 与真实应用共用课件代码，白板触控、物理笔、系统相机、无线配对和登录仍需独立实测。

## Android 10 云机主应用验收

2026-12-28 在 Android 10（API 29、arm64、Google WebView 128.0.6613.146）云机安装主应用调试 APK。修复旧版正则实现引发的启动崩溃后，通过系统文件选择器打开 PDF，验证实际保存和重开。

- 200 MiB 样本在第 2 页落笔并另存。独立校验确认原件前缀字节完全一致，批注修订增加 1,318 字节。在设备上重新打开副本，第 2 页显示可编辑笔迹。
- 2,000 页样本通过页码输入跳到末页，保存并重新打开。独立解析确认页数、目录书签和末页专用批注保留。
- AES-256 R6 样本用原密码重开实际保存的副本。独立验证确认原密码、权限和原件前缀不变。修复后回读墨迹保持原生固定线宽。禁止批注的样本在落笔前后的页面区域像素一致，编辑入口按权限禁用。
- 白板在手机纵向（720×1280、320 DPI）和平板横向（1440×1000、240 DPI）布局均复测了文件和页码命令、撤销与重做的禁用状态以及画笔选中态。命令区使用与桌面一致的 Fluent 图标和中性色，保留触摸目标大小。调试完成后恢复云机原有尺寸与密度。

## 阅读界面与墨迹选项回归

```powershell
pwsh -NoProfile -File tools/android-build.ps1 -UseProjectCache -Offline -Evidence -CheckInterop
```

此命令运行 Android 回归，并核对 APK、Lint 和 Windows/HarmonyOS 互操作。`artifacts/android-ui` 中的 `pdf-phone.png`、`pdf-tablet.png` 和 `pdf-continuous-phone.png` 来自本机界面测试，分别展示手机翻页区、平板分组命令和连续阅读。`tablet-palette.png`、`phone-ink-options-styles.png` 与 `tablet-reader-ink-options.png` 核对了白板长按和阅读器的八种笔锋、圆形和斜椭圆笔尖，以及选中态。`tablet-pin-ink-options.png` 对应固定面板外落笔的回归。测试同时检查阅读器独立保存笔锋和笔尖、实际线条使用所选笔样、邻页预取、双页适配和快速跳页后丢弃过时的渲染结果。

实机验收从系统文件选择器打开测试副本。手机可从底部页码打开缩略图总览。平板在文档上方显示页面、比例和文件命令。选择「阅读模式」中的单页连续或双页连续，上下滚动并核对页码和相邻页面，然后用总览跳至末页。支持整理的文件可从总览进入页面管理，返回后回到总览。批注时选择笔锋和笔尖，在测试副本上落笔，往返翻页后检查笔迹。系统返回先退出批注，文稿关闭时再处理尚未保存的修改。测试前后用 ADB 核对屏幕尺寸和密度，结束后恢复原有设置。

白板可在外观设置中选择「平板书写布局」。默认使用悬浮工具栏，另有顶部书写栏和专注书写，布局选择会记忆。顶部保留画笔、荧光笔、橡皮、快捷颜色和页码入口，再点或长按当前画笔可调整笔锋，再点橡皮可调节尺寸和模式。宽屏顶部可切换手指书写或移动页面，也可以打开清除确认。顶部工具栏的更多菜单从触发处下方展开。白板、PDF、Office 和设置的左上返回与系统返回使用同一套顺序。专注书写时返回可恢复完整的顶部书写栏。

图形工具先打开纯图标浮层。浮层提供常用图形、分类图标、连续绘制图钉和图形库入口。详细库显示图形名称，提供颜色、粗细及 3–16 边的多边形选项，左上返回可回到浮层。分类会记忆。图形库覆盖 Windows 四组基础图形 52 项、扩展图形 13 项和正多边形，共 66 项。中心绘制图标用中心点表示起笔位置，两点坐标图标显示从原点延伸的两条轴。轻点图形可绘制一次，长按或开启图钉可连续绘制。单指平移模式下，显式选择图形后可用手指拖绘。两步图形须完成两次拖动才提交，返回、切换工具或重新选择会取消未完成的预览。

一次提交的复合图形使用相同的 `ShapeSource.GroupId`。选中任一轮廓后可整体移动、复制、删除和撤销，副本使用新组 ID，保存重开保留轮廓和源数据。`phone-shape-presets.png` 和 `tablet-shape-presets.png` 展示紧凑浮层，`phone-shape-library.png`、`tablet-shape-library.png` 和 `phone-polygon-options.png` 展示详细库。`tablet-shape-toolbar.png` 与 `tablet-shape-continuous.png` 展示所选预设和连续绘制。`pdf-phone-read-only.png` 展示只读 PDF 的翻页和缩略图入口，测试同时核对批注、页面编辑和输出权限。

2026-12-29 的 Android 10 云机回归使用 16 页合成 PDF。手机在连续阅读中滑至第 3 页并打开缩略图总览。平板临时使用 1440×1000、240 DPI，验证固定面板外落笔、逐层返回和未保存确认。新版图形浮层及详细库也在两种尺寸下复测了进入、分类和返回。设备最后恢复至 720×1280、320 DPI。
