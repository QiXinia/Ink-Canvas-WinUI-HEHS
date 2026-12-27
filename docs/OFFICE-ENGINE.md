# 安卓与鸿蒙的本地 Office 阅读引擎

两端都从 [courseware 目录](../harmony/entry/src/main/resources/rawfile/courseware) 加载同一份网页和脚本。移动端只读取用户选择的文件，解析、版式计算、页面绘制和批注合成都在设备内完成。桌面 Office 仅参与合成测试样本及生成参照页。

## 维护入口

| 位置 | 负责的工作 |
| --- | --- |
| [共享契约](../shared/courseware/contract.json) | 文件类型、内部网址、资源及 MIME 白名单、传输上限、桥接方法名 |
| [鸿蒙 OfficePageSource](../harmony/entry/src/main/ets/pages/OfficePageSource.ets) | ArkWeb 资源拦截、分块传输、位图、缩略图和文字读取 |
| [安卓 OfficeBridge、OfficeSession](../android/app/src/main/java/hehs/inkcanvas/qiqi/features) | WebView 请求拦截、会话串行化、内容检查和本地阅读 |
| [安卓打包规则](../android/app/build.gradle) | 同步共享目录。APK 内将 `x2t.wasm.gz` 改名为 `x2t.wasm.gzip` 以保留 gzip 字节，网页请求名保持原样 |
| `renderer.html`、`renderer.js` | 库的加载顺序、归档检查、候选文档和当前文档的切换、按页输出 |
| `legacy-office.js` | 调用随包的 x2t WebAssembly。DOC 转成 DOCX，PPT 和 PPS 转成 PPTX。转换目录只在内存中存在 |
| `office-content.js` | XML、包内关系、预览副本、段落保留格式编辑、动画阶段及媒体信息 |
| `office-word-margins.js` | 按分节和页码切换首页、奇偶页页眉及页脚，更新当前页码、总页数和本节页数。保留锁定、嵌套及无法识别的域 |
| `office-word.js` | 解析 Word 渲染模型，处理分页、多栏、列表编号、脚注与尾注、表格、字体、图片、图形及文本框 |
| `office-word-text.js`、`office-word-shapes.js` | 文本框段落、注音、内嵌表格、组合图形、裁剪图片和文字样式 |
| `office-slides.js`、`office-charts.js` | 母版与版式继承、组合图形、旧版预览图、图表数据缓存、本页文字 |
| `office-drawing.js`、`office-tables.js` | 主题颜色、形状轮廓、文字方向、单元格样式与边框 |
| `office-vector.js`、`office-tiff.js`、`office-diagrams.js`、`office-math.js` | WMF、EMF 和 TIFF 图像、SmartArt 缓存图形和公式 |
| `pdf-editable-ink.js` | PDF 批注章读写和页面整理，原文档与新页映射由两端宿主传入 |

增加资源或桥接方法时，先更新契约和网页入口，再运行 `node tools/gen-courseware-contract.mjs`，提交生成的两端声明。用 `node tools/gen-courseware-contract.mjs --check` 检查漂移。不要在两个平台目录各自修补同一解析逻辑。

## 会话、页面和批注

1. 先调用 `begin(size)`，再按序调用 `append(base64)`。文件上限 48 MiB，传输块为 196608 字节。旧格式转换后的包也受文件上限约束。
2. `open(kind, firstPage)` 返回请求号。宿主依次调用 `status(id)`、`take(id, offset, length)`、`clearResult()`，每次只运行一项任务。页面从 0 开始计数。首次结果为页数、实际页码和首帧。宿主校验成功后才调用 `commit()`，失败或取消时调用 `discard()`。关闭会话用 `close()` 释放页面、画布和查看器。
3. `page(index, stage, maxEdge)` 输出 JPEG、备注、切换信息、动画阶段数和媒体清单。省略长边上限时使用 1800 像素，缩略图可传 240。Word 放大倍数最多 1.5。演示文稿使用最终动画阶段生成完整静态背景。翻页、缩放或切换缩略图时，批注坐标始终以文档和原页面为准。
4. `textPage(index)` 返回当前页可提取的文字。Word 按渲染页分行，幻灯片包括可见母版文字、表格、图表标签和缓存数值。图片形式的图表没有可提取的数据。鸿蒙优先保留 Word 正文样式和手工分页，涉及独立文字部件时从渲染页补读。
5. `paragraphs(offset)` 和 `replaceParagraph(index, text, page)` 只处理适合编辑的 Word 段落。新包排版成功后才替换当前包。`wordFile()` 导出 DOCX。页面墨迹由宿主保存，也可以通过共享 PDF 桥生成带可编辑笔迹的副本。当前没有向原始 DOC、PPT 或 PPTX 写入原生 Office 批注的功能。

