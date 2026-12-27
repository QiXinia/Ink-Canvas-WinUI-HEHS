# 安卓 Office 桥接与阅读器联测

在仓库根目录用 PowerShell 7 运行。依赖本机 Microsoft Edge、Node.js 22.12 或更新版本、Python 3.10 或更新版本、PyMuPDF 和 Pillow。以下命令复用项目的 JDK 17、Android SDK 35、Gradle 和 Robolectric 离线缓存。

```powershell
pwsh -NoProfile -File tools/office-android-bridge/run.ps1 -UseProjectCache -Offline -Suite smoke
pwsh -NoProfile -File tools/office-android-bridge/run.ps1 -UseProjectCache -Offline -Suite full
```

| 套件 | 受检样本 | 阅读器交互 |
| --- | --- | --- |
| `smoke` | 仓库内 8 份合成文档，共 18 页 | 手机 DOC、PPTX，平板 DOCX、PPT |
| `full` | 本地 `artifacts/current-office` 和 `artifacts/current-office-holdout` 的 146 份合成文档，共 194 页 | 另加手机 PPS、平板 PPSX |

`tools/android-office-cases.py` 校验原文和参照图的固定摘要。完整套件会清除文档作者字段并检查活动内容。两套样本有重叠，统计时应分开列出。命令不接受自定义文件或网址。每次运行前后都会核对桥接、阅读器、批注、白板导入和测试代码的摘要。每份报告将该值记为 `adapter`，共享渲染器的摘要记为 `digest`。

## 执行路径

1. `bridge.init.gradle` 只在本次调用中挂载测试源，重定向应用构建目录并定向执行 `:app:testDebugUnitTest`。常规安卓构建和应用安装包不包含这些测试。
2. Robolectric API 35 启动安卓视图。生产 `OfficeBridge` 配置 WebView、拦截资源、处理就绪回调并通过工作线程收发分块数据。测试替换 WebView 的页面加载和 JavaScript 执行。共享的 `tools/office-bridge/host.mjs` 比对每个资源的名称、MIME 和原始字节，再在独立无头 Edge 中执行同一个渲染器。进程间走标准输入输出，浏览器只访问随机回环地址，关闭时清理临时配置目录。
3. `OfficeSession` 逐页开档、提取正文、检索、生成缩略图和最终动画帧。复用 `OfficeDeviceMetrics` 与参考 PNG 和文本对照。每页需要非空像素，文字召回率至少 90%，布局分至少 0.65，颜色覆盖率至少 0.20，宽高比误差不超过 5%。
4. Kotlin 在每页写入可编辑批注，用共享渲染器和 `PdfEdits` 重读笔迹并移除批注。两端共用的 `pdf_page.py` 用 PyMuPDF 核对 JPEG 摘要、纸面位置和可见笔迹。去除批注后的像素须与原底图一致。各格式代表样本还检查截断传输、损坏文件、结果超限后的会话恢复。两份 Word 样本另测正文编辑和 DOCX 重开。
5. `OfficeReader` 在 390×844 手机和 1280×800 平板布局上打开模拟文件选择器提供的内容 URI。测试用页面缩略图跳转，再从搜索结果返回首页，模拟手写笔事件，保存带批注的 PDF，导入全部页面到白板，检查背景顺序、笔迹、撤销与重做。
6. `MainActivity` 分别从文件管理器和分享菜单冷启动，模拟无后缀的文档地址。手机从 280×620 旋转至 620×280，平板从 840×1280 旋转至 1280×840。在第二页书写后切到后台再返回，依次验证损坏课件回滚、取消切换、原件覆写保护和保存成功后切换。独立检查导出文件的每页底图，笔迹须只出现在第二页。主应用路径走实际文件选择回调，测试提供器仅返回本地样本和指定副本。

## 输出与边界

`artifacts/current-android-office-bridge/<套件>/` 下的 `report.json` 汇总当前运行，`cases.jsonl` 逐文件记录指标，`phone` 和 `tablet` 留存阅读器面板截图。成功后删除本次生成的输入压缩包和 PDF 副本。失败时可从 `host.log`、`cases.jsonl` 的 `stage` 以及 `artifacts/current-android-office-bridge/build/reports/tests/testDebugUnitTest/` 定位问题。

主应用的联测摘要记录在 `report.json` 的 `launch` 数组，`launch/phone` 和 `launch/tablet` 分别保留竖屏、横屏、返回及切换后的截图。阅读器独立测试使用仅在测试进程有效的草稿密钥。主应用入口测试验证同一进程内返回，不模拟 Android Keystore。

这是桌面联测。系统 WebView、文件提供器、Android Keystore、进程回收、手写笔硬件和真实设备性能仍需单独验收。此入口不连接 ADB，不操作用户浏览器。真机流程见 `tools/android-office-device.ps1`。
