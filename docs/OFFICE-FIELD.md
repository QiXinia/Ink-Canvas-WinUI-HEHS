# 公开 Office 独立留出集

## 取样和边界

使用 Apache POI 的[文档样本](https://github.com/apache/poi/tree/6776fd3a34045d7cb1b2f9539b34ef9dccddbc59/test-data/document)与[演示样本](https://github.com/apache/poi/tree/6776fd3a34045d7cb1b2f9539b34ef9dccddbc59/test-data/slideshow)，固定提交 `6776fd3a34045d7cb1b2f9539b34ef9dccddbc59`。旧 24 份按功能挑选的公开回归集保持独立。这里使用同一上游，文件按路径和内容去重，仍可能有模板相近的文档。

1. 在看渲染结果前按 [fixtures.mjs](../tools/office-field/fixtures.mjs) 的路径、描述性功能名、排除词和 4,096 到 2,000,000 字节大小限制筛选。599 条元数据里排除 65 条非目标类型、24 条旧集、249 条排除类、136 条范围外名称和 1 条超出大小限制的样本，剩 124 条。
2. 分格式按相对路径的 SHA-256 升序排列。校验 Git blob 和文件 SHA-256。通过容器、媒体、活动内容、嵌入、外链及资源限制筛查后，用 JDK 17 和 Apache POI 6.0.1 离线提取参照。演示稿限 1 至 40 页，单份参照不超过 20 万字符。保守筛查会排除部分普通文档。
3. 每种格式顺序取前 16 份。8 份在浏览器测试前排除，其中 2 份命中 OLE 存储筛查，4 份命中活动内容或外链规则，另 2 份 POI 提取失败。52 份到达名额后停止筛查。逐份决定和清单摘要见 [files.json](../tools/office-field/files.json)。浏览器测试失败后不替换样本。

## 独立首测

Windows 无头 Edge 159，使用移动端共用的网页渲染器。首轮沿用旧集正文提取逻辑，61/64 通过。核对原始域和 XML 后，仅为新集统一去除 DOC 隐藏域指令，DOCX 兼容分支只取第一条 Choice，无 Choice 时取 Fallback。对比 64 份参照，只有两份发生变化。`test-fields.doc` 参照 104 → 83 字符，召回 87.38% → 98.78%。`shapes-with-text.docx` 196 → 98 字符，召回 39.49% → 79.38%，仍失败。样本和通过阈值保持原样。

| 格式 | 打开 | 渲染页 | 非空正文达标 | 画面达标 | PDF 批注回读 | 同时达标 |
|---|---:|---:|---:|---:|---:|---:|
| DOC | 16/16 | 34 | 15/15 | 15/16 | 16/16 | 15/16 |
| DOCX | 16/16 | 23 | 13/14 | 16/16 | 16/16 | 15/16 |
| PPT | 16/16 | 30 | 11/11 | 16/16 | 16/16 | 16/16 |
| PPTX | 16/16 | 32 | 11/11 | 16/16 | 16/16 | 16/16 |
| 合计 | 64/64 | 119 | 50/51 | 63/64 | 64/64 | 62/64 |

规范参照后的首测通过率 96.875%。`vector_image.doc` 输出全白，`shapes-with-text.docx` 只取到 78/98 个标准化字符，需核对组合图形中的第二个文本框。这两份进入修复回归后，后续结果应与首测分开报告。

- 正文使用 NFKC 标准化、忽略大小写及非字母数字字符，相邻字符对按重复次数计算召回，门槛 90%。Word 合并正文比较，未检验打印分页。PPT 和 PPTX 要求张数一致，所有页达标。13 份无可比正文，仅以其他指标判定，单列正文分母。
- 画面检查沿用 [共享验收](../tools/office-browser-cases.js) 的非白网格检测，只能发现明显白页。PDF 每页置入图像、写入并回读可编辑笔迹和图层。该检查未测原生 Office 批注回写、字体版式、图表形状、动画或手机触控体验。
- 样本来自单个开源项目，偏向小型功能测试，且排除了独立参照无法读取的文件。该比例只适用于本次清单。面向真实用户的兼容率还需要不同来源、语言、体量和版本的独立样本，以及鸿蒙、安卓真机对照。

## 修复后的回归

在同一清单和阈值下，补齐 WMF 与 EMF 图片和组合文本框后，64 / 64 份通过。51 份有可比较正文，最低召回 90.91%。共享引擎 `60b3e0ae` 调整 Word 网格及空白段落高度后输出 118 页，独立 Windows 解码器逐页验证了可编辑批注。后续 `7bfbc25e` 和 `88875010` 在同一批原件上保持 64 / 64，通过调整表格分行与分页得到 115 个输出页，均通过独立 Windows 回读。这批 Word 原件没有同版印刷 PDF，输出页数变化本身不能证明版式更准确。首测数据仍保留在上表。

后续加入的[独立来源原件](../tools/office-external/README.md)和删去外链的教学副本分别计数。[共享引擎报告](OFFICE-ENGINE.md#固定样本回归)给出各项分母、版式边界与复测命令。

## 复现

在项目根目录执行。首次下载需要访问 GitHub，已有文件时省略 `--fetch` 可离线校验。示例使用本项目已缓存的 JDK、Gradle 8.11.1 和 POI 依赖。

```powershell
node tools/office-field/fixtures.mjs --fetch
$env:JAVA_HOME = (Resolve-Path '.android-cache/jdk-17.0.21.1+2').Path
$env:GRADLE_USER_HOME = (Resolve-Path '.android-cache/gradle-home').Path
$cache = Join-Path (Resolve-Path 'artifacts/current-office-field').Path 'gradle-cache'
& '.android-cache/gradle-8.11.1/bin/gradle.bat' -p tools/office-field --offline --no-daemon --max-workers=1 --project-cache-dir "$cache" reference
node tools/check-courseware-browser.mjs --office-field
```

已准备好参照时直接运行最后一条。浏览器只从随机路径的回环服务器接收锁定样本，使用单独的临时配置。逐份指标见 `artifacts/current-office-field/browser-report.json`。任一格式低于 90% 会报告失败。原始样本、派生正文、报告和构建缓存均留在忽略目录，不随客户端分发。

完整取样审计时把首条命令改成 `node tools/office-field/fixtures.mjs --survey`，然后运行同一 Gradle 任务，最后执行 `node tools/office-field/fixtures.mjs --lock` 比对既有清单。已缓存目录元数据时可用 `--survey --metadata-cache`。首次本机取样因单文件下载不可用，从同一提交的 GitHub 官方归档按预选清单流式读取并逐项校验，未保留整包。
