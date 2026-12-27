# 公开文档阅读回归

[Apache POI 文档样本](https://github.com/apache/poi/tree/6776fd3a34045d7cb1b2f9539b34ef9dccddbc59/test-data/document)与[演示样本](https://github.com/apache/poi/tree/6776fd3a34045d7cb1b2f9539b34ef9dccddbc59/test-data/slideshow)各 12 份。四种扩展名各 6 份，包含 Word 6、Word 95、脚注、三栏页眉页脚、母版、分节、SmartArt、图表和图形。文件清单、提交和摘要见 [files.json](files.json)。没有把第三方文件或提取文字放进应用或 Git。

在仓库根目录使用 Node.js、JDK 17、Gradle 8.11.1 和 Chromium 内核浏览器执行。首次获取样本和 Maven 依赖需要网络。使用 [Apache POI](https://poi.apache.org/) 作为独立的文字与页数参照，Java 工具与两个客户端的构建相互独立。

```powershell
node tools/office-public/fixtures.mjs --fetch
gradle.bat -p tools/office-public --project-cache-dir artifacts/current-office-public/gradle-cache reference
node tools/check-courseware-browser.mjs --office-public
```

第二次可省略 `--fetch`，给 Gradle 增加 `--offline`。校验器会拒绝与清单摘要不同的文件。文件、参照和结果均位于 `artifacts/current-office-public/`。公开样本只进入 POI 和隔离的本地浏览器测试，不交给桌面 Office 自动化。

- Word 以全文的相邻字符对召回率为准。DOCX 读取可见文字及脚注、尾注，避免计入提取器添加的调试标记。POI 不提供 Word 印刷分页，本组不判 Word 页数和版面相似度。
- 演示文稿的页数须与 POI 一致，逐页检查正文及表格。正文为空时仍检查演示文稿是否有实际画面。母版、图表和 SmartArt 的文字覆盖受参照提取器限制。
- 文字经 NFKC 规范化，忽略标点与空白后按重复次数统计相邻字符对，每个比较单位至少召回 90%。每份文件还要能渲染画面，并通过 PDF 批注与图层回读。四类分别要求至少 90% 文件通过，六份样本中有一份失败即报错。
- 2026-12-27 初测 22/24。修复 PowerPoint 分节索引误判，改正脚注参照提取后 24/24 通过，共渲染 50 页，最低文字召回约 94%。脚注支持复制标号后，参考文字没有标号带来的差异计入了这个结果。此结果只描述这批文件的桌面浏览器实测。印刷版式另见[原生 Office 参照集](../../docs/OFFICE-ENGINE.md)。
