# 桌面 Word 字体压力测试

用相同的本地 DOC、DOCX 和出版 PDF 参照，在桌面无头浏览器里观察替换字体后的分页与段落位置。结果可以用于排查跨端批注错位。测试没有模拟移动 CPU、ArkWeb、Android WebView 或设备字体配置，不能替代真机验收。

## 运行

从仓库根目录运行。第一条在内存中生成样本做专项回归。第二条默认完整测试两轮。第三条只检查单文档。

```powershell
node tools/office-font-audit/run.mjs --cases
node tools/office-font-audit/run.mjs
node tools/office-font-audit/run.mjs --runs=1 --prefix=form-zh
```

- 使用 Node 24、桌面 Edge 或 Chromium、7-Zip、Python 3 和已安装的 fontTools。可通过 `AUDIT_BROWSER`、`AUDIT_7Z`、`AUDIT_PYTHON` 指定程序。
- `--cases` 只需要渲染器和本地字体环境。用 JSZip 在内存中构造 DOCX，核对表格行高、字距、换行、字体继承、标点压缩和 4096 项处理上限，结果只输出到控制台。
- 原件对照使用已准备好的 `artifacts/current-office-paired` 和 `tools/office-paired/files.json`。原件、出版 PDF、参考图片和文本经过现有 `pairedCases` 的哈希校验。工具不下载文件。
- 使用本地 Android 28 SDK 默认 x86 镜像。SDK 按 `ANDROID_HOME`、`ANDROID_SDK_ROOT`、`.android-cache/sdk` 顺序定位，也可以通过 `AUDIT_SYSTEM_IMG` 指向该版本的 `system.img`。镜像内的 Roboto、Noto Serif、Noto Sans Thai 和 Noto CJK 只读到内存。CJK 集合按该镜像的 `system/etc/fonts.xml` 使用简体中文的第 2 号索引。未安装字体，也没有把字体写入报告、客户端或仓库。
- 如果 `%LOCALAPPDATA%/Microsoft/Windows/Fonts` 或 `AUDIT_OPEN_FONTS` 目录中已有 Fira Sans 与思源黑体 SC 的 Regular、Bold 文件，将加测 `fira-han`。具体文件名见 `fonts.mjs`。
- 脚本只向独立临时配置的浏览器提供随机回环地址，字形检查只使用该子进程的私有管道。每轮浏览器测试结束会清理临时配置。请勿指向已有的浏览器会话。
- 结果为 `artifacts/current-office-font-audit/audit.md` 及 `audit.json`。指定前缀时，两份文件名会带上该前缀。`--runs` 接受 1 到 5 轮测试。正式验收成绩不会受影响。

## 字体条件

| 场景 | 强制字体顺序 |
| --- | --- |
| native | 产品原有字体策略和当前桌面系统字体 |
| android-sans | SDK 的 Roboto、Noto Sans Thai、Noto Sans CJK SC |
| android-roles | 在 android-sans 基础上，常见行内衬线声明改用 SDK 的 Noto Serif、Noto Sans Thai、Noto Serif CJK SC |
| fira-han | Fira Sans、Noto Sans Thai、思源黑体 SC、Noto Sans CJK SC |

后三种场景等渲染器写入原始字体栈后再覆盖计算字体，保留文档中的字体声明、字号、字重和页边距。浏览器仍可能为缺字调用系统字体。`glyphs` 记录把正文可见文字按计算字体族和字重去重后，浏览器在探针上实际选择的字体与字形数。这个数字既不等于全文频次，也无法保证导出图的每个字都采用同一字形。开源替代栈用于衡量另一个字体组合的影响，未使用鸿蒙专有字体。

## 指标

- 每轮先测桌面基线，再轮换其他字体栈的顺序。采集开始前用一份 DOC 和一份 DOCX 预热，预热耗时单列在 `startup`。首屏从本地字节交给渲染桥开始，包含旧格式转换、排版和第一页图片传输。后续页使用 `api.page`。翻页不含参照比较。轮询与浏览器克隆自定义字体有额外开销，时间只供同机诊断。
- 原件整篇和逐页召回、同页布局来自现有 `officeComparison`。多页、缺页独立计数，不对缺失页面伪造对比分数。边界偏移为相对同轮桌面基线累计归一化字符数的最大绝对差。报告没有正文、原始坐标、页面截图或正式通过阈值。
- 根据 `data-office-source` 匹配只出现一次且文字相同的段落。统计首个字母、汉字或数字是否换页。仍在同页时，比较归一化首字起点，按基线页宽高比换算欧氏偏移距离。JSON 的 `anchors.median`、`p90` 和 `max` 以页高为 1。不同字体组合的有效配对总数可能不同。
- 运行开始时锁定共享渲染文件的内存内容。比较报告时应同时核对渲染器、原件清单和字体摘要。
