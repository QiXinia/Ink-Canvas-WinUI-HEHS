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