鸿蒙的 [NativePresentation](../harmony/entry/src/main/ets/pages/NativePresentation.ets) 只在 WebView 不可用或查看器初始化、首帧绘制失败时，尝试读取简单的静态 PPTX 或 PPSX。它要求显式位置和受支持的样式，且保留文件大小及解包限制。取消、传输错误、超限和归档预检失败不会进入这条路径。

## 兼容性和资源边界

- 网页资源来自 `https://courseware.inkcanvas.invalid/` 对应的应用内资源拦截器。预览副本去掉外部关系，原始 Word 包保留外链供另存时使用。图表读取文件内的数据缓存。旧版 OLE 对象只显示内嵌图片，不执行对象，也不打开其关联应用。嵌入的 HTML 分块不参与渲染。
- 打开 OOXML 前检查 ZIP 目录、部件名、本地记录及声明大小。每个包最多 15000 个条目，单条目解压声明上限 64 MiB，累计 192 MiB，页数最多 1000。旧版转换器优先使用系统 gzip 解压，缺少该能力时通过已打包的 JSZip 处理转换器自身的固定 gzip 资源。
- Word 排版先等待本地字体和内嵌图片就绪，再按实际文字行与表格行度量。文档网格按 [SnapToGrid](https://learn.microsoft.com/en-us/dotnet/api/documentformat.openxml.wordprocessing.snaptogrid) 设置处理。连续节结合 [SectionType](https://learn.microsoft.com/en-us/dotnet/api/documentformat.openxml.wordprocessing.sectiontype) 和页面尺寸判断能否合页。字体栈保留文档声明的字体，再使用设备已有的 HarmonyOS Sans、Roboto、Noto 等候选字体和通用字体族。工程未复制 Windows 字体。
- 按 [字符网格](https://learn.microsoft.com/en-us/dotnet/api/documentformat.openxml.wordprocessing.docgrid.characterspace?view=openxml-3.0.1) 与 [右缩进设置](https://learn.microsoft.com/en-us/dotnet/api/documentformat.openxml.wordprocessing.adjustrightindent?view=openxml-3.0.1) 区分网格字距和字符自身间距。正文和文本框优先展示 [Ruby 注音](https://learn.microsoft.com/en-us/dotnet/api/documentformat.openxml.wordprocessing.ruby?view=openxml-3.0.1) 的基字，搜索既匹配读音也尝试省掉注音再匹配连贯正文。带注音的段落不交给纯文本替换功能。
- Word 按表格网格重排固定列宽、缩进及浮动居中表格。嵌套表格、[纵向合并](https://learn.microsoft.com/en-us/dotnet/api/documentformat.openxml.wordprocessing.verticalmerge?view=openxml-3.0.1)、重复表头、竖排标题和超高单元格共同参与分页。尾行接近页底、有多个单元格记录分页位置且页面溢出时，才会参考原件记录恢复尾行的跨页边界。正文编辑后不沿用缓存的分页信息。
- [锚点顺序](https://learn.microsoft.com/en-us/dotnet/api/documentformat.openxml.drawing.wordprocessing.anchor.relativeheight?view=openxml-3.0.1)和文字背后图形分别处理。组合图形、文本框中的本地 PNG 和 JPEG 按内容识别。独立图片最多 128 个缓存项，单个上限 4 MiB，合计 12 MiB、约 2500 万像素，长边至多 8192 像素。损坏或超限的图片可能留空。TIFF 支持范围见[配对评估](OFFICE-PAIRED.md)。
- Word 按分节的 [PageBorders](https://learn.microsoft.com/en-us/dotnet/api/documentformat.openxml.wordprocessing.pageborders) 属性，在完成分页后绘制页边框。支持按纸边或正文边距定位、只在节首页或后续页显示、置于正文前后。实线、双线、虚线、点线分别绘制，复杂线型和装饰图案使用接近的基础线型。边框不参与正文测量。
- 图表在原图层位置生成静态图像，图表的标题、分类、系列和数值单独保留。每个包最多生成 128 张图表快照，累计处理像素最多 80 × 1024²，图像 Base64 累计上限 16 MiB。缺少缓存、超出预算或暂不支持的图表交回原查看器，显示可能不完整。
- 自定义[制表位](https://learn.microsoft.com/en-us/dotnet/api/documentformat.openxml.wordprocessing.tabs?view=openxml-3.0.1)与[默认制表间距](https://learn.microsoft.com/en-us/dotnet/api/documentformat.openxml.wordprocessing.defaulttabstop?view=openxml-3.0.1)在 Word 正文参与排版。演示文稿按[文本框属性](https://learn.microsoft.com/en-us/dotnet/api/documentformat.openxml.drawing.bodyproperties?view=openxml-3.0.1)、[单元格属性](https://learn.microsoft.com/en-us/dotnet/api/documentformat.openxml.drawing.tablecellproperties?view=openxml-3.0.1)及[主题线条](https://learn.microsoft.com/en-us/dotnet/api/documentformat.openxml.drawing.linereference?view=openxml-3.0.1)分别处理。
- 复杂浮动对象、跨页合并单元格、特殊公式、无缓存的 SmartArt、三维图表、完整动画时间线及依赖外部数据的对象仍可能偏离桌面版。缺少字体时字宽和行高变化可能引起重排。加密、损坏或超过上限的文件不保证可读。

第三方组件的许可文件与资源一起保存。x2t 使用仓库内标注的 CryptPad v9.3.2+4，参见 [许可](../harmony/entry/src/main/resources/rawfile/courseware/x2t.LICENSE)、[开发者署名](../harmony/entry/src/main/resources/rawfile/courseware/x2t.ATTRIBUTION) 和 [对应源码](../harmony/entry/src/main/resources/rawfile/courseware/x2t.SOURCE.txt)。更换二进制时同步核对版本、许可、来源和打包字节。docx-preview、pptxviewjs、Chart.js 等库保持上游文件，兼容逻辑写在共享脚本中。

## 旧格式连续打开与恢复

DOC、PPT、PPS 首次转换时，网页用同源的 `legacy-office.js` 启动专用 Worker。主页面只读取内置的 `x2t.wasm.gz`，Worker 只导入同一资源目录下的 `x2t.js`。两端继续沿用原有 HTTPS 拦截器、白名单和内容安全策略。不会为文档创建脚本地址，也不会访问外部转换服务。

- 连续转换复用一个 WebAssembly 实例。每次转换使用独立的内存文件系统，结束后卸载。任务取消、转换异常或等待超过 18 秒时，页面终止 Worker。空闲 45 秒后也会释放它。下一份文件按需重新初始化。已提交的页面和编辑内容继续保留，批注由宿主管理。
- 如果 WebView 无法启动 Worker 或拦截其脚本，页面会在提交文档之前改用原有的本地加载路径。已提交的失败文件不会在页面线程再次执行。此兼容路径的同步转换无法强制中断，如遇 WebAssembly 致命中止，需要重新打开查看器。
- 旧 PPT 的双色图案使用内存副本处理。转换器读取普通 FAT 链中的 `PowerPoint Document` 流，将引用 DIB 的图案转为平铺纹理。通过压缩包校验后，绘制层按原形状标识恢复前景色和背景色。辅助解析限于 12 MiB 以内的主流和表头直接列出的 FAT 扇区。受支持的绘制对象为矩形和椭圆中的未压缩 1 位 BMP，单个图案最大 128 × 128 像素、4 KiB，每包最多处理 1024 个引用和 256 份不同的纹理。其他画刷、分组、透明度和配色方案可能与原文件有差异。

## 固定样本回归

最近一次完整测试使用 Windows 无头 Edge 159、同一份共享资源（SHA-256 前缀 `90f2cf67`）及 Windows 的独立笔迹解码器。**291 份文档都能打开，290 份通过其所在集合的全部检查，431 页的可编辑批注全部能回读。** 其中有可比较正文的 267 份都达到 90% 召回门槛。其余 24 份不计入正文分母。各集合考察的项目不同，此表内只有合成文档具备逐页桌面排版参照。配对原件的逐页核对结果在下节单列。

| 集合 | 文件通过 | 输出页 | 有可比正文且达标 | 最低正文召回 |
| --- | ---: | ---: | ---: | ---: |
| 桌面 Office 生成 | 82 / 82 | 112 | 82 / 82 | 98.4% |
| python-docx 与 python-pptx 生成，含桌面转换旧格式 | 64 / 64 | 82 | 64 / 64 | 94.7% |
| [Apache POI 功能样本](../tools/office-public/README.md) | 24 / 24 | 50 | 22 / 22 | 93.9% |
| [Apache POI 留出原件](OFFICE-FIELD.md) | 64 / 64 | 115 | 51 / 51 | 90.9% |
| [其他开源项目原件](../tools/office-external/README.md) | 56 / 57 | 72 | 48 / 48 | 92.8% |

| 格式 | 文件通过 | 页数 | 可比较正文达标 | Windows 回读页 |
| --- | ---: | ---: | ---: | ---: |
| DOC | 73 / 73 | 102 | 70 / 70 | 102 |
| DOCX | 73 / 73 | 103 | 70 / 70 | 103 |
| PPT | 73 / 74 | 106 | 65 / 65 | 106 |
| PPTX | 69 / 69 | 112 | 60 / 60 | 112 |
| PPS、PPSX | 各 1 / 1 | 各 4 | 各 1 / 1 | 各 4 |

- **公开原件**共 144 / 145 通过。唯一失败的 `lo-loopNoPause-3832c.ppt` 是原始空白幻灯片，严格的非白画面检查将它记为失败。保留原清单、顺序和阈值。另有 15 份去除外链的 MIT 教学副本，15 / 15 通过，Windows 回读 160 / 160 页，单列且不加入 291 份。
- **排版**用桌面 Office 输出的 194 张参照页比较。页数需完全相符，每页宽高比相对误差最多 5%，非白区域分为 36 × 36 网格，允许一格位置差，双向覆盖 F1 门槛为 0.65。实测中位数 0.983，最低 0.911，194 页均达到 0.90。网格衡量内容分布，不能鉴别所有字形、字距和遮挡。
- **正文**先做 NFKC、忽略大小写并只保留字母和数字，再按相邻字符对重复次数计算召回。合成集逐页对比且必须找到唯一标记。公开原件由 Apache POI 独立提取，Word 比较合并正文，演示稿须张数相同并逐页达标。公开原件另查非白页面。只有 217 份拥有精确页数参照。反向计算的全文精确率均值 94.16%，公开原件均值 89.62%，最低为 0。单字参照、页眉页脚、图表标签和编号等内容范围差异会影响这个值。精确率用于定位多余文字，未纳入通过条件。
- **批注**先逐页绘制 JPEG，再生成带手写图层的 PDF，分别由共享网页和 Windows 读取，检查页数、笔迹、图层、压感及倾角。原始 Office 文档仍在本机。导出的 PDF 以图像为底，原文不会变成可编辑的 Office 段落。
- **适用范围**为以上固定样本与浏览器环境，其中部分样本已经用于修复。无法从该结果推导任意用户文档的覆盖率、原生 Office 还原度或移动设备通过率。真机还需验证字体回退、ArkWeb 和 WebView 拦截、低内存切换、手写位置、旋转及另存重开。参见[鸿蒙云真机](HARMONY-PLUGIN-INTEROP.md#云真机与构建验证)与[安卓设备验收](ANDROID-DEVICE.md)。

## 出版 PDF 对照

[18 份公开配对原件](OFFICE-PAIRED.md)、[41 份另一批原件](OFFICE-BLIND.md)和[76 份出版对照稿](OFFICE-VALIDATION.md)另有同版印刷 PDF，可逐页检查原始页数、正文、布局和宽高比。三组开测时使用的引擎版本不同。首次查验各通过 6、21、36 份。针对问题修复后，用相同版本重跑这三组共 135 份、1,290 页的结果如下。

| 类型 | 整篇达标 | 页数一致的文稿 | 文字和版式同时达标的页 | 布局 F1 ≥ 0.90 的页 | 每页布局 F1 均达 0.90 且整篇通过的文稿 |
| --- | ---: | ---: | ---: | ---: | ---: |
| DOC | 42/43 | 43 | 122/123 | 73/123 | 21/43 |
| DOCX | 40/42 | 42 | 156/160 | 91/160 | 15/42 |
| PPT | 20/20 | 20 | 428/428 | 251/428 | 3/20 |
| PPTX | 30/30 | 30 | 579/579 | 423/579 | 10/30 |
| 合计 | 132/135 | 135 | 1,285/1,290 | 838/1,290 | 49/135 |

每页的正式要求为文字召回 ≥ 0.90、布局 F1 ≥ 0.65、宽高比误差 ≤ 5%。整篇还须页数一致、检索通过，并可从每页 PDF 中回读墨迹。所有 1,290 页的可编辑批注均通过 Windows 回读。两份阿拉伯文的原始拼写与 PDF 字符映射存在差异。另有一份旧 DOC 的第一页在整批测试中文字召回不足，单份检查时通过。以上三组和[第四组课堂材料](OFFICE-CLASSROOM.md)共 198 份，其中 180 份按预先冻结的标准通过。四种格式分别为 DOC 50/55、DOCX 57/61、PPT 27/32、PPTX 46/50。各组首测与回归结果均可用 `node tools/check-office-published.mjs` 核对。

## 在 Windows 复测

首次生成合成样本需要桌面 Word、PowerPoint、Python、pywin32、Pillow、pypdfium2、python-docx 和 python-pptx。生成前关闭桌面 Word 和 PowerPoint。已有样本时跳过生成。公开原件按上表对应说明准备，只用独立提取工具与隔离浏览器处理。测试服务使用本机回环地址，不要放入个人文档。

```powershell
node tools/gen-courseware-contract.mjs --check
python.exe -B tools/office-corpus.py generate
python.exe -B tools/office-holdout.py
dotnet build tools/InkCanvas.VectorGen/InkCanvas.VectorGen.csproj -p:Platform=x64 -c Release
foreach ($set in 'office','office-holdout','office-public','office-field','office-external','office-teaching') {
    node tools/check-courseware-browser.mjs "--$set" --windows-ink
    if ($LASTEXITCODE -ne 0) { throw $set }
}
python.exe -B tools/office-corpus.py verify
node tools/check-mobile-office-results.mjs --windows-ink --external
```

[汇总器](../tools/check-mobile-office-results.mjs) 校验引擎、输入、参照、合成页 JPEG 及报告摘要，检查漏项、重复、次序与 Windows 回读标志，并要求各集合内每种格式至少 90% 通过。逐份报告见 `artifacts/current-office*/browser-report.json`，汇总见 `artifacts/current-office-results.json`。修改共享网页后所有集合需重跑。同组的分格式调试不可代替整组结果。

```powershell
foreach ($area in 'layout','flow','style','legacy','drawing','vector','math') {
    node tools/check-courseware-browser.mjs "--office-$area"
    if ($LASTEXITCODE -ne 0) { throw $area }
}
node tools/check-courseware-browser.mjs --office-diagram --public-diagrams
```

专项检查像素、文字顺序、编辑另存、取消、恢复、资源上限与离线边界，独立于文档通过率。新增功能优先在共享渲染器中实现，再补两端桥接和验收样本。

## SmartArt

[共享图示脚本](../harmony/entry/src/main/resources/rawfile/courseware/office-diagrams.js) 从 `dgm:relIds` 找到数据部件，再按 [DrawingML 图示扩展](https://learn.microsoft.com/en-us/openspecs/office_standards/ms-odrawxml/c36c1152-3aec-45e5-8f16-936da2678e5d) 的关系读取文档保存的形状、位置、文字及配色。预览和搜索可以使用这些文字。缺失绘图信息时先尝试包内备用图，最后尝试文字。尚未实现完整自动布局、复杂自定义轮廓和全部字体效果。

[图示专项](../tools/office-diagram-cases.js) 覆盖 19 项合成用例和 3 份公开原件。检查合成帧的颜色和文字，并单独验证原件中共 16 段图形文字。正文提取参照不一定包含图示部件。

## WMF 和 EMF 矢量图

[office-vector.js](../harmony/entry/src/main/resources/rawfile/courseware/office-vector.js) 处理包内普通 WMF、带定位头的 WMF 和 EMF。入口为 `officeContent.localView()`。它按扩展名或包内内容类型识别图片，用 Canvas 2D 解释受支持的绘图记录。预览副本只更换图片关系的目标，保留原关系 ID 和绘图尺寸。同一部件被引用多次时只生成一份透明 PNG。DOC、PPT、PPS 经本地转换后也走这条路径。

支持常用直线、矩形、椭圆、多边形、贝塞尔曲线、剪裁、变换、文本和部分未压缩 DIB 位图。部分合成模式、依赖设备的笔刷、缺失字体及只有 EMF+ 注释的图形仍可能有差异或缺失。不会执行转义指令、PostScript、注释载荷或嵌套文件，也不会访问外链。单图输入最多 6 MiB，全包最多 96 次图片解码、24 MiB 矢量输入和 12 MiB PNG 输出，另有像素、绘图记录、路径和文本预算。

生成上文主集后运行 `node tools/check-courseware-browser.mjs --office-vector`。[矢量图专项](../tools/office-vector-cases.js) 同时核对本地图形像素、DOCX 中的 VML 与 DrawingML、PPTX 的页面坐标、关系复用、异常记录、取消和离线边界。

## Word 与 PowerPoint 公式

[office-math.js](../harmony/entry/src/main/resources/rawfile/courseware/office-math.js) 共用一套 [Office Math 标记](https://learn.microsoft.com/en-us/dotnet/api/documentformat.openxml.math.officemath?view=openxml-3.0.1) 解析和排版逻辑。分式、根式、前后上下标、矩阵、定界符、求和、积分和嵌套表达式按子项的宽度、基线和上下高度绘制。系统字体缺少数学符号时，根号、横线、常用大运算符和括号仍可由路径绘制。

- Word 的 `prepareWord()` 在预览副本中加入临时标记，`mountWord()` 在分页前替换为图像，并保留可检索的等价线性文本。普通段落编辑会跳过带公式的段落，保存其他改动时保留原始 OMML。
- PowerPoint 的 `prepareSlide()` 处理含公式的文字框与占位框，把混排文字和公式按同一基线绘制，复用 `office-tables.js` 的主题色解析，并保留显式字符项目符号、悬挂缩进与段落间距。保留原图形 ID、底色和边框，未旋转图形按内容裁掉透明空白。搜索正文来自同一排版结果，例如 `123/456` 和 `X_3^2`。文档关闭后，按预览包关联的文字缓存可回收。
- 在表格等 Canvas 绘制流程中，`officeMath.equations(scope)` 返回后代中的公式，优先选择外层 `oMathPara`。`officeMath.measure(node, sizePx, ink, pool)` 返回宽高、基线、`text` 和 `draw(ctx, x, y)`，其中坐标为左上角。无法排版时返回 `null`。表格可调用同参数的 `officeMath.cell()`，遇到不支持的表达式时使用 `⟦…⟧` 占位。每份文档共用一份 `officeMath.budget()`，同一项应复用测量结果。

旧版 DOC、PPT 转换后若含 OMML 则使用同一逻辑。若只有本地预览图，仍按图片显示，此时无法从图片恢复可搜索公式。遇到 `mc:AlternateContent` 时优先排版可识别的公式，无法识别时选用包内备用图片。没有可用预览图时会显示明确的提示。不会启动 OLE、宏或域指令。纵排文字、复杂数学字型、特殊强调标记与未支持的公式对象仍可能与桌面 Office 有差异。

当前单式限制为递归深度 36、3072 个排版节点和单个文本项 4096 字符。整份文档还有累计节点、字符、像素和编码输出上限。新增结构时需同时更新排版、线性文本和测试，保留对子项和属性长度的检查。

生成上文主集后运行 `node tools/check-courseware-browser.mjs --office-math`。[公式专项](../tools/office-math-cases.js) 直接核验返回给批注层的 JPEG，例如分数线上下的墨迹、根号横线、上下标位置和矩阵行列。同时检查按页搜索、中文混排、旧版转换、图片回退、修改普通段落后保存、表格单元格测量和恶意输入隔离。浏览器专项按用例计数，与文档集通过率分开。

## 中文桌面 Word 对照

在 Windows 上可以用已安装的桌面 Word 独立生成两份 DOC、两份 DOCX 和对应的参考 PDF。四份共 10 页，覆盖宋体与西文混排、页面行网格、多页课堂表格、重复表头和页脚页码。这组由固定脚本生成，计为中文专项，单独于公开文档集。检查从同一份 Word 文件导出的 PDF、浏览器逐页结果与 Windows 批注回读。

```powershell
pwsh -NoProfile -File tools/check-word-native.ps1
python.exe -B tools/word-native-reference.py
node tools/check-courseware-browser.mjs --office-native-word --windows-ink
```

首次测试四份均可打开并保留批注，四份均有逐页内容或版式缺口。修正宋体行网格和页脚页码框后，两份 DOCX 与一份 DOC 达到原有阈值。仍有一份旧版 DOC 的多页表格在换行和行分布上与桌面 Word 有差异。四份样本的总页数和批注回读均通过。浏览器报告和参考材料保存在 `artifacts/current-office-native-word`。
