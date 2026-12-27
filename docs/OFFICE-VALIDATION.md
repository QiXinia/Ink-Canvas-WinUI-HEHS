# 公开 Office 独立验收集

本集用发布机构提供的 PDF 对照同一文稿的 DOC、DOCX、PPT、PPTX。选样阶段只核对发布页、文件结构和两份原件。在首测前固定[候选、语言与链接](../tools/office-validation/sources.json)和[完整筛查记录](../tools/office-validation/files.json)。每一项保留来源目录、文件名与结论，已取得的合格容器还保留字节数和 SHA-256。项目阅读器的输出不参与选择。

## 覆盖与目标

| 格式 | 候选对数 | 排除 | 选入 | 页数 | 被动链接 | 多合一 | 达标最低份数 |
| --- | ---: | ---: | ---: | ---: | ---: | ---: | ---: |
| DOC | 43 | 15 | 28 | 64 | 0 | 0 | 26 |
| DOCX | 43 | 24 | 19 | 90 | 6 | 0 | 18 |
| PPT | 230 | 221 | 9 | 200 | 0 | 3 | 9 |
| PPTX | 164 | 144 | 20 | 409 | 1 | 2 | 18 |

每种格式分别以整份文稿为单位计算通过率。末列给出本集达到 90% 所需的最低通过份数。全套共 76 份，763 页，来自 14 个发布页主机。7 份含普通文字超链接，其他 69 份按纯静态规则筛查。

英语 48 份、日语 23 份、阿拉伯语 1 份、印地语 1 份、马其顿语 1 份、繁体中文 1 份、越南语 1 份。 计数按文稿主要语言，部分译本保留英语标识或双语标题。多个译本共用相同模板，课件也有同一课程连续章节。现有样本集中于公开表格、说明和课程讲义。`.doc`、`.docx` 的排版负荷和 `.ppt`、`.pptx` 的连续页负荷不同，宜分别查看各类型、各来源和语言的失败情况。达到本集指标只能说明在这些受限样本上的表现，仍需单列真机、复杂嵌入、多媒体、超大文稿和更多中文材料的覆盖情况。旧版 PPT 在 230 对候选中仅 9 对满足要求，未达到计划中的 15 份下限，9 份都通过才能达到本集 90% 指标。中文仅有一份繁体译本，不能单凭本集评价简体中文。

## 如何选样

