# 幻灯片定向回归

测试使用 Apache POI 与内存构造的 DrawingML 合成案例、[paired 开发集](../../docs/OFFICE-PAIRED.md)或已锁定首测记录的历史组。浏览器入口从本地回环服务加载白名单文件，使用独立 Edge 临时配置、外站域名解析限制及 CSP 事件检查。诊断文件仅存于忽略的 `artifacts/current-pptx-paired/review-*`，不覆盖正式测试结果。课件原件、画面及诊断缓存均仅供本地复核，不得提交或随包发布。

## 可复现的合成测试

```powershell
python.exe -B tools/office-slide-review/inspect.py generate
node tools/office-slide-review/legacy.mjs
node tools/office-slide-review/probe.mjs --synthetic --name=group-text
```

第一条命令复用项目已缓存的 JDK 17 与 POI 类路径，本地生成含三层嵌套组和反转母版配色记录的旧格式 PPT。第二条命令在没有 Worker 的 Node 环境调用项目本地转换器，先后验证 PPT、冲突配色、带旧扩展名的 OOXML 与 PPS 之间的独立性。

第三条命令验证 Edge 中真实 Worker 的转换结果，以及 1800 与 360 像素长边下的外框、内部圆形、五个色块和文字。其余检查用内存构造的占位符与画布模型覆盖段前段后、字距、字体与母版配色继承、百分比自适应、固定行距、重复处理、项目符号、悬挂缩进、溢出与裁剪、表格透明度、静态墨迹预览、母版图片关系冲突和页脚。64 项浏览器断言保存到对应目录的 `checks.json`，任意断言失败均退出非零。

## 开发课件复核

```powershell
node tools/office-slide-review/probe.mjs --prefix=spring518- --pages=1,7,17,19 --name=spring
node tools/office-slide-review/probe.mjs --prefix=planning- --name=planning
```

浏览器读取开发组的 manifest 前会检查原件、出版 PDF 和参照图散列。筛选仅限定诊断对象，选定文稿的所有页面都按正式浏览器脚本对照，含动画末帧。参数 `--pages` 指定额外保留截图和转换前后结构的页码，从 1 起算。该命令不执行 Windows 批注解码，不计入正式合并验收。

## 已锁定首测的历史组

仅在 [blind](../../docs/OFFICE-BLIND.md) 或 [validation](../../docs/OFFICE-VALIDATION.md) 单独完成首测后使用。入口要求显式指定前缀，先校验首测记录中的清单、参照文件和文档次序，再按原验收脚本读取已准入文稿。命令只写入各自的诊断目录。未锁定的样本、无记录的新批次和未准入的候选均不接入此入口。

```powershell
node tools/office-slide-review/probe.mjs --after-blind --prefix=uk-,py4e-,cos518- --name=blind-modern
node tools/office-slide-review/probe.mjs --after-blind --prefix=umd- --name=blind-legacy
node tools/office-slide-review/probe.mjs --after-validation --prefix=cornell-15-29,cornell-15-92,cornell1110-25 --pages=1,13 --name=colors
node tools/office-slide-review/probe.mjs --after-validation --prefix=fsa-conference,umbc-,uva-,saga-cs --name=templates
node tools/office-slide-review/probe.mjs --after-validation --prefix=stan-106-,waterloo341 --name=annotations
```

## 实现依据

- [MS-PPT 术语表](https://learn.microsoft.com/en-us/openspecs/office_file_formats/ms-ppt/ef463dad-817f-4790-9a50-19783cd08827)定义旧 PPT 的主单位为每英寸 576 个。转换器有时混用主单位和 EMU。仅在嵌套组显著超出父组、四个坐标都落在对应换算网格且修正后的边界匹配父组时执行换算。保持组 ID 及绘制顺序。
- [DrawingML 自动适应](https://learn.microsoft.com/en-us/dotnet/api/documentformat.openxml.drawing.normalautofit)规定按百分比缩放字号，对百分比行距减去指定幅度。固定点值行距保留原值。
- [DrawingML 正文属性](https://c-rex.net/samples/ooxml/e1/Part4/OOXML_P4_DOCX_bodyPr_topic_ID0EMGMKB.html)中 `spcFirstLastPara` 控制首段之前和尾段之后的留白，省略时默认关闭。[Wingdings 对照表](https://www.charsets.org/wingding.htm)用于核对旧文件圆点与菱形的码位。
- [MS-PPT 母版配色记录](https://learn.microsoft.com/en-us/openspecs/office_file_formats/ms-ppt/b2dc5c0a-6b93-4e40-a06a-c51b17f32b7a)包含 DrawingML 颜色映射。转换为版式时，仅读取可验证的四种深浅色角色。至少两个唯一形状标识一致才能恢复背景和继承色。遇到冲突、单一标识或显式覆盖时保留文稿设置。
