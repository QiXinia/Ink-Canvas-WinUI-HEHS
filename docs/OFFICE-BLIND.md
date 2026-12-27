# Office 教材盲测集

本组用发布方的原始文稿和同版印刷 PDF 检查本地阅读与批注。首次运行共享解析器之前，已冻结 [65 对候选的来源和顺序](../tools/office-blind/sources.json)、[筛选决定和指纹](../tools/office-blind/files.json)。入选 **41 份原件，315 个参照页**。[首次盲测](../tools/office-blind/baseline.json) 全部打开，21 份满足全部条件。下文单列首测和后续回归，避免把已调试过的文稿重复计作新样本。

| 格式 | 原件 | 参照页 | 静态组原件 | 被动网页超链组原件 |
|---|---:|---:|---:|---:|
| DOC | 11 | 24 | 11 | 0 |
| DOCX | 16 | 47 | 6 | 10 |
| PPT | 6 | 122 | 6 | 0 |
| PPTX | 8 | 122 | 7 | 1 |
| 合计 | 41 | 315 | 30 | 11 |

静态组共 265 页，超链组 50 页。按主要语言计，英文 28 份，中文 10 份，阿拉伯文 3 份。中文涵盖简体与繁体，均为 Word 文稿。几种入学说明共用译本模板，档案工作纸和职业课程也有系列设计。马里兰大学及普林斯顿大学部分使用了[前次配对测试](OFFICE-PAIRED.md)未选取的其他章节，同一作者与课程的版式可能相似。统计时保留这些来源分组，不能将文件数直接视为独立作者数或随机用户总体。

## 来源和使用边界

本组仅供本地、内部、非商业兼容性评估。下载时逐一校验 Office 和 PDF 链接均出现在对应发布页。精确下载地址在候选清单，原机构保留权利。测试中生成印刷页位图、讲义裁切图和局部调试记录，不代表原机构认可结果。图像、标志、第三方材料遵循各自权利限制。原件、PDF、提取文本、页面位图、屏幕截图和详细报告仅在 Git 忽略的 `artifacts/current-office-blind/`，均不得随仓库、安装包或测试包分发。

