# 课堂文稿独立验收集

第四批在 77 个公开教学目录中登记 **408 对 Office 与出版方 PDF**。静态筛查选出 **63 份、749 页**，来源为 26 个课程目录、20 个发布主机。其余 345 对及各自原因一并留在[冻结清单](../tools/office-classroom/files.json)。该清单只记录原件与独立参照的准入情况，不含阅读器得分。首测和回归分别记录，不与之前的 18 份、41 份和 76 份配对集混算。

## 覆盖和局限

| 格式 | 候选 | 排除 | 入选 | 页数 | 被动链接 | 拼页版 | 来源主机 | 至少通过 |
| --- | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: |
| DOC | 63 | 51 | 12 | 39 | 0 | 0 | 5 | 11 |
| DOCX | 50 | 31 | 19 | 81 | 3 | 0 | 2 | 18 |
| PPT | 91 | 79 | 12 | 211 | 0 | 6 | 6 | 11 |
| PPTX | 204 | 184 | 20 | 418 | 0 | 0 | 9 | 18 |

“至少通过”按每种格式分别向上取整。入选的 31 份 Word 均有与印刷版页数相同的原件缓存页数。6 份旧 PPT 的印刷版为多合一讲义，按单张投影片计页。3 份 DOCX 含经过独立检查的被动网页链接。

按实际文稿语言统计，英语 50 份、日语 8 份、葡萄牙语 5 份。7 对以中文为目标的候选均被排除。台湾大学数字语音处理的入选材料是英语。样本偏向可公开取得、体积小且提供文字型 PDF 的课程资料，尤其 DOCX 只有犹他大学 10 份和卡尔顿学院 SERC 9 份。即使四类都达到本集门槛，也无法推断中文课堂、大文件、嵌入对象或所有 Office 文档的真实通过率。

## 样本如何固定

1. 从 [7 个东亚发布目录的 28 对初查链接](../tools/office-classroom/classroom.json)起步，再补充公开教案、讲义、作业和课件。每次按目录与课次向后追加，原始顺序记录在 [sources.json](../tools/office-classroom/sources.json)。因为缺少合格的旧 DOC 和 PPTX，后续优先寻找这两类。选择期间只看发布方链接和文稿自身的静态证据。没有调用 InkCanvas 阅读器，也没有用阅读器输出决定样本。
2. 一个候选必须在同一公开课程目录明确列出 Office 和 PDF 两个版本。优先同名，文件版本号或标题不同时核对网页中成对出现的下载说明。两份附件来自同一 HTTPS 主机。只读固定路径，不登录，不跟随重定向，拒绝带查询参数、用户凭据或片段的地址。初查路径与 paired、blind、validation 全部候选去重。Office 与 PDF 的字节摘要再与 public、field、external、teaching 和上述三集比对。已知文本、POI 输出及印刷参照摘要亦排除。
3. 单件 Office 上限 2,000,000 字节，PDF 上限 5,000,000 字节，完整文稿 1 至 40 页。沿用[安全筛查](../tools/office-paired/screen.py)和[脱网流程](../tools/office-blind/offline.py)，拒绝加密、宏、活动对象、音视频标记、外置资源、可疑联系方式等。Java 批次至多 100 件，先检测网络权限。Python 拒绝网络审计事件。静态规则只能筛除已识别的风险，不能证明任意陌生文档安全。
4. 少量 OOXML 文稿的普通网页文字链接经过单独的[被动链接检查](../tools/office-blind/passive.py)。仅接受登记主机，仅在本地为 POI 移除点击关系并复核可见文字。不给链接发请求。正式用例读取原始 Office 字节，带外部内容依赖、脚本动作或未登记链接的文稿仍排除。PDF 不发送给待测阅读器。
5. [独立复核](../tools/office-classroom/verify.py)要求 Apache POI 读取 Office，PDFium 与 PyMuPDF 同意参照页数。Word 中正数的缓存页数必须等于 PDF 页数。NFKC 规范化后，双方字母与数字的重叠次数除以字符总数较大值，全文至少 0.80。幻灯片总数也必须匹配，任一侧有至少 12 个字母或数字的页逐张达到 0.70。整份资料还要有双方共享且非纯数字的检索词。只保留整份印刷版，禁止挑选部分通过的页面。
6. 幻灯片印刷拼页沿用[固定网格与旋转处理](../tools/office-validation/handout.py)，只接受唯一的两列两行或两列三行布置，页框按从左到右、从上到下顺序，与 POI 张数一致。框线不交叉，同一槽位在不同页的边界差不超过 2 个 PDF 坐标单位，允许最后一页末尾空槽。保留原印刷页和框坐标，截图与提取文字使用同一区域，参照长边约 520 像素。
7. 第四批内再查近似模板。将出版 PDF 全文字母与数字按 NFKC 转小写、删去其他字符，统计连续五字符组的出现次数。第二遍将相邻的十进制数字折叠成一个 `0` 后再分组。两份文稿的重合度等于各组较小次数之和除以组数总量较大者。任一遍达到 0.90 时保留顺序在先的合格件。旧集只查同源网址和相同摘要，无法据此排除跨集的所有近似模板。

