# 独立来源 Office 验收

本工具用于本地、非商业的兼容性评估。项目只保存来源、散列、筛选决定和验证程序。公开文档、去链接教学副本、正文参照和逐页报告均在忽略目录，不随客户端、安装包或测试报告分发。使用方须遵守各来源的授权。

## 取样记录

首轮测试前冻结 [80 份候选](candidates.json)。范围包括常规格式功能示例、中英文模板和公开课程资料。优先选取有描述性名称的排版、列表、表格、演示及文字示例，避开编号故障样本、密码、宏、影音、简历和通讯录。文件大小限定在 4,096 至 2,000,000 字节之间。6 个已知过大课件仅记录元数据。首批顺序按来源标识、斜线和路径组合的 SHA-256 升序排列。

独立筛查后首批只有 9 份 DOCX。在任何浏览器渲染前追加 [8 份中日韩文字及双向排版候选](supplement.json)，沿清单顺序接在首批末尾。原件按内容散列去重，并与既有 POI 两份清单比对。两个批次合计 88 份，全部 57 份合资格原件都进入测试。31 份排除决定逐项记录在 [files.json](files.json)。任何渲染失败均保留在分母中。

| 来源 | 原件进入测试 | 上游许可与识别信息 |
|---|---:|---|
| [LibreOffice](https://github.com/LibreOffice/core/tree/716a26446fbd693b3c87ada3c6aa0a67f26e3d1b) | 24 | [项目许可说明](https://www.libreoffice.org/licenses/)，MPL 2.0 及上游另列许可 |
| [Aspose.Words for .NET](https://github.com/aspose-words/Aspose.Words-for-.NET/blob/7d26beb2225653f3ea6229f9779c74341764546d/LICENSE) | 7 | MIT |
| [Aspose.Slides for .NET](https://github.com/aspose-slides/Aspose.Slides-for-.NET/blob/166d530c4ff758408c0b4e7349b3990c5806113d/LICENSE) | 12 | MIT |
| [Aspose.Slides for Java](https://github.com/aspose-slides/Aspose.Slides-for-Java/blob/35932951278bdec25edf16117215a943addcb8f9/LICENSE) | 4 | MIT |
| [poi-tl](https://github.com/Sayi/poi-tl/blob/81edcbd9227a619078c07052830a2cd6a4333bb7/LICENSE) | 7 | Apache 2.0 |
| [docx4j](https://github.com/plutext/docx4j/blob/edd8d90cdde5be8e12c00640ad4a4832d0aa6383/pom.xml) | 3 | Apache 2.0 |
| MIT OpenCourseWare | 0 | 原件因外链或嵌入对象等规则排除，合格教学副本独立评估 |

该选择覆盖多项目的特性示例，同一项目不同语言版本中仍可能有模板相近的样本。选择受来源、平台、大小和独立参照可读性影响。文件通过比例只适用于各自的清单。不能推断用户任意课件、原生移动设备或保真版式的通过率。

## 教学派生集

来源为 MIT OpenCourseWare。[使用条款](https://ocw.mit.edu/pages/privacy-and-terms-of-use/)和 [CC BY-NC-SA 4.0](https://creativecommons.org/licenses/by-nc-sa/4.0/) 适用于相关课程资料和本地派生文件，上游单列的第三方权利依其说明。课程作者、资源页、原站路径和标识见 [candidates.json](candidates.json)，修改及输入输出散列见 [teaching.json](teaching.json)。

| 课程与作者 | 派生集 |
|---|---:|
| [Japanese V](https://ocw.mit.edu/courses/21g-s55-japanese-v-fall-2022/)，Takako Aikawa，2022 秋 | 5 DOCX、4 PPTX |
| [Japanese VI](https://ocw.mit.edu/courses/21g-s56-japanese-vi-spring-2023/)，Takako Aikawa，2023 春 | 4 DOCX |
| [Computational Methods of Scientific Programming](https://ocw.mit.edu/courses/12-010-computational-methods-of-scientific-programming-fall-2024/)，Thomas Herring、Chris Hill，2024 秋 | 2 PPTX |
| [Network Optimization](https://ocw.mit.edu/courses/15-082j-network-optimization-fall-2010/)，James Orlin，2010 秋 | 仅筛查，未派生 |
| [Fluid Dynamics of the Atmosphere and Ocean](https://ocw.mit.edu/courses/12-800-fluid-dynamics-of-the-atmosphere-and-ocean-fall-2004/)，James Hansen，2004 秋 | 仅筛查，未派生 |

在 18 份被原件筛查拒绝的可编辑 OOXML 教学资料中，排除 2 份含非网页链接的文件和 1 份含嵌入对象的文件。仅在本地对余下 15 份移除 44 个 HTTP(S) 超链接关系及对应点击元素，保留显示文字和完整页序。使用固定排序、时间戳与无压缩 ZIP 重打包。逐项核对修改过的 XML 文字节点，再执行原件相同的安全检查。读取及转换期间不访问任何文件内链接。

## 复现

在项目根目录运行。需要 Node.js 24、JDK 17、Gradle 8.11.1、已缓存的 Apache POI 6.0.1、Python 3.13、Edge 和项目的 Windows 笔迹核验工具。只有显式 `--fetch` 会联网获取清单原件。已有缓存可移除该参数，已生成参照时可直接运行两条浏览器命令。

```powershell
$env:JAVA_HOME = (Resolve-Path '.android-cache/jdk-17.0.21.1+2').Path
$env:GRADLE_USER_HOME = (Resolve-Path '.android-cache/gradle-home').Path
$gradle = (Resolve-Path '.android-cache/gradle-8.11.1/bin/gradle.bat').Path
node --use-env-proxy tools/office-external/prepare.mjs --fetch
$cache = Join-Path (Resolve-Path 'artifacts/current-office-external').Path 'gradle-cache'
& $gradle -p tools/office-external --no-daemon --max-workers=1 --offline --project-cache-dir "$cache" reference
node tools/check-courseware-browser.mjs --office-external --windows-ink

node --use-env-proxy tools/office-external/prepare.mjs --teaching --fetch
python.exe tools/office-external/derive.py
$cache = Join-Path (Resolve-Path 'artifacts/current-office-teaching').Path 'gradle-cache'
& $gradle -p tools/office-external -Pteaching --no-daemon --max-workers=1 --offline --project-cache-dir "$cache" reference
python.exe tools/office-external/derive.py --lock
node tools/check-courseware-browser.mjs --office-teaching --windows-ink
```

需要重新审计全部取样时，首个准备命令添加 `--survey`，执行原件 Gradle 任务后运行 `node tools/office-external/prepare.mjs --lock`。两种锁定命令均比较已有清单，若筛选、哈希或顺序偏移则失败。

## 指标

参照使用独立 POI 解析，隐藏 Word 域指令，DOCX 替代分支只计一次。演示稿最多 40 页，超限时排除整份并记录原因。沿用[原公共样本评分](../office-browser-cases.js)。Word 比较合并正文，演示稿要求页数一致且逐页比较。标准化相邻字符对召回门槛 90%。无可比正文的原件单列。非空画面检测只能识别明显白页。可编辑笔迹在图像型 PDF 中写入并回读，再由独立的 Windows 解码器验证每页笔迹。原 Office 文件不会进入桌面办公软件。真实手机或平板控件、原格式批注回写和字体、图表、动画的视觉一致性需另测。

首份完整报告保存在对应的 `artifacts/current-office-external` 或 `artifacts/current-office-teaching` 下的 `browser-first.json`。后续重测只更新 `browser-report.json`。两个来源分开计分和报告。

## 首轮诊断

Windows 无头 Edge，启用逐份 `--windows-ink`。原件首轮运行期间共享资源摘要由 `82a846f5` 变为 `de81fab4`，因此触发版本一致性检查。第二轮在固定摘要 `de81fab4` 下复测，57 条记录逐项与首份快照一致。以下为修改引擎前的基线，原件组未达每种格式 90% 的门槛。

| 组别 | 文件数 | 成功打开 | 完成图像及 Windows 逐页笔迹回读 | 回读页数 | 全项通过 |
|---|---:|---:|---:|---:|---:|
| 原件 DOC | 15 | 5 | 5 | 5 | 5 |
| 原件 DOCX | 15 | 15 | 15 | 25 | 15 |
| 原件 PPT | 16 | 6 | 6 | 8 | 5 |
| 原件 PPTX | 11 | 11 | 11 | 11 | 11 |
| 原件合计 | 57 | 37 | 37 | 49 | 36 |
| 教学副本 DOCX | 9 | 9 | 9 | 23 | 9 |
| 教学副本 PPTX | 6 | 6 | 6 | 138 | 6 |

原件中 48 份有可比正文，按字符检测有拉丁文字 47 份、汉字 5 份、阿拉伯文字 2 份、希伯来文字和韩文字母各 1 份。脚本类别可以重叠，不能据此认定整份文档的语言。教学副本中有 13 份同时含日文假名和汉字。教学组的运行摘要稳定为 `de81fab4`，首轮 15/15 通过，DOCX 最低正文召回 93.88%，PPTX 全组最低单页召回 97.35%。

- 第 6 份 `lo-loopNoPause-3832c.ppt` 为单张白底幻灯片，仅有两个空白占位，没有图片。非白画面规则将它计为失败，保留在原始统计中。
- 第 17 份 `lo-FillPatterns-5646a.ppt` 含 48 个形状和 37 个 8×8 像素、1 位 DIB 资源，首次转换中断于 `heif_context_alloc`。随后 19 份 DOC 或 PPT 因桥接超时失败，现代格式继续工作。此顺序是复现条件之一。
- 需要核对旧格式的原始结构时，执行原件 Gradle 命令并将任务名 `reference` 换为 `inspectSlides`。它只输出占位、背景和图片类型等统计，不改变样本、正文参照或计分。

## 修复后回归

固定清单、顺序和阈值，使用共享引擎 `60b3e0ae` 和无头 Edge 159 再测。旧 PPT 先识别受支持的双色图案，然后在内存副本中转换。转换错误或超时会回收 Worker，下一份文档重新初始化。第 17 份与曾受影响的后续 19 份旧格式现在均可打开、批注和回读。旧版原件不写回。

| 原件格式 | 成功打开 | 有可比正文且达标 | Windows 回读页 | 全项通过 |
| --- | ---: | ---: | ---: | ---: |
| DOC | 15 / 15 | 13 / 13 | 17 | 15 / 15 |
| DOCX | 15 / 15 | 15 / 15 | 25 | 15 / 15 |
| PPT | 16 / 16 | 13 / 13 | 20 | 15 / 16 |
| PPTX | 11 / 11 | 7 / 7 | 11 | 11 / 11 |
| 合计 | 57 / 57 | 48 / 48 | 73 | 56 / 57 |

原始白页仍按失败计。教学副本单列 15 / 15，Windows 回读 160 页。参见[多组复测命令和汇总](../../docs/OFFICE-ENGINE.md#在-windows-复测)。