| 来源 | 入选内容 | 许可和署名 |
|---|---|---|
| 英国 Food Standards Agency [Safer food, better business 教学资料](https://www.gov.uk/government/publications/safer-food-better-business-teaching-resources-for-colleges) | 16 份，86 页。含练习、测验、培训摘要及不同课程级别的幻灯片 | © Crown copyright 2026。[发布声明](https://www.gov.uk/government/publications/safer-food-better-business-teaching-resources-for-colleges/safer-food-better-business-teaching-resources-for-colleges)。Contains public sector information licensed under the [Open Government Licence v3.0](https://www.nationalarchives.gov.uk/doc/open-government-licence/version/3/). |
| 香港特别行政区政府档案处 [教学资源库分析工作纸](https://www.grs.gov.hk/ws/erp/tc/lessons_and_plans/analysis_ws.html) | 5 份，10 页。繁体中文地图、照片、海报、文件、视像资料分析空表。未取原档案、影片或录音 | © Government of the Hong Kong Special Administrative Region。[使用说明](https://www.grs.gov.hk/en/important_notices.html)允许机构内部准确复制并注明权属和出处，禁止转售或商业分发 |
| 澳大利亚维多利亚州 [入学过渡家庭资料](https://www.vic.gov.au/transition-school-resources-families) | 10 份，20 页。英文、简体中文、繁体中文及阿拉伯文，含事实说明、填写指引和家长信 | © Copyright State Government of Victoria。[版权说明](https://www.vic.gov.au/copyright)采用 [CC BY 4.0](https://creativecommons.org/licenses/by/4.0/)，图像、徽标、第三方内容除外 |
| University of Michigan School of Information 与 open.umich.edu，[Python for Everybody 课程目录](https://www.py4e.com/lectures3/) | 1 份，30 页。第 9 章字典，保留全部署名页 | © 2010– Charles R. Severance。[出版讲义第 30 页](https://www.py4e.com/lectures3/Pythonlearn-09-Dictionaries.pdf#page=30)标明 [CC BY 4.0](https://creativecommons.org/licenses/by/4.0/) |
| Dana Nau，University of Maryland，[2012 年春季自动规划讲义](https://www.cs.umd.edu/~nau/planning/slides/) | 5 份，114 页。第 3 部分导入及第 10、15、20、23 章 | [CC BY-NC-SA 2.0](https://creativecommons.org/licenses/by-nc-sa/2.0/) |
| Michael Freedman，Princeton University，[2017 年春季 COS 518](https://www.cs.princeton.edu/courses/archive/spring17/cos518/syllabus.html) | 4 份，55 页。第 8、10、11、13 讲 | [CC BY-NC-SA 3.0](https://creativecommons.org/licenses/by-nc-sa/3.0/) |

## 冻结过程

1. 按教材类别选择英国职业课程，另取澳洲入学材料的四种语言、PY4E 第 2 至 10 章、马里兰讲义先前未抽取的后续章节、COS 518 第 8 至 14 讲，共 60 对。静态筛查及出版校验得到 25 对，澳洲中文资料因网页超链落选。未查看移动解析器输出，补入档案处全部 5 份空白分析工作纸，并将结构审查确认仅含普通网页超链的候选单列。同一网页上繁体中文指引链接的 PDF 与简体版 PDF 散列相同。按散列去重后该对排除。
2. 最终 65 对中排除 24 对。2 对超出下载限额，1 对 PDF 重复，12 对含活动内容或未获准的外部关系，4 对含链接域，1 对含链接或嵌入对象，1 对被判定带声音或对象，1 对超过 40 张，1 对含活动 PDF 结构，1 对逐张版本匹配失败。排除原因都保留在锁定文件中。原始文件与已有公开样本按 SHA-256 比对，并核对印刷正文、POI 正文和整份图文参照指纹，41 份之间及相对于上一批配对资料均无完全相同项。
3. 仅 [prepare.mjs](../tools/office-blind/prepare.mjs) 在显式 `--fetch` 时读取固定 HTTPS 发布页及文件，限制出版机构域名，拒绝重定向。Office 上限 2,000,000 字节，PDF 上限 5,000,000 字节。只保存发布页散列和已核对的文件名，不执行网页内容。冻结清单在复取时约束原始文件的字节数与 SHA-256。
4. [离线核查](../tools/office-blind/offline.py)复用项目中的 Apache POI 静态筛查程序。Python 通过审计钩子阻止套接字和 HTTP 事件。JDK 17 提取进程使用专门的[权限文件](../tools/office-blind/offline.policy)，启动时检测套接字与 URL 权限均被拒绝。使用本地已安装的 Java 和依赖，不调用 Gradle、桌面 Office 或联网转换服务。
5. 被动超链组先用[结构检查](../tools/office-blind/passive.py)核对所有外部关系。仅接受正文段落或幻灯片文字中列明主机的普通 HTTP(S) 链接。排除外置图片、模板、可执行动作、邮箱、相对地址、凭据和附查询参数的网址。仅为 POI 提取创建临时 ZIP，删除已审计的点击关系，核对可见文字不变，再接受常规静态筛查。临时件随即删除，临时件散列与原件分开记录。印刷 PDF 仅允许同组主机的 URI 链接以及文档内明确指向页坐标的书签。原始超链共 44 处，PDF 对应 46 个点击区域，折行或未打印可点击区域会影响数量。**传给阅读器的始终是哈希匹配的原版 Office 字节。**
6. [出版参照算法](../tools/office-paired/reference.py)用 PDFium 独立读取出版页，不从移动渲染器推测目标页数或排版。两份文本经 NFKC 规范化、转小写并保留字母和数字，按字符多重集合交集除以较长一侧总数。全文至少 80%，有不少于 12 个有效字符的幻灯片逐张至少 70%，并需共享检索标记。入选资料的最低全文重合度 90.969%，最低单张重合度 90.909%。这些值衡量 Office 与 PDF 是否同版。COS 518 第 8 讲由 5 张横向四合一讲义按互不重叠的印刷框取出 19 张幻灯片。每页独立生成长边约 520 像素的参照图。

## 复现配对

首次建立缓存需要访问发布机构。已有缓存时省略 `--fetch`，全程复现锁定的入选文件。测试环境使用 Node 24.21、Python 3.13.8、PyMuPDF 2.0、pypdfium2 4.30.0、PDFium 126.0.6462.0、Pillow 12.3.0 和项目缓存中的 JDK 17、POI 6.0.1。JDK 17 会提示 Security Manager 已弃用。工具依赖这个版本的隔离能力，权限检查失败会停止核查。

```powershell
node --use-env-proxy tools/office-blind/prepare.mjs --fetch
python.exe -B tools/office-blind/verify.py
```

本地离线复核使用下列命令。完整候选审计使用两个命令都加 `--survey`，需要完整的发布页证据及原始缓存。首次建立的锁文件禁止被 `--pin` 覆盖。请勿在首测期间重建缓存。

```powershell
node tools/office-blind/prepare.mjs
python.exe -B tools/office-blind/verify.py
```

本地离线复核得到同一份 315 页参照清单，文件 SHA-256 为 `0678c79a64e5f815bf0b8278660425f475193571c09fe6f24d060383073c63e8`。该指纹对应本机生成的 UTF-8 JSON 和上述依赖版本。冻结及复核时均未调用移动阅读器。另可执行 `python.exe -B tools/office-blind/check-links.py`，在内存中验证被动链接组的原始配对和 14 个拒收条件。

## 首测与复测

[独立测试入口](../tools/office-blind/fixtures.mjs)沿用已有逐页标准。只允许从本机回环地址取用白名单文件。原始 PDF、临时 ZIP 和未入选文件均不提供给浏览器。首次测试使用隔离的浏览器配置，限制域名解析并监听 CSP 阻止外部请求的事件，打开 Windows 批注回读检查。在引擎和样本都冻结后运行。

```powershell
node tools/check-courseware-browser.mjs --office-blind --windows-ink
node tools/office-blind/report.mjs --freeze
```

首测文件 `browser-first.json` 只创建一次。即使未达目标也保留失败数据。第二条命令保存无正文的首测摘要，不覆盖已有摘要。后续复测重新运行第一条，随后使用 `node tools/office-blind/report.mjs`。统计需按格式查看全部文件，并可分开查看静态组与被动超链组。

文稿需成功打开、页数一致、检索标记命中、逐页文字召回至少 90%、逐页版式指标至少 0.65、宽高比偏差不超过 5%，并通过内嵌笔迹与 Windows 解码。每种格式至少 90% 文件同时满足条件才达标。批注在阅读器生成的 PDF 中验证，原生 Office 文件回写、字体差异、真机内存及触笔行为另行检查。首次对照之后的改进应记作回归结果。

## 冻结首测

Windows 无头 Edge 159 在引擎 `60b3e0ae` 上离线运行。41 份原件均可打开，40 份的全文文字召回达到 90%。表中“页数相同”按文稿计，“文字”和“版式”按相同序号的参照页计。版式列反映画面内容占用区域的重合程度。单页布局分达 0.90 的页数单独列出，用于观察高保真表现。

| 格式 | 页数相同 | 文字 ≥ 0.90 | 版式 ≥ 0.65 | 版式 ≥ 0.90 | 全项通过 |
|---|---:|---:|---:|---:|---:|
| DOC | 9/11 | 19/24 | 22/24 | 1/24 | 6/11 |
| DOCX | 7/16 | 18/47 | 25/47 | 6/47 | 3/16 |
| PPT | 6/6 | 122/122 | 121/122 | 102/122 | 5/6 |
| PPTX | 8/8 | 122/122 | 121/122 | 103/122 | 7/8 |
| 合计 | 30/41 | 281/315 | 289/315 | 212/315 | 21/41 |

首测静态组通过 20/30，被动超链组通过 1/11。两组文稿来源、语言和模板不同，仅凭此处的比例无法判断链接的影响。分页多出 13 页，实际生成 328 页，均通过批注回读。额外页不进入 315 页同序对照，所在文稿因页数不符而失败。

## 阿拉伯文的额外核对

`node tools/check-courseware-browser.mjs --office-blind --inspect-text=vic-` 输出文件的 `logical` 项单独比对原始 Word 正文、阅读器 DOM 的正文和 PDF 提取的字符。先做 Unicode NFKC 规范化与小写转换，仅保留字母和数字，排除页眉、页脚的动态页码。该检查不会更改正式分数或替换 PDF 参照。

三份阿拉伯文原件与阅读器的正文字符序列完全相同，依次为 4,045、3,743 和 2,563 个字符。其中 `vic-guide-ar.docx` 直接以原文与出版 PDF 比对，全文相邻字符对的召回率约为 74.55%。PDF 提取结果比原文少 160 个 U+064A 和 54 个 U+0647，多 160 个 U+06CC 和 54 个 U+06BE，另有两个页码。保留原文便于按原词检索。逐页判定仍以印刷 PDF 为准。

## 修复后复测

冻结的 41 份文稿已参与调试。共享引擎 `88875010` 使用同一 Edge 159、相同输入、判据和独立 Windows 解码器重新运行。四种格式在这批回归数据上各自超过 90%。静态组 30/30，被动超链组 10/11。输出与参照均为 315 页，315 页均回读了可编辑批注。具体分组如下。

| 格式 | 页数相同 | 文字 ≥ 0.90 | 版式 ≥ 0.65 | 版式 ≥ 0.90 | 全项通过 |
|---|---:|---:|---:|---:|---:|
| DOC | 11/11 | 24/24 | 24/24 | 14/24 | 11/11 |
| DOCX | 16/16 | 45/47 | 47/47 | 26/47 | 15/16 |
| PPT | 6/6 | 122/122 | 122/122 | 112/122 | 6/6 |
| PPTX | 8/8 | 122/122 | 122/122 | 111/122 | 8/8 |
| 合计 | 41/41 | 313/315 | 315/315 | 263/315 | 40/41 |

唯一未过的是上文的阿拉伯文指南。平均布局 F1 为 0.949，最低 0.687。另有三份 PPTX 的全文反向精确率低于 90%，主要涉及母版或页脚等重复内容。反向精确率用于排查多余文字，未改变首测规则。在浏览器通过的标准仍需手机和平板验证，包括系统字体、前后台切换、内存占用和触笔定位。