1. 依次核查政府公开表格、教育部门多语资料、开放课件和高校公开课程。最初 300 对在独立校验中有 43 对可用。补充旋转和六合一讲义的固定网格检测后，原样本新增 3 对。随后追加 96 对，独立可用数量达到 70。再追加 71 对以扩展旧版演示文稿，最后加入 13 对多语政府资料，其中 7 对与已有原件重复，2 对未通过外链校验，4 对无法验证 PDF 文件头，均保留在排除记录。保留每一批的分母，重复、下载失败、版本冲突和不符合安全条件的记录都能在完整筛查记录中查到。
2. [下载器](../tools/office-validation/prepare.mjs)只取列明的 HTTPS 网址，要求 Office 与 PDF 链接出现在同一发布页，禁止重定向、登录、查询参数和跟随文档内的链接。新西兰内政部的 HTTPS 页面把同域旧文件写成 HTTP 地址。清单同时保存两条原始链接，仅将协议改为 HTTPS 后直连完全相同的主机和路径。12 个提示认证的旧分发链接仅保留原始拒绝记录。Office 上限 2,000,000 字节，PDF 上限 5,000,000 字节。缓存只存于 Git 忽略的 `artifacts/current-office-validation/`。收集限 384 MiB，已选输入和参照读取限 256 MiB，本地目录为后续截图等保留总额 960 MiB 和 64 MiB 缓冲。
3. 逐一对照 `public`、`field`、`external`、`teaching`、`paired`、`blind` 的已有文件指纹。批内按先后顺序拒绝原件或 PDF 哈希重复，另核对已有双格式集及本集的 POI 原文、PDF 文字和逐页参照摘要。内容相似但不完全相同的材料仍可能共用部分模板。本次另以归一化后连续五字符的共同出现次数除以两份文稿中较多的五字符片段总数，复查模板相似程度。最高值为 0.7765，出现在 `saga-13.doc` 与 `saga-15.doc`。此观察项不更改名单。
4. [离线校验器](../tools/office-validation/verify.py)在独立进程中复用[既有隔离流程](../tools/office-blind/offline.py)。每批至多 100 对，Java 17 仅使用本地缓存的 POI 和[权限文件](../tools/office-blind/offline.policy)，先验证套接字和 URL 访问被拒。Python 同样拒绝网络事件。无需桌面 Office、Gradle 或云端文件转换。排除宏、主动对象、外置资源、活动 PDF、表单控件、加密以及其余未获准的关系。专门的[被动链接检查](../tools/office-blind/passive.py)只允许清单内主机的文字点击链接。为 POI 临时删除点击关系、验证可见文字未变并重做静态检查。浏览器读取的始终是原版 Office 字节，独立 PDF 仅在本机生成参照。
5. 独立核对整份文稿。PDFium 与 PyMuPDF 需同意 PDF 页数，Office 用 Apache POI 提取文字。Word 的缓存页数为正时必须匹配 PDF，缺少该属性的 1 份按出版 PDF 计页。按 NFKC 规范化后的字母和数字计数，公共字符数除以双方较大的总数，全稿至少 0.80。幻灯片还必须逐张对应，任一侧至少 12 个字母或数字的页逐页达到 0.70。还需有双方一致、非纯数字的检索词。此处筛查版本一致性，首测使用下文更严格的逐页判据。
6. 同页数的幻灯片直接以整张出版页作参照。5 份多合一印刷版由[网格检测](../tools/office-validation/handout.py)按固定页框拆分。仅接受唯一可确定的两列两行或两列三行的 4∶3 网格，顺序从左到右逐行向下。页框数量必须与 POI 幻灯片总数吻合，框之间不可相交，同槽跨页各边偏移不超过 2 个 PDF 坐标单位，末页可留空后续槽位。保留 PDF 页码和裁剪坐标。文本框按页面旋转和裁剪原点逆变换，图片取同一可见区域，长边约 520 像素。整个过程没有试配阅读器画面、重排页次或截取最优子集。
7. 独立校验完整重跑一次，要求全部候选及结论逐字段相同，使用 `--survey --pin` 一次性写入锁文件。再从本机缓存单独重建全部入选项，复核下列摘要。

| 对象 | SHA-256 |
| --- | --- |
| `sources.json` 解析后按紧凑 JSON 编码 | `dce425ffa9e1e2898521c864de254dd9ab5545401e6071ae9cc2c8d459e2ea27` |
| `files.json` 文件字节 | `46b4da52514daf3bef6fc937df2b88d56385e190323eb6124b7b4ff6dc79f2c7` |
| 本机 `manifest.json` 文件字节 | `df89cfb0b9fab112ce20d5f0018557150566e0e575a016a645a8e32148676ad5` |

### 排除记录

| 排除原因 | 对数 |
| --- | ---: |
| `office-size-limit` | 133 |
| `sound-or-objects` | 72 |
| `active-or-linked` | 47 |
| `linked-or-embedded` | 22 |
| `edition-slide` | 16 |
| `office-active-or-media` | 14 |
| `pdf-http-404` | 14 |
| `office-duplicate` | 12 |
| `office-http-401` | 12 |
| `linked-field` | 11 |
| `contact` | 7 |
| `office-http-404` | 7 |
| `edition-text` | 6 |
| `pdf-active` | 6 |
| `edition-count` | 5 |
| `pdf-header` | 4 |
| `edition-cached-pages` | 3 |
| `office-header` | 2 |
| `pdf-size-limit` | 2 |
| `active-ole` | 1 |
| `page-count-41` | 1 |
| `page-count-42` | 1 |
| `page-count-46` | 1 |
| `page-count-47` | 1 |
| `page-count-57` | 1 |
| `page-count-75` | 1 |
| `reference-IOException` | 1 |
| `sheet-count` | 1 |

### 发布来源与使用范围

