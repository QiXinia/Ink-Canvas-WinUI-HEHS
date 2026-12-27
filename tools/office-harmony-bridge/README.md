# 鸿蒙 Office 生产桥桌面联调

本工具在 Windows 上直接加载鸿蒙的 `OfficePageSource.ets`、`OfficeOutput.ets`、`PdfPageSource.ets`、`CoursewareSession` 和 [设备验收用例](../harmony-office-device/probe/ProbeCase.ets)。它可在没有连接设备时检查文档、笔迹和导出链路。报告固定标识 `deviceTest: "not-run"`。实际 ArkWeb、系统选择器、触控和设备性能请按[鸿蒙设备验收](../harmony-office-device/)另测。

## 运行

在仓库根目录执行。已验证的环境为 Windows、Node.js 24、系统安装的 Microsoft Edge、可通过 `python.exe -I` 导入的 Pillow 和 PyMuPDF。脚本会用 Node 的 TypeScript 转换功能，可能显示实验性功能警告。

```powershell
node --test tools/office-harmony-bridge/adapter.test.mjs
node tools/office-harmony-bridge/run.mjs smoke
node tools/office-harmony-bridge/run.mjs full
```

第一条命令只运行资源拦截、短读和路径限制单测。后两条命令分别启动独立浏览器并运行生产桥。

| 套件 | 来源 | 文档数 | 页数 | 格式 |
| --- | --- | ---: | ---: | --- |
| `smoke` | 仓库内 `shared/courseware/fixtures` | 8 | 18 | DOC、DOCX、PPT、PPTX |
| `full` | 本机 `artifacts/current-office` 与 `artifacts/current-office-holdout` | 146 | 194 | 另含 PPS、PPSX |

两套输入均由 [android-office-cases.py](../android-office-cases.py) 校验固定摘要，文档有重叠。缺少完整套件时可独立运行 `smoke`。不接受自定义路径或网址。程序只将结果写入 `artifacts/current-harmony-office-bridge/<套件>/`，其中 `report.json` 为总览，`cases.jsonl` 记录逐份和逐页指标。输入、正文、图像和导出 PDF 仅在内存中处理。开始新一轮时先将当前套件的总览标为未完成。

## 测试经过的模块

1. `load.mjs` 复用仓库的 Node ArkTS 适配器，将类型导入和系统 Kit 接到本地实现。加载源文件时保持生产函数和设备断言原样。生产资源拦截器负责提供浏览器入口与脚本，并校验错误来源和无效资源会返回 404。
2. `kits.mjs` 在内存里提供文件句柄、压缩、摘要和受限的 `runJavaScript`。共享渲染器在[独立的本机无头 Edge](../office-bridge/) 中执行，包含旧格式转换。原生演示回退会导致验收失败。
3. `images.py` 用 Pillow 读取实际图像，按设备用例的 288 × 288 网格采样。逐页要求可见内容、文本二元组召回率至少 90%、布局 F1 至少 0.65、宽高比误差不超过 5%。参照有至少 150 个彩色像素时，颜色重叠率须达到 20%。每份还检查目标文字、搜索、缩略图与返回首页。
4. 正式导出器逐页添加可编辑笔迹。PyMuPDF 替代系统 PDFKit 解码，检查完整页数、整页 JPEG、批注可见位置和原渲染与 PDF 的布局 F1 至少 0.60。正式回读路径核对笔迹标识、层级、颜色、宽度、坐标、笔压、倾角与时间，再经生产桥移除批注，独立比较移除前后的背景像素。
5. `recovery.mjs` 以各格式代表文件验证读取中断、损坏文件和取消切换后仍可搜索、翻页、显示相同首页。代表样本还验证附件提取、演示指纹，以及 DOC、DOCX 的段落编辑和 DOCX 重开。检查结果可通过[跨端核对工具](../office-bridge/)与安卓结果比较。

这些指标只适用于固定合成文档和本轮桌面环境。真实文档覆盖率、原生静态演示回退及系统 XML 解析能力需要独立证据。
