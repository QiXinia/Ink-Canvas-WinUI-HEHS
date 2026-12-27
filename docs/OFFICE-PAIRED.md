# 公开 Office 原件与出版 PDF 的逐页对照

这组评估专门检查用户打开文稿后看到的页数、每页文字、图像位置和批注回读。原件与可供打印的 PDF 由同一机构配对发布。手机和平板共用的解析器仅接收 Office 原件。Python 用出版 PDF 单独生成参照页。两边都在本地处理，全程未调用桌面 Office 或转换服务。

## 首次对照

[首测记录](../tools/office-paired/baseline.json)固定在共享引擎 `fe6f46fe` 和 Windows 无头 Edge 159。18 份均可打开，实际生成 214 页，全部通过内嵌可编辑墨迹和独立 Windows 解码。16 份的全文相邻字符召回达到 90%。另外要求页数、逐页文字及版式同时达标时，**6/18** 份通过，低于逐格式 90% 目标。后续修复需单列回归结果。该集不并入此前的合成、公开功能样本或去链接教学副本得分。

| 原件 | 文件 | 页数正确的文件 | 参照页 | 实际页 | 可按原页码比较 | 文字和版式同时通过的页 | 全部通过的文件 |
|---|---:|---:|---:|---:|---:|---:|---:|
| DOC | 4 | 0 | 35 | 32 | 30 | 2 | 0 |
| DOCX | 7 | 3 | 23 | 28 | 23 | 0 | 0 |
| PPT | 5 | 5 | 106 | 106 | 106 | 106 | 5 |
| PPTX | 2 | 2 | 48 | 48 | 48 | 46 | 1 |
| 合计 | 18 | 10 | 212 | 214 | 207 | 154 | 6 |

- 4 份 DOC 全文召回最低 98.885%，表格跨页和部分空页导致原页码比较失败。多语空表属于同一模板，5 个译本中只有韩文版页数正确。日文课本页数正确，但有大量独立图文框，正文读取次序仍需核对。
- 教材 `spring518-7.pptx` 的第 1、12 页文字召回达标，版式分数分别为 0.578、0.473。封面换行、版式上的压缩 TIFF，以及第 12 页两幅无压缩 TIFF 是首批排查项。
- 5 个参照页缺少对应页，7 个额外输出页只接受实际笔迹回读。版式和文字同时达标共 154 个参照页。实际图像型 PDF 的可编辑笔迹回读不代表原生 Office 文件可写回批注。设备字体、实际触笔及内存限制需要另测。

## 幻灯片定向复测

针对两份普林斯顿原件，修复后在单独的无头 Edge 配置内用相同位图和阈值复测。两份 PPTX 全部 48 页的文字及版式通过，最低逐页文字召回 95.18%。`spring518-7.pptx` 的第 1 页版式分数从 0.578 提高到 0.715，第 12 页从 0.473 提高到 0.912。首轮全组结果保持不变，定向复测不含 Windows 解码。