下表链接到有入选文稿的发布目录。未入选目录和每对具体文件的原始地址均见[完整清单](../tools/office-validation/sources.json)。仅在本机作兼容性核对。原件、印刷页、裁剪图片、提取文字、临时件和截图都不得加入仓库、安装包或公开发布附件。仅留下来源、指纹和不含文稿正文的数值摘要。测试生成的裁剪页、缩略图和对照指标均由 InkCanvas 项目制作，发布机构未参与评测。

| 发布目录 | 份数 | 页数 | 类型 |
| --- | ---: | ---: | --- |
| [日本厚生劳动省佐贺劳动局表格](https://jsite.mhlw.go.jp/saga-roudoukyoku/hourei_seido_tetsuzuki/hourei_youshikishu/youshikishu_zenkoku.html) | 15 | 33 | DOC、DOCX |
| [日本法务局商业登记资料](https://houmukyoku.moj.go.jp/homu/COMMERCE_11-1.html) | 7 | 49 | DOCX |
| [维多利亚州政府幼儿园多语指南](https://www.vic.gov.au/kindergarten-culturally-and-linguistically-diverse-children) | 6 | 12 | DOCX |
| [美国华盛顿西区法院资料](https://www.wawd.uscourts.gov/node/200) | 5 | 28 | DOCX |
| [美国教育部联邦学生资助部门会务讲义](https://fsapartners.ed.gov/knowledge-center/library/historical-legacy-archived-content/2006-01-20/interest-session-so-your-first-eac) | 1 | 17 | PPT |
| [HCI Lecture 人机交互模型](https://hci-lecture.org/models-for-hci/) | 1 | 18 | PPTX |
| [马里兰大学巴尔的摩县分校 CMSC 341](https://courses.cs.umbc.edu/undergraduate/341/spring11/341-spring11-lectures.shtml) | 1 | 32 | PPT |
| [HCI Lecture 评估与实验](https://hci-lecture.org/evaluation-experiments/) | 1 | 12 | PPTX |
| [日本佐贺大学自动机课程](https://www.cs.is.saga-u.ac.jp/lecture/automaton/04F/) | 1 | 11 | PPT |
| [弗吉尼亚大学 CS 205](https://www.cs.virginia.edu/~evans/cs205/classes/) | 1 | 16 | PPT |
| [康奈尔大学 CS 2110 课件](https://www.cs.cornell.edu/courses/cs2110/2015sp/lecturenotes.html) | 11 | 290 | PPTX、PPT |
| [美国密苏里东区法院 Chapter 11 表格](https://www.moeb.uscourts.gov/chapter-11-local-forms) | 6 | 11 | DOC |
| [美国密苏里东区法院 Chapter 13 表格](https://www.moeb.uscourts.gov/chapter-13-local-forms) | 5 | 14 | DOC |
| [斯坦福大学 CS 106AX](https://web.stanford.edu/class/archive/cs/cs106ax/cs106ax.1252/lectures.html) | 5 | 95 | PPTX |
| [滑铁卢大学 CS 341](https://cs.uwaterloo.ca/~lapchi/cs341-2021/notes.html) | 4 | 71 | PPTX |
| [加州大学圣迭戈分校 CSE 140](https://cseweb.ucsd.edu/classes/wi16/cse140-a/slides/) | 1 | 20 | PPTX |
| [康奈尔大学 CS 1110 实验与课件](https://www.cs.cornell.edu/courses/cs1110/2009fa/handouts/courseOutline.html) | 5 | 34 | DOC、PPT、PPTX |

- 日本[佐賀労働局的利用条款](https://jsite.mhlw.go.jp/saga-roudoukyoku/_120410.html)、[法務局说明](https://houmukyoku.moj.go.jp/homu/static/qanda_index.html)、[消費者庁条款](https://www.caa.go.jp/terms_of_use/)及[公共データ利用規約 1.0](https://www.digital.go.jp/resources/open_data/public_data_license_v1.0)应结合各自页面注明的例外和第三方权利阅读。
- 澳大利亚 © Copyright State Government of Victoria，参见[州政府版权声明](https://www.vic.gov.au/copyright)。新西兰 © Crown copyright，Department of Internal Affairs，参见[内政部声明](https://www.dia.govt.nz/Copyright)。两站对适用范围内的材料采用 [CC BY 4.0](https://creativecommons.org/licenses/by/4.0/)。标志、图片、第三方材料和另行注明的内容按所在页面条件处理。
- 美国法院、联邦学生资助部门和 NASA 的材料按具体页面标注使用。[美国政府作品说明](https://www.usa.gov/government-copyright/)提示了第三方作品和标志的例外。高校课程仅作本地查阅，不据此推定开放再分发许可。入选的两份 [HCI Lecture 课程材料](https://hci-lecture.org/how-to/)采用 [CC BY-SA 4.0](https://creativecommons.org/licenses/by-sa/4.0/)，详见[课程贡献者和致谢](https://hci-lecture.org/attribution-acknoledgements/)。候选中的 [MIT OpenCourseWare](https://ocw.mit.edu/pages/privacy-and-terms-of-use/) 和 [Organizing in Times of Crisis 课程材料](https://timesofcrisis.org/course-materials/)另按各自条款使用。

## 复核流程

本机版本为 Node 24.21.0、Python 3.13.8、PyMuPDF 2.0、pypdfium2 4.30.0、PDFium 126.0.6462.0 和 Pillow 12.3.0。[原有工具](../tools/office-paired/screen.py)从项目的 `.android-cache` 读取 JDK 17 和 POI 6.0.1。请保持相同版本的依赖，安全检查或摘要出现差异时应停止处理。

首次按固定清单准备只下载已入选文稿，仍会核对每一对在对应发布页的链接。已下载过的机器可去掉 `--fetch` 和 `--use-env-proxy`，使用本机已有的发布页核验记录。

```powershell
node --use-env-proxy tools/office-validation/prepare.mjs --fetch
python.exe -B tools/office-validation/check-grids.py
python.exe -B tools/office-validation/verify.py
node tools/office-validation/audit.mjs
```

`audit.mjs` 只读本地锁、已选文件和独立参照。`check-grids.py` 在内存中验证两种网格、四种页面朝向、非零裁剪原点、末页余框和 6 个应拒收的样例。原始全量调查的两步为 `prepare.mjs --fetch --survey` 和 `verify.py --survey`。该模式会重新核对排除项，外站变化可能使结果漂移，已有锁不允许覆盖。

## 首次浏览器验收

先完成样本及引擎冻结。完整运行需使用独立临时 Edge 配置、仅监听本机的服务和已启用的离线隔离。共用入口强制带 Windows 笔迹核对，禁止在首测前用诊断参数选择子集。

```powershell
node tools/check-courseware-browser.mjs --office-validation --windows-ink
node tools/office-validation/report.mjs --freeze
```

第一条命令在全部文稿处理完后写出 `browser-first.json` 和 `browser-report.json`，再判定是否达标。若仅因未达标而返回失败，仍应执行第二条，把首次可复查的数值和失败页码写成 `baseline.json`，只允许首次写入。后续回归运行相同的浏览器命令，再执行 `node tools/office-validation/report.mjs`，生成独立的本地 `summary.json`。

每份文稿必须成功打开，页数与独立参照一致，检索词命中，每页文字召回至少 90%，每页版式重合得分至少 0.65，宽高比偏差不超过 5%。同时记录版式达到 0.90 的页数作为观察值。批注需在生成的 PDF 内保留可编辑笔迹，并经 Windows 独立解码回读。此流程覆盖共享阅读器和 Windows 笔迹兼容，尚需通过手机和平板实测触笔定位、系统字体、后台恢复及内存压力。原生 Office 文件回写另行验收。首测结果用于调试后，本集后续结果均按回归记录。

## 已冻结的首次结果

在 Windows 无头 Edge 159 上以引擎 `7bfbc25e` 运行，[首次报告](../tools/office-validation/baseline.json)按文件保留失败页码。**76 份原件全部打开，36 份达到整篇门槛**。763 页中有 613 页同时达到文字、布局和宽高比要求。Word 多分出 20 页，783 个输出页均通过共享引擎及 Windows 可编辑批注回读。页码变化意味着批注在其他阅读器中仍可能落到不同内容上。

| 格式 | 整篇通过 | 页数相同的文稿 | 参照页数 | 输出页数 | 文字召回达 0.90 的页数 | 布局达 0.65 的页数 | 布局达 0.90 的页数 |
| --- | ---: | ---: | ---: | ---: | ---: | ---: | ---: |
| DOC | 15/28 | 21 | 64 | 72 | 50 | 60 | 29 |
| DOCX | 10/19 | 12 | 90 | 102 | 42 | 56 | 25 |
| PPT | 4/9 | 9 | 200 | 200 | 189 | 184 | 13 |
| PPTX | 7/20 | 20 | 409 | 409 | 408 | 352 | 206 |

布局两列均包含宽高比要求。缺页和多出的页均不能让文稿通过。首次结果中的日文申请表、美式双倍行距文档和多种讲义母版暴露了回归集之外的差异。使用这些案例修改引擎后，后续结果单列为回归结果。

冻结后可运行 `node tools/check-courseware-browser.mjs --office-validation --inspect-text=moj- --inspect-images` 对指定前缀定位版式问题。诊断输出使用单独目录，正式核验始终要求全部文件和 Windows 批注验证。

## 同一批文档的回归

共享引擎 `88875010` 在 Windows 无头 Edge 159 上重跑了全部 76 份。**75 份整篇通过，全部 763 页和出版 PDF 对齐，Windows 回读 763 页的可编辑笔迹。** 761 页同时达到逐页文字、布局和宽高比要求。首次运行后使用过这些文档定位问题，数据仅说明这批文档的回归表现。

| 格式 | 整篇通过 | 输出页 / 参照页 | 文字召回 ≥ 0.90 | 布局 F1 ≥ 0.65 | 布局 F1 ≥ 0.90 |
| --- | ---: | ---: | ---: | ---: | ---: |
| DOC | 28/28 | 64/64 | 64 | 64 | 46 |
| DOCX | 18/19 | 90/90 | 88 | 90 | 43 |
| PPT | 9/9 | 200/200 | 200 | 200 | 44 |
| PPTX | 20/20 | 409/409 | 409 | 409 | 284 |
| 合计 | 75/76 | 763/763 | 761 | 763 | 417 |

- Word 改进了[分节起点](https://learn.microsoft.com/en-us/dotnet/api/documentformat.openxml.wordprocessing.sectiontype?view=openxml-3.0.1)、[文档网格](https://learn.microsoft.com/en-us/dotnet/api/documentformat.openxml.wordprocessing.docgrid?view=openxml-3.0.1)、页首行距、悬挂缩进、固定行高、续页编号和浮动文本框的占位。对老式 [EQ 叠印域](https://learn.microsoft.com/en-us/openspecs/office_standards/ms-oi29500/11164872-33dd-4c56-b88f-1fefc6858094)，仅显示受限的字面注音和叠印标签。保留保存过的结果，不执行指令。导出测试还核对了 VML 虚线的空隙与笔宽。
- PowerPoint 改进了母版与主题颜色、日期和页脚、组合图形、透明表格以及兼容内容的选取。旧 PPT 的 200 页中只有 44 页达到更高的 0.90 版式指标。讲义母版和大块图形的位置仍需重点复查。
- 唯一未通过的 `vic-kinders-arabic.docx` 有两页低于文字门槛。将源 XML 和正文分别规范化后，2,649 个字符逐个相同。出版 PDF 多两个页码，另有 129 个 U+064A、38 个 U+0647 分别对应 U+06CC、U+06BE。阅读器保留原稿的拼写，评分继续采用出版 PDF。
- 全文反向精确率是额外的重复文字检查。74/76 达到 0.90。两份不足的是阿拉伯文和印地文版本。

运行 `node tools/check-office-published.mjs` 可同时复核各组公开配对原件、首次基线、当前引擎摘要、逐页输出哈希及 Windows 回读。脚本会拒绝跨组重复的文件和相同的参照，按组和格式输出通过数，另报每页布局均达 0.90 的整篇数。第四组有首次记录后会自动参加核验。
