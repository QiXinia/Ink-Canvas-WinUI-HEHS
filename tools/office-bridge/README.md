# 移动端 Office 共用联调工具

[鸿蒙生产桥](../office-harmony-bridge/)和[安卓生产桥](../office-android-bridge/)可以分别在桌面运行。两端使用相同的固定合成样本、无头 Edge 和 PDF 检查。这样可以区分生产桥的数据传输差异与共享渲染器本身的差异。设备验收仍需分别运行 ArkWeb 和 Android WebView。

## 快速检查

在 Windows 仓库根目录使用 Node.js 24。第一行仅验证协议和资源清单，第二行会启动一个临时无头 Edge，验证安卓进程使用的逐行通信及两种就绪探测。

```powershell
node --test tools/office-bridge/protocol.test.mjs
node tools/office-bridge/smoke.mjs
```

## 两端结果核对

先按两个平台的说明运行同名套件，再执行对应命令。工具会检查双方是否使用同一批输入、相同浏览器和当前渲染器，核对各端生产桥及测试适配器的源码摘要，确认各自的逐页判据与批注去除检查通过，再按文件和页码核对尺寸、文字召回率与导出的背景 JPEG 摘要。安卓使用 Canvas 缩图，鸿蒙桌面适配器使用 Pillow。工具分别记录两端各项最低值和缩图相关指标的最大绝对差。

```powershell
node tools/office-bridge/check.mjs smoke
node tools/office-bridge/check.mjs full
```

结果保存在 `artifacts/current-office-bridge/smoke.json` 或 `full.json`。输入不齐或运行中断时 `complete` 为 `false`。完成比较后，`differences` 列出不一致的页码和尺寸，存在差异时进程以非零退出。两个套件的文档有重叠，请分别报告。

## 实现与范围

- 两端的生产资源拦截器分别提供 [contract.json](../../shared/courseware/contract.json) 中的资源。启动前检查名称、MIME、原始字节和完整性。测试运行器仅在内存中的入口页末尾加入 `relay.js`，保留原页面的内容安全策略。
- 独立无头 Edge 使用新的临时配置，禁用后台网络、同步和代理，限制域名解析。HTTP 服务只绑定 `127.0.0.1`，使用随机端口和随机路径，校验主机、请求来源与回复序号。没有浏览器调试端口。运行结束后清理本次创建的配置。
- 鸿蒙在同一 Node.js 进程调用运行器。安卓通过标准输入输出逐行交换 JSON。每个资源包含 `name`、`mime` 和 Base64 的 `data`，发送 `{"start":true}` 后获取浏览器与渲染器标识。后续消息每行只有一条经 JSON 编码的生产桥调用，返回一行 JSON 值，输入结束即关闭。
- `protocol.mjs` 只识别两个固定探测式和白名单方法。它解析并检查 JSON 参数，仅把方法名和数据传给渲染器。平台传入的表达式不会作为脚本执行。文件名与网址都不能作为联调命令传入。
- `pdf_page.py` 使用 PyMuPDF 和 Pillow 独立检查每页的整页 JPEG、唯一 Stamp、笔迹可见区域与目标位置。各端移除批注后再比对底图像素。