- [TIFF 预览](../harmony/entry/src/main/resources/rawfile/courseware/office-tiff.js)按 [TIFF 6.0](https://printtechnologies.org/standards/files/tiff-v6.pdf) 处理首张图像。支持大小端、条带、无压缩、PackBits 和 LZW、水平差分、灰阶、调色板、RGB、RGBA 及方向。图像至多 4096 像素长边、4194304 像素总量、4096 条带。支持 8 位多通道和 1、2、4、8 位单通道。暂不支持分平面、瓦片、传真压缩、JPEG 压缩及多页 TIFF 导航。
- 图像和 WMF、EMF 共用包内解码预算及同源关系表。相同的图像只生成一份预览 PNG。原 Word 文件另存时不会写入生成的预览图。第 1、12 页的三张 TIFF 已逐字节对照 Pillow 解码。执行 `node tools/check-courseware-browser.mjs --office-vector` 可检查两种格式的图像位置、颜色与透明度、重复引用、截断和取消。
- 按 [DrawingML 段内换行](https://learn.microsoft.com/en-us/dotnet/api/documentformat.openxml.drawing.break?view=openxml-3.0.1) 处理标题的手动分行，保留公式排版顺序。独立文本框读取[列表级别属性](https://learn.microsoft.com/en-us/dotnet/api/documentformat.openxml.drawing.liststyle?view=openxml-3.0.1)中的默认字号和项目符号。执行 `--office-drawing` 和 `--office-math` 两项回归检查段落、字号、公式和搜索文字。

## 首轮修复后的完整复测

同一份清单以共享引擎 `60b3e0ae`、Windows 无头 Edge 159 重跑，使用同一份 PDF 参照和 Windows 笔迹解码器。文件通过数从 6 / 18 提高到 **18 / 18**，原页数、逐页内容和批注均可核对。这组原件已经用于定位问题，应作回归集使用。

| 格式 | 文件通过 | 实际页 / 参照页 | 最低单页文字召回 | 最低布局 F1 | 布局 F1 ≥ 0.90 的页 | Windows 批注回读 |
| --- | ---: | ---: | ---: | ---: | ---: | ---: |
| DOC | 4 / 4 | 35 / 35 | 90.76% | 0.808 | 13 | 35 |
| DOCX | 7 / 7 | 23 / 23 | 91.62% | 0.874 | 17 | 23 |
| PPT | 5 / 5 | 106 / 106 | 92.15% | 0.768 | 93 | 106 |
| PPTX | 2 / 2 | 48 / 48 | 95.18% | 0.672 | 11 | 48 |
| 合计 | 18 / 18 | 212 / 212 | 90.76% | 0.672 | 134 | 212 |

- Word 的主要改动是校正表格的横向定位、嵌套和合并、跨页表头和表内脚注，按文档网格、空段落标记及固定行距排版。文字框和正文均保留注音，组合图中的内嵌图片按原来的裁剪框显示。
- 按原标准，全部 212 页都通过了文字门槛和 0.65 版式门槛。更高的 0.90 版式指标下仍有 78 页存在差距，主要集中在课件。页面上同一块区域有内容不保证字形、图形或位置逐像素相同。移动端的系统字体和排版结果仍需分开验证。

## 原件、授权和限制

本测试用于本地非商业兼容性评估。发布日期、作者和署名以原站说明为准。仅将链接、散列、筛选决定、程序及匿名数值摘要放入仓库。原件、参照 PDF、页图、正文和详细报告只保存在忽略的 `artifacts/current-office-paired`，不随应用或测试包分发。项目为核查生成的裁页和页面位图未经原机构背书。上游单列的第三方标记、图表和素材权利须单独遵守。

| 发布方及来源 | 入选资料 | 适用说明 |
|---|---|---|
| 厚生労働省ホームページ [一般事業主行動計画](https://www.mhlw.go.jp/general/seido/koyou/jisedai/index.html) 与 [安全衛生関係リーフレット等一覧](https://www.mhlw.go.jp/stf/seisakunitsuite/bunya/koyou_roudou/roudoukijun/gyousei/anzen/index.html) | 4 个日文旧格式表单，5 个空白译本，含英、中、韩、越、泰文 | [公共数据利用规约及署名要求](https://www.mhlw.go.jp/chosakuken/index.html) 与 [例外](https://www.mhlw.go.jp/chosakuken/exhibit.html) |
| 文部科学省 [小学生用食育教材](https://www.mext.go.jp/a_menu/shotou/eiyou/syokuseikatsu.htm) | 日文儿童版 DOCX 两份，第 1 页和第 23、24 页 | [利用规约](https://www.mext.go.jp/b_menu/1351168.htm) |
| Dana Nau, University of Maryland, [Automated Planning, Theory and Practice](https://www.cs.umd.edu/~nau/planning/slides/) | 2012 春季第 4、5、6、7、9 章 PPT | [CC BY-NC-SA 2.0](https://creativecommons.org/licenses/by-nc-sa/2.0/) |
| Michael Freedman, Princeton University, [COS 518](https://www.cs.princeton.edu/courses/archive/spring17/cos518/syllabus.html) | 2017 春季第 5、7 讲 PPTX | [CC BY-NC-SA 3.0](https://creativecommons.org/licenses/by-nc-sa/3.0/) |
| Princeton University, COS 418 [2017 秋](https://www.cs.princeton.edu/courses/archive/fall17/cos418/syllabus.html) 的 Michael Freedman、Kyle Jamieson 及 [2025 春](https://www.cs.princeton.edu/courses/archive/spring25/cos418/schedule.html) 的 Michael Freedman、Kyle Jamieson、Wyatt Lloyd | 仅筛查，均未入选 | [CC BY-NC-SA 3.0](https://creativecommons.org/licenses/by-nc-sa/3.0/) |

## 取样和匹配

1. 在首次打开移动解析器前固定[候选顺序](../tools/office-paired/sources.mjs)。首批 27 份含 11 个表单和教材、马里兰大学前 8 个已发布章节和普林斯顿 COS 418 前 8 讲。8 个现代演示文件均超 2,000,000 字节上限，故在渲染前补入 10 个 2017 年候选。从目录只取可静态读取的 Office 文件和 PDF。与既有公开清单按 SHA-256 去重。
2. 37 份中排除 12 份过大文件。复用 [ExternalReference](../tools/office-external/src/ExternalReference.java) 离线筛查，排除 1 份包含声音或嵌入对象的候选、2 份活动内容或外部关系候选、2 份超过 40 张的演示。PDF 限 5,000,000 字节，排除受保护、含外链、脚本或活动表单的参照。另有两份未通过逐页同版核对。完整决定见[固定清单](../tools/office-paired/files.json)。
3. 文部科学省网站标明低年级册从第 1 页开始，高年级册从第 19 页开始。对应 DOCX 的页码取低年级 PDF 第 1 页和高年级 PDF 第 5、6 页。普林斯顿讲义按每张纸四张幻灯片横向排序。逐张从 PDF 印刷矩形识别外框，要求不重叠、张数匹配。保留完整框线，每张做一次独立对照。
4. 同版核验使用 POI 和 PDFium 提取的字符。旧格式幻灯片额外读取非占位符母版文字。使用 NFKC、转小写并保留字母及数字。两个字符多重集合的交集大小除以较长字符数，全文要求至少 80%，各不少于 12 字的幻灯片至少 70%。签入文件最低全文相似度 95.611%。判定仅用于筛除不同版次，未使用移动引擎的任何输出。
5. [正式验收](../tools/office-browser-cases.js)用 PDFium 提取的每页文字和 520 像素长边图像。要求页数完全一致、标记文字可找到、所有页相邻字符对多重集合召回均达 90%、长宽比误差不超过 5%、36 × 36 非白密度网格在相邻一格内的双向 F1 至少 0.65，另报达到 0.90 的页数。每份文件都要生成和回读可编辑批注副本。总体退出码按每种格式至少 90% 的文件全项通过判断。版式分数不能识别全部字体、物体颜色、错别字或动画差异。每种格式样本有限，不能外推到用户文稿的总体通过率。

## 离线复现

沿用[独立评估](../tools/office-external/README.md)缓存的 JDK 17 及 POI 6.0.1 依赖，Node.js 24、Python 3.13、pypdfium2 4.30.0、PDFium 126.0.6462.0、PyMuPDF 2.0 和 Pillow 12.3.0。运行前需有已生成的 Windows x64 Release 笔迹验证程序。仅第一次获取清单中入选原件时添加 `--fetch`，已有本地缓存时移除该参数即可。原件和参照会分别检查文件大小、内容散列、正文和参照图指纹。

```powershell
node --use-env-proxy tools/office-paired/prepare.mjs --fetch
python.exe -B tools/office-paired/reference.py
python.exe -B tools/office-paired/check-tiff.py
node tools/check-courseware-browser.mjs --office-paired --windows-ink
node tools/office-paired/report.mjs
```

第三步将原件中的 3 张 TIFF 和 15 个内存生成的图案逐字节对照 Pillow。浏览器按次创建隔离配置，仅通过回环地址读取已核查的原件和参照位图。结果位于 `artifacts/current-office-paired`。验收低于门槛时浏览器命令返回非零退出码，仍可运行最后一步核对摘要。首份完整报告保留为 `browser-first.json`，后续写入 `browser-report.json`。文件名附加从 0 起的页序及 `.png` 为出版参照，`.jpg` 为浏览器输出。修复后请在相同清单重跑，保留所有失败原件。

## 字体、页眉及嵌套图形修复后的复测

共享引擎 `88875010` 在 Windows 无头 Edge 159 的完整复测中仍为 18/18。212 页的文字、版式门槛、宽高比和可编辑批注回读均通过，版式 F1 达 0.90 的页数从 134 增至 150，平均值 0.924。仍有 62 页未达到更高的版式指标。DOCX 的最低布局分有所下降。

| 格式 | 最低单页文字召回 | 最低布局 F1 | 布局 F1 ≥ 0.90 |
| --- | ---: | ---: | ---: |
| DOC | 93.08% | 0.808 | 13/35 |
| DOCX | 90.08% | 0.827 | 17/23 |
| PPT | 92.15% | 0.819 | 96/106 |
| PPTX | 95.18% | 0.748 | 24/48 |

[字体压力测试](../tools/office-font-audit/README.md) 另取其中 11 份 Word、58 页和 4 组本地字体，运行两轮。没有文件增减页。替换为 Android SDK 的无衬线字体、按字体用途区分的 SDK 字体和 Fira 搭配思源字体后，各组最低同页召回为 90.76%、90.76%、90.08%，最低布局 F1 为 0.780、0.804、0.778。与同轮桌面版相比，分别有 36、29、22 个段落换页。系统字体会影响在原稿上恢复批注的落点。跨设备分发已批注的页面时，宜使用带可编辑笔迹的 PDF 副本来固定底图。