## 排除记录

按每对最终记录的首个排除原因统计，以下分类互斥。`page-count-*` 在清单中按实际页数分列。

| 排除类别 | 对数 | 原因与数量 |
| --- | ---: | --- |
| 来源、使用条件、下载或文件头 | 63 | `office-http-404` 28、`usage-education-only` 14、`office-unavailable` 12、`office-header` 4、`pdf-unavailable` 3、`pdf-http-404` 1、`office-http-401` 1 |
| 文件大小、页数或 PDF 结构 | 108 | `office-size-limit` 93、`page-count-*` 13、`pdf-size-limit` 2 |
| 与旧集、本批或近似模板重复 | 4 | `office-duplicate` 3、`template-duplicate` 1 |
| 文稿与参照版本、可检索文字 | 31 | `edition-slide` 17、`edition-text` 7、`pdf-text` 6、`edition-cached-pages` 1 |
| 活动内容、隐私或链接策略 | 139 | `active-or-linked` 55、`sound-or-objects` 30、`active-ole` 20、`linked-field` 11、`linked-or-embedded` 7、`office-active-or-media` 5、`contact` 3、`link-pdf-structure` 2、`pdf-active` 2、`link-location` 1、`link-action` 1、`pdf-action` 1、`link-references` 1 |

`serc-battery-07.doc` 的字面五字符组与先出现的 `serc-battery-05.doc` 重合 1389/1389，只保留先出现的一份。

## 来源与使用范围

