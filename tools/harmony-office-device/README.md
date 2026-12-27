# 鸿蒙 Office 离线设备验收

本工具验证鸿蒙 ArkWeb 上的 Office 打开、翻页、搜索、PDF 导出与批注回读。构建成功只表示有了可供后续签名的测试包。设备通过需要收齐一次真实运行的日志，并由本地工具独立复算。

## 准备与构建

在仓库根目录执行。建议使用 PowerShell 7、Python 3.12 以上、Node.js 24 和已按 [鸿蒙构建约定](../../docs/HARMONY-PLUGIN-INTEROP.md#云真机与构建验证) 配置的本地 DevEco SDK。单测无需签名、设备或 hvigor。

```powershell
pwsh.exe -NoProfile -File tools/harmony-office-device/build.ps1
pwsh.exe -NoProfile -File tools/harmony-office-device/build.ps1 -Build
python.exe -B tools/harmony-office-device/report.py --audit
```

第二条命令在临时工程调用本地 hvigor，请与同一主机上的其他鸿蒙构建错开。构建结束后清理临时工程，并执行仓库的构建保留脚本。输出位于忽略目录 `artifacts/current-harmony-office-device/`。每次构建只保留一个 `OfficeProbe-unsigned.hap`、构建清单 `build.json` 和日志 `build.log`。第三条命令核对 HAP 摘要、当前输入、应用入口、权限、资源与样本，不连接设备。

默认包名为 `hehs.inkcanvas.qiqi.officeprobe`，应用名为「Office QA 仅测试」。临时工程只声明一个 QA 页面，无申请权限，不含正式主页和文件入口。脚本始终生成未签名调试包，不读写签名材料，不上传或安装应用。正式包无需引入本目录的任何文件。

若已有的调试签名只适用于正式包名，且已明确获准使用一次性空白云设备，可给构建命令追加 `-EmptyCloudSameBundle`。此模式复用 `hehs.inkcanvas.qiqi`，覆盖输出目录中的上次测试包，屏幕显示「仅限空白云设备 · 同包名测试」。**严禁安装到已有应用或用户数据的设备，严禁发布测试包。** 两种模式的构建标识不同。

## 云调试取证

1. 按项目流程为指定测试包另行办理调试签名，使用华为「云调试」查看现场日志。若需要自动化任务，使用「云测试」。保持本地未签名 HAP 与清单原样，验收时避免改动输入源码。
2. 在启动前打开 HiLog，按 `OfficeProbe` 或 `ICQ1:` 筛选。启动「Office QA 仅测试」后自动跑完 8 份文件。记下页面底部的 13 位批次号和构建标识。保持页面前台运行。
3. 保存该批次完整的日志行至本地忽略目录，编码为 UTF-8 或带 BOM 的 UTF-16，总量不超过 16 MiB。仅保存测试标记行，避免导出设备其他日志。若开头缺失，完成后点「重新输出本次验收日志」。该操作重放内存中的原始事件，不重新测试。缺失记录无法补齐时保留失败信息。
4. 结束手动调试后释放设备。在仓库根目录导入日志。下例假定文件名为 `hilog.txt`。

```powershell
python.exe -B tools/harmony-office-device/report.py --log artifacts/current-harmony-office-device/hilog.txt
```

多批次日志须追加 `--run` 和屏幕上的 13 位批次号。报告写入同一目录的 `device-<批次号>.json`。日志中不记录正文、屏幕图像、设备序列号或文件路径。重复且内容一致的分片会去重，冲突分片、错误构建或无法解析的日志会报错退出。有效开头之后缺失整份记录或结束标志时，报告标为未完成并返回非零退出码。日志导入只校验内容一致性，记录来源需由实际调试人员确认。

## 验收口径

- 沿用 [Android 的固定样本和摘要](../android-office-cases.py) 及 [共享参照](../../shared/courseware/fixtures/)。DOC、DOCX、PPT、PPTX 各两份，共 18 页。仅允许这组已审核的合成文件，不读取任意用户文档。
- 正式 `OfficePageSource` 在本地打开并提交文档。测试页通过同一 ArkWeb 控制器确认 `courseware.textPage(0)` 能访问当前文档，再逐页渲染至最终动画阶段。每份检查目标文字、搜索、缩略图、返回首页、完整页数。第一次打开失败或仅有原生演示回退均无法通过。
- 每页按 288 × 288 采样，并用 36 × 36 网格计算布局。逐页要求非空白、归一化文字二元组召回率 ≥ 90%、布局 F1 ≥ 0.65、宽高比相对误差 ≤ 5%。参照彩色像素达到 150 时要求有彩色像素且颜色重叠率 ≥ 20%。
- 通过正式 `CoursewareSession` 每页写入一条具有不同页标识、笔压、倾角及图层的笔迹，用 `writeOfficePdf` 导出，再由 `PdfPageSource` 重绘。PDF 每页相对原渲染的布局 F1 ≥ 0.60，回读的笔迹须逐页匹配标识、层级、色值、宽度、坐标、笔压、倾角及时间。
- 主机复用 [Android 逐页与逐份判定](../android-office-report.py)，还会复核页面尺寸、构建标识、ArkWeb 及返回首页结果。通过须同一批次收齐起止记录、8 份文档及所有页，设备和主机均给出 8/8。任一失败阶段与已采集的页指标会留在结果中。

这批测试用于验证设备上的关键链路。它无法估计任意真实文档的兼容率，也不覆盖系统文件选择器、手写触控、正式应用签名和大文档性能。构建清单中的 `deviceTest` 固定为 `not-run`，设备成绩只看对应批次的独立报告。

相关接口见 [华为 ArkWeb 请求拦截](https://developer.huawei.com/consumer/en/doc/harmonyos-guides/web-component-intercept-capab-usage/)、[PixelMap](https://developer.huawei.com/consumer/cn/doc/HarmonyOS-references/arkts-apis-image-pixelmap/) 和 [命令行构建](https://developer.huawei.com/consumer/en/doc/harmonyOS-guides/ide-command-line-building-app/)。