| 发布目录 | 格式与份数 | 页数 |
| --- | --- | ---: |
| [京都大学网站授课资料 · 数据分析](https://stat.sys.i.kyoto-u.ac.jp/titech/class/gakubu200603.html) | PPT 1 | 4 |
| [威斯康星大学麦迪逊分校 · 经济学](https://users.ssc.wisc.edu/~ekelly/econ101/homeworkpagefall2009.html) | DOC 3 | 18 |
| [日本国土交通省九州地方整备局川内川河川事务所 · 防灾](https://www.qsr.mlit.go.jp/sendai/bousai_info/kyouzai/program/index.html) | DOC 1 | 1 |
| [卡尔顿学院 SERC · 海洋可持续性](https://serc.carleton.edu/integrate/teaching_materials/sustain_ocean/assessment.html) | DOCX 6、PPTX 1 | 32 |
| [卡尔顿学院 SERC · 稀土资源](https://serc.carleton.edu/integrate/teaching_materials/mineral_resources/activity2-2.html) | DOCX 2、DOC 1 | 8 |
| [弗吉尼亚理工学院 · 操作系统](https://courses.cs.vt.edu/~cs3204/spring2006/gback/lectures.html) | PPT 2 | 21 |
| [巴西弗鲁米嫩塞联邦大学 · 人工智能](https://profs.ic.uff.br/~bianca/ia/) | PPT 4 | 103 |
| [巴西伯南布哥联邦大学 · 数值计算](https://cin.ufpe.br/~if215/slides/2014-1/) | PPTX 1 | 10 |
| [茨城大学 · 计算机网络](https://fm.ee.ibaraki.ac.jp/Kougi/Network17/Memo/index.html) | PPT 2 | 54 |
| [卡尔顿学院 SERC · 电池矿物资源](https://serc.carleton.edu/integrate/teaching_materials/mineral_resources/activity2-1.html) | DOC 1 | 2 |
| [卡尔顿学院 SERC · 地质学](https://serc.carleton.edu/integrate/teaching_materials/mineral_resources/unit5.html) | DOC 1 | 2 |
| [卡尔顿学院 SERC · 采盐](https://serc.carleton.edu/integrate/teaching_materials/mineral_resources/unit4.3.html) | DOCX 1 | 2 |
| [英属哥伦比亚大学 · 地球科学](https://www.eoas.ubc.ca/courses/eosc112/S07/Lec/) | PPT 2 | 27 |
| [犹他大学 · 数学 1030](https://www.math.utah.edu/lectures/math1030.php) | DOCX 6 | 14 |
| [犹他大学 · 数学 1050](https://www.math.utah.edu/lectures/math1050New/) | DOCX 4 | 29 |
| [台湾大学 · 数字语音处理](https://speech.ee.ntu.edu.tw/DSP2021Autumn/) | PPT 1 | 2 |
| [多伦多大学 · 数据结构](https://www.cs.utoronto.ca/~tabrown/csc263/) | PPTX 2 | 45 |
| [亚利桑那大学 · 语言学](https://sandiway.arizona.edu/ling581-26/) | PPTX 2 | 31 |
| [伊利诺伊大学厄巴纳－香槟分校 · 系统编程](https://courses.grainger.illinois.edu/cs241/sp2009/) | DOC 1 | 4 |
| [马萨诸塞大学阿默斯特分校 · 语言学](https://people.umass.edu/partee/HSE_Web_14/materials/index.html) | DOC 2 | 4 |
| [卡尔顿学院 SERC · 沉积岩](https://serc.carleton.edu/integrate/teaching_materials/mineral_resources/unit4.html) | DOC 2 | 6 |
| [芝浦工业大学 · PN2 课程](https://www.cs.ise.shibaura-it.ac.jp/~sasano/lecture/lecture.html) | PPTX 4 | 133 |
| [英属哥伦比亚大学 · W13 课程](https://www.cs.ubc.ca/~nickhar/W13/) | PPTX 1 | 22 |
| [密歇根大学 · 离散数学](https://www.eecs.umich.edu/courses/eecs203/refs.html) | PPTX 2 | 37 |
| [密歇根大学 · EECS 583](https://web.eecs.umich.edu/~mahlke/courses/583f22/lectures.html) | PPTX 4 | 115 |
| [加州大学圣迭戈分校 · 离散数学](https://cseweb.ucsd.edu/classes/fa20/cse20-a/) | PPTX 3 | 23 |

### 来源说明与限制

- 出处为[日本国土交通省九州地方整备局川内川河川事务所](https://www.qsr.mlit.go.jp/sendai/bousai_info/kyouzai/program/index.html)。[该站说明](https://www.qsr.mlit.go.jp/sendai/copy.html)原则上按公共数据利用规约 PDL 1.0 使用，保留署名和例外。兼容性检查自行提取了文字和缩小的印刷参照，机构未参与评价。
- 卡尔顿学院 SERC 的[教学资料](https://serc.carleton.edu/integrate/teaching_materials/mineral_resources/student_materials/index.html)需逐件看授权。部分页面及附件明确标注 [CC BY-NC-SA 3.0](https://creativecommons.org/licenses/by-nc-sa/3.0/)，包括[大陆边缘课堂作业](https://serc.carleton.edu/margins/minilessons/32959.html)、[沉积岩单元](https://serc.carleton.edu/integrate/teaching_materials/mineral_resources/unit4.html)和[可持续农业教学表](https://serc.carleton.edu/integrate/teaching_materials/sustain_agriculture/assessment.html)。第三方插图和特别说明另计。
- 其他课程目录只标明公开来源。仅在有权使用对应材料的环境做本地兼容性评估，不推定公共领域或商用再分发许可。仓库保留来源、审核数值和摘要。原文、原件、PDF、提取文字、图像、临时副本与现场结果均限忽略目录 `artifacts/current-office-classroom/`，禁止打入应用、发布附件或上传文档服务。
- [日本消费者厅](https://www.kportal.caa.go.jp/shohisha-ryoku/teaching_materials.html)说明了课堂消费教育和教师编辑范围。其 14 对在候选分母中单列，核实条款后已清除当时预取的 8 对缓存，未送入校验器或阅读器，后续脚本不再请求其文稿。另有一条 Office 链接返回 401，保留记录且不再尝试登录。
- [台湾地区图书馆工作坊](https://www.nlpi.edu.tw/StaticPage/class-workshops)参照[网站开放声明](https://www.nlpi.edu.tw/StaticPage/open-data-statement)列明来源。6 对中有 1 对超出大小限制、1 对原件重复、4 对印刷正文不足。[台北市立成功高级中学](https://www.cksh.tp.edu.tw/teaching/english/%E8%8B%B1%E6%96%87%E7%A7%91%E7%99%BE%E5%AF%B6%E7%AE%B1/)的一份讲义原件返回 404。
- 仅做目录调研、没有列入 408 对的其他材料包括[使用条件另有限制的壽山高中](https://www.sssh.tyc.edu.tw/privacy/%e8%91%97%e4%bd%9c%e6%ac%8a%e8%81%b2%e6%98%8e/)、[涉及家庭与健康信息的学校通知](https://www.city.funabashi.lg.jp/kodomo/gakkou/005/p011401.html)、[注明学生用途的吉林大学资源](https://smdlab.jlu.edu.cn/kcjs.htm)及[转至外部网盘的厦门大学资源](https://dblab.xmu.edu.cn/post/bigdataintroduction/)。

## 离线复核与重建

本机使用 Node 24.21.0、Python 3.13.8、PyMuPDF 2.0、pypdfium2 4.30.0、PDFium 126.0.6462.0 和 Pillow 12.3.0。按[既有流程](OFFICE-VALIDATION.md#复核流程)提供本机 JDK 17 与 Apache POI 6.0.1。无需桌面 Office。

```powershell
node tools/office-classroom/check-listings.mjs
python.exe -B tools/office-classroom/check-templates.py
node tools/office-classroom/audit.mjs
```

首条只复核最初的 28 对候选链接，与本批完整审查区分。第二条用自造文字测试临界值、重复字符、Unicode 规范化和数字折叠。末条在已有缓存上校验锁定清单、文件摘要、参照、近似模板和容量，全程不导入阅读器。

若已确认有权取得材料，缺少缓存时可在仓库根目录执行以下步骤。第一条核查发布页并只取已选附件，缓存完整且已验证过发布页时去掉 `--fetch` 即可离线复核。

```powershell
node --use-env-proxy tools/office-classroom/prepare.mjs --fetch
python.exe -B tools/office-classroom/verify.py
node tools/office-classroom/audit.mjs
```

初次调研用 `prepare.mjs --fetch --survey` 和 `verify.py --survey` 复核全部候选。追加阶段的 `--append` 复用未变目录的链接证据与既有下载失败记录。第二次完整离线核验以 `verify.py --survey --pin` 逐项比对上轮结果，并只在没有现成锁时创建一次。外站内容变化、文件缺失、摘要或页码不符时应保留原锁并报告差异。下载阶段限制为 384 MiB，参照、输入和浏览器数据共享 960 MiB 预算，留出 64 MiB 余量。

## 首测与后续回归

```powershell
node tools/check-courseware-browser.mjs --office-classroom --windows-ink
node tools/office-classroom/report.mjs --freeze
```

首测单独执行，原始 `browser-first.json` 和去除原文后的 `baseline.json` 均只创建一次。首测若低于门槛仍保留完整失败清单。复测时第二条去掉 `--freeze`，使用 `browser-report.json` 和现场截图。首次测量后若据此修复引擎，此集后续表现均按回归统计。

每份材料要成功打开、总页数吻合、命中检索词，同时逐页文字召回达到 0.90，版式重合得分达到 0.65，宽高比相对偏差至多 5%。另报版式得分达到 0.90 的页数。批注导出 PDF 必须保留可编辑笔迹并经 Windows 独立解码复核。各格式分别按整份文稿计算 90% 达标线。该流程只验证共享查看器和这条批注路径，手机、平板的字体、内存、触笔定位、系统集成和原生 Office 格式回写仍要独立测试。

## 首测前冻结指纹

| 项目 | SHA-256 |
| --- | --- |
| 来源计划的紧凑 JSON | `cde5f5bf98dd1394216e74726c5308583d95fdc6d67a40a087e3e2ebc5a895fd` |
| `files.json` | `917cc98088ef35c04e23575df86f985f199f63cc46a1a729992f6a106ffd0725` |
| 本地 `manifest.json` | `e6fc599fea716a72888af7d5435c4771d9fa3d52abb2856755cefe479718e9c9` |

两遍完整筛查结果相同。按选中清单从本地缓存重建的独立参照也通过审核。首测前缓存 299,004,671 字节，校验输入 85,698,512 字节。独立重算后，保留文稿之间的最高五字符组重合度为 0.4303，折叠数字后为 0.4566，两项都来自 `wisc101-06.doc` 和 `wisc101-08.doc`。

## 冻结首测结果

2026-12-27 使用 Edge 159，在共享引擎 `88875010` 上得到[不可覆盖的首测记录](../tools/office-classroom/baseline.json)。63 份均可打开，生成 764 页，Windows 能从每份批注 PDF 中读回可编辑墨迹。逐页判定以出版方的 749 页为分母，其中 648 页同时满足文字、版式和比例要求。整篇通过率为 **38/63（60.3%）**，四种格式均未达标。

| 格式 | 文稿通过 / 总数 | 页数相符的文稿 | 出版页数 | 输出页数 | 文字 ≥ 0.90 | 版式 ≥ 0.65 | 版式 ≥ 0.90 |
| --- | ---: | ---: | ---: | ---: | ---: | ---: | ---: |
| DOC | 7/12 | 8 | 39 | 43 | 27 | 29 | 20 |
| DOCX | 11/19 | 14 | 81 | 92 | 56 | 62 | 28 |
| PPT | 6/12 | 12 | 211 | 211 | 205 | 195 | 89 |
| PPTX | 14/20 | 20 | 418 | 418 | 414 | 383 | 246 |
| 总计 | 38/63 | 54 | 749 | 764 | 702 | 669 | 383 |

三份原件与出版方的打印纸张比例不同。`uiuc241-08.doc` 转换后的页框为 12,240 × 15,840 twip（Letter），出版 PDF 为 595 × 842 pt（A4）。`az581-10.pptx`、`az581-12.pptx` 的 `p:sldSz` 均为 12,192,000 × 6,858,000 EMU（16∶9），出版 PDF 采用 792 × 612 pt（横向 Letter）。三份均保留在分母内。阅读器沿用原稿页框，避免将额外的打印白边带入批注坐标。

## 共享引擎回归

2026-12-27 使用引擎 `90f2cf67` 复测，**48/63 份整篇达标（76.2%）**。63 份均可打开，输出 754 页，每页可从批注 PDF 回读墨迹。出版方 749 页中的 682 页同时达到文字、版式和比例要求，有 435 页版式分数达到 0.90。四种格式在这一组的整篇通过率均低于 90%。

| 格式 | 文稿通过 / 总数 | 所需通过份数 | 出版页数 | 输出页数 | 文字 ≥ 0.90 | 版式 ≥ 0.65 | 版式 ≥ 0.90 |
| --- | ---: | ---: | ---: | ---: | ---: | ---: | ---: |
| DOC | 8/12 | 11 | 39 | 42 | 36 | 34 | 30 |
| DOCX | 17/19 | 18 | 81 | 83 | 72 | 72 | 56 |
| PPT | 7/12 | 11 | 211 | 211 | 210 | 198 | 91 |
| PPTX | 16/20 | 18 | 418 | 418 | 414 | 385 | 258 |

本轮修复了 Word 段落间距、手动换行、公式字号、VML 组合图、旋转插图及表格内容控件。PowerPoint 补齐了自由曲线、主题字体、日文分行、禁止自动换行的文本框，以及旧数学字体字符。仍有 Word 分页、旧幻灯片母版和动画、PPTX 正文布局及原稿与打印页框比例的差异。首测阈值和入选清单沿用原记录。

### 拼页讲义的打印边框

另用 `python.exe -B tools/office-classroom/print_frames.py` 核对拼页 PDF 里的打印边框。脚本验证冻结清单、PDF、参照 PNG 和实测 JPEG 的指纹，只对带有独立外框路径的页面逐页比较内侧版式，保持原报告和分母。

6 份拼页讲义均含打印外框。排除已核实的外框后，`vt3204-05.ppt`、`uff-ai-03.ppt`、`uff-ai-09.ppt`、`uff-ai-15.ppt` 的逐页文字和内侧版式全部达到门槛。`vt3204-11.ppt` 仍有 1 页文字召回不足。内侧版式属于诊断数据，严格整篇统计以原始出版页面为参照。
