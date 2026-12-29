# 鸿蒙插件适配与 Windows 文件互通

鸿蒙端使用 ArkUI 和 ArkTS。手机竖屏优先保留书写、橡皮、撤销和更多菜单，宽度允许时加入相机或当前课件操作。低高度横屏将工具移到侧边。平板使用触控按钮和可滚动面板，电脑可以展开更多操作。布局按窗口可用空间切换，设备特有能力根据系统返回的设备类型判断。平板接上键鼠后仍按平板能力运行。[移动端功能与维护](MOBILE-PARITY.md)列有各尺寸边界和两端的回归入口。

鸿蒙电脑的“工具 → 分离桌面工具栏”会置顶独立工具栏并最小化白板。点“屏幕笔”会在当前屏幕上打开透明墨迹层，可直接在其他应用的实时画面上书写。点“鼠标模式”后，底层应用接收点击，屏幕上的笔迹继续显示。工具栏独立接收操作，可拖动、擦除、撤销、重做和清屏。点“收回工具栏”会结束本次批注并恢复白板。“屏幕取景”完成选区后打开白板。

从“工具 → 跟随外部窗口”选择目标，或点分离工具栏的“跟”。首次使用时需要授权屏幕截取。应用在本机比较目标窗口的连续快照。全局匹配不足时，使用最新一笔旁边的文字或图像重新估算缩放和位移。窗口隐藏、画面跳变或局部匹配不确定时会暂停跟随，隐藏该窗口的笔迹并恢复点击穿透。再次点“跟”结束会话，恢复普通的屏幕坐标批注。

电脑端用独立 `UIAbility` 配合 `ohos.permission.WINDOW_TOPMOST` 承载透明墨迹子窗和更高层的工具栏子窗。墨迹窗通过 `setWindowTouchable` 切换穿透。工具栏使用项目的 `IconGlyph` 组件和 Windows 版本共用的 Fluent 图标。书写复用现有墨迹控制器和 Canvas 渲染器，支持手写笔压感与倾角。在系统支持 Pen Kit 报点预测时，预测轨迹用于渲染当前笔画的预览。实机笔到屏时延待测。[华为电脑多 UIAbility 悬浮方案](https://developer.huawei.com/consumer/cn/doc/harmonyos-faqs/faqs-arkui-995/) · [窗口接口](https://developer.huawei.com/consumer/cn/doc/harmonyos-references/arkts-apis-window-window) · [Pen Kit 报点预测](https://developer.huawei.com/consumer/cn/doc/harmonyos-guides/pen-point-prediction)

API 26 及以上的平板可从控制中心打开“自由多窗”，再选择“工具 → 分离悬浮工具栏”。工具栏单独占用一个系统子窗，层级和桌面切换时的显示由系统管理。退出自由多窗或点“收回”会恢复窗口内工具栏。若切换应用后子窗没有显示，返回画布可在右下角点“收回工具栏”。平板使用更高的触控按钮，并隐藏屏幕跟随和 MCP 入口。[华为独立子窗开发指南](https://developer.huawei.com/consumer/cn/doc/harmonyOS-guides/subwindow-guide/)

| Windows 模块 | 鸿蒙入口与范围 |
| --- | --- |
| 书写图层 | 画板底栏创建和切换图层。书写、选择与擦除使用当前层，渲染与保存使用整页图层 |
| [随写美化](../shared/mobile/smart-script.md) | 在更多工具或书写设置中调整自动强度、汉字结构和基线。支持套索间距、整理当前图层及逐笔撤销。在线整理限制单笔与邻笔点数，过长输入保留原笔迹 |
| [物理实验室](../shared/physics/README.md) | 按设备能力请求传感器。支持本地曲线和模型、插入带数据的图表、双击回编、同传和云协作演示。导出全部可见数据时使用本地文件 |
| 文稿库 | 工具菜单和画板底栏打开本机文稿库，可搜索、保存副本和打开文件 |
| 时光机 | 文稿库的历史快照，手动创建检查点，恢复前另存当前状态 |
| 云同步 | 使用 Windows 插件对应的自托管服务，支持登录、手动上传和恢复副本，校验下载的大小与 SHA-256 |
| 解析几何 | 公式绘图和交互几何写入有来源、可撤销的白板笔迹；点、线段、直线、射线、圆、多边形、折线、平行线、垂线及中点可编辑。可导入 GGB 的二维点和这些命令。超出映射子集的命令会跳过并报告，GeoGebra 脚本不执行 |
| 白板漫游 | 白板在可变世界坐标中平移、缩放，网格随视角变换；漫游缩略图显示笔迹和原生对象，支持拖拽定位与适合内容。平板采用双层底栏，电脑端提供缩放比例、视图复位和快速适配。板中板支持编辑，并随 ZIP 文稿读写；Windows 和鸿蒙回读已覆盖板中新增笔迹 |
| 图形拓展 | 形状选择面板加入圆角矩形、超圆角矩形和圆角矩形环 |
| AI 助手 | 可选择 HTTPS 网关、Chat、Responses、Anthropic 或 Google 协议。密钥按连接和协议关联，保存在系统 Asset Store。支持文本、图片、PDF、Word、PowerPoint 和 XLSX 附件的本地读取。模型是否能接收图片及调用工具取决于连接设置。仅鸿蒙电脑可从助教调用已连接的 MCP 工具 |
| Word 和 PowerPoint | [离线阅读](OFFICE-ENGINE.md)支持 DOC、DOCX、PPT、PPTX、PPS、PPSX。可查看文字、搜索、翻页、手写和另存带可编辑墨迹的 PDF，支持部分 Word 段落编辑。动画、历史格式和特殊字体的显示受引擎与设备限制 |
| PDF | 支持单页、连续单页和连续双页阅读、跨页笔迹、缩略图整理及写回。未加密 PDF 上的 Ink Canvas 批注可保留图层、笔压、倾角、笔刷属性和填充轮廓。加密 PDF 在文档允许批注时可另存带有原生 Ink 的加密副本。保护状态未知的文件按只读打开。见[批注恢复](MOBILE-INK-RECOVERY.md) |
| 视频展台 | 在应用内安装展台资源包，支持离线、从文件和在线安装。拍照或图库取图后可定格、批注并插入白板。实时取景依赖相机权限和兼容的预览流。纸张扫描另提供纸边预览、四角校正与增强 |
| [跨端笔迹插件](INKCAST.md) | 离线模板导入和导出，局域网配对后与 Windows 互传笔迹，或单独授权手机和平板翻动 Windows 当前白板的已有页面 |
| 其他工具插件 | 工具方案切换、书写提示和 Canvas 同步绘制耗时浮窗已接入。白板边缘空间不足及桌面批注连续误点会显示可操作提醒。耗时数字不代表 GPU 呈现时延；没有迁移 Windows 的跨进程窗口拦截器 |
| 手写笔和数位板 | 沿用 ArkUI 手写笔输入及设置。文件保存真实压感、倾角和笔尖参数。外接数位板仍需实机覆盖 |
| 屏幕跟随 | 电脑的“跟随外部窗口”使用窗口快照对齐。在“网页跟随批注”中，墨迹按网页坐标保存，可跟随整页或用“选取滚动区”点选独立滚动区，并导出当前笔迹为 `.icink`。浏览模式可滚动页面和使用加减按钮缩放。[ArkWeb 事件文档](https://developer.huawei.com/consumer/en/doc/harmonyos-references/arkts-basic-components-web-events/) |
| MCP | 鸿蒙电脑可连接 HTTPS Streamable HTTP 服务，刷新工具/资源/提示词目录并由助教自动调用。还提供本机回环 Streamable HTTP 服务及白板状态/原生文字工具，授权令牌按次启动生成。stdio 客户端及局域网/公网监听未实现。平板与手机不显示 MCP 入口 |
| [ENB 整板](../shared/mobile/enb-slides.md) | 文件菜单支持打开与导出。也可接收系统打开或分享的单个 ENB 文稿。保存为 ICINK 时保留原纸张尺寸、页标识与固定底图，普通满页照片仍可编辑 |
| 旧版墨迹导入 | 兼容旧版 JSON 白板、单表面 `.icink` 和最多 64 个 UInk 图层。UInk 1.1 图片及同名 `.uink.extra` 可在鸿蒙端成对导入和导出，保留透明度、排列顺序及变换。Windows PowerShell 可用 `tools/convert-legacy-isf.ps1` 把 WPF ISF 转成 `.icink`；压力、笔尖、角度映射为当前格式近似值 |
| Windows 窗口拦截器 | Windows 插件仅能按特定课堂软件窗口规则隐藏和恢复窗口。HarmonyOS 应用没有对应的跨进程窗口改写入口，此项未移植 |

## 互通范围

- 两端可读当前 ZIP 白板和旧版 JSON。鸿蒙保存 ZIP 白板，并保留图像、视频、顺序、缩放矩阵、笔迹图层和空层。Windows 的扩展数据随档回写。支持在主板和侧板之间切换，编辑后保存到同一份文稿。
- 单表面 `.icink` 使用相同的字段命名，支持旧版短点行和带倾角、压感标记的点行。水墨参数随文件保留。
- PDF 内嵌墨迹的 ICK1 至 ICK4 二进制格式有对应读取分支。另存后的 PDF 会同时保留可见外观、可恢复的 Ink Canvas 数据、图层和填充轮廓流。PDF Kit 不支持这些私有字典；鸿蒙使用随包的 PDF 处理库改写无加密 PDF。错误或不支持的自定义批注保留可见原外观。
- UInk 1.1 会保留单文件墨迹、64 个图层和支持的几何。图片资源使用同目录同文件名的 `.uink.extra` ZIP；鸿蒙打开时通过文件选择器配对，保存时分别选择文稿与资源文件路径。Windows 写出、鸿蒙读取并调整图片位置、Windows 回读已覆盖图片内容、旋转变换、透明度、图层和笔迹。渐变、纹理笔刷及 ISF 专属绘图属性按基础笔迹近似。
- 本机 MCP 服务只监听 `127.0.0.1:18765`，要求随机 Bearer 令牌，并拒绝带 Origin 的请求；其两个工具由单元测试覆盖。它不接受局域网连接。标准 stdio 需要单独的受支持子进程和标准输入输出通道。

## 双向测试

在项目根目录执行。

```powershell
$interopDir = Join-Path $env:TEMP 'InkCanvas-CrossPlatform-Verification'
dotnet run --project tools/InkCanvas.VectorGen -c Release -p:Platform=x64 -- --file-interop write $interopDir
node --experimental-transform-types --experimental-loader ./parity/ts-resolve-loader.mjs parity/board-interop.mjs $interopDir
dotnet run --no-build --project tools/InkCanvas.VectorGen -c Release -p:Platform=x64 -- --file-interop read $interopDir
```

Windows 端直接调用生产 `BoardService`、`InkFileStore`、`PdfInkCodec` 和 PDF 注释存储。鸿蒙侧通过 Node 运行生产 ArkTS 文件模型与编解码器，替换系统 zlib 与 Base64 调用。测试覆盖 Windows 白板/板中板、单笔画、旋转裁切 PDF 与填充轮廓的写出、鸿蒙读取编辑、Windows 重读。云机上的 PDF Kit、实际文件选择器、扫描相机和第三方阅读器渲染仍需实机专项覆盖。

## 云真机与构建验证

在华为开发者中心的「质量和运维」菜单使用对应入口。

| 场景 | 平台操作 | 完成记录 |
| --- | --- | --- |
| 真机自动化复测 | 「云测试 → 创建测试任务」，上传发布证书签名的 Release APP 或 HAP。选「自定义测试」，按变更选择兼容性、UX 等专项，确认目标机型、系统版本和赠送时长。提交后可继续开发。 | 记录任务名、应用版本码、设备、专项和报告结果。测试还在排队或运行时，记录当前状态。 |
| 真机操作调试 | 「云调试 → 单机调试」，按电脑、平板等形态选空闲机型，安装对应签名包。用远程投屏操作界面，按需运行 HDC 命令、查看 HiLog 或截屏。连接失败时按约定重试同形态列表第一台。 | 记录机型、系统版本和实际复现步骤。采集完证据后在「停止测试」中释放设备。 |

云测试的设备和专项组合以当前任务的设备选择页为准。需要电脑的自动化用例按实际设备覆盖记录。手动调试记录可以作为对应交互的实机证据。[云测试自定义测试](https://developer.huawei.com/consumer/cn/doc/App/agc-help-cloudtest-customizetest-0000002255036404/) · [云调试申请设备](https://developer.huawei.com/consumer/cn/doc/App/agc-help-clouddebug-applyequip-0000002254916518/)

2026-11-29 用已声明 `2in1` 的签名 Release 包 3.4.0（3040003）配置电脑云测试。已查完「自定义兼容性」「自定义 UX」和「上架测试」的设备列表，各有 33 条设备记录，设备形态均为手机、平板或折叠屏。兼容性任务配置停在选机步骤，因无 PC/2in1 设备未提交。软件包管理的「启动自检」由平台分配设备，测试版本列表中已有 3040002 的上架自检记录。后续电脑云测试应以新报告实际列出的电脑机型和版本码为准。[华为云测试能力说明](https://developer.huawei.com/consumer/cn/doc/guidebook/hoetwp-capability-cloudexptest1-0000002625362033/) · [软件包上架自检](https://developer.huawei.com/consumer/cn/doc/app/agc-help-release-app-upload-pkg-0000002277983368/)

### 实机记录

- 2026-12-28 在 MatePad Air Z（HarmonyOS 7.0.0，API 26）安装并启动 3.5.0（3050019），验证批注画布的书写、撤销和重做，打开了系统课件选择器。云调试会话已结束。
- 2026-11-29 云测试使用 Ink Canvas 3.4.0（3040003）的签名 Release APP 提交 `InkCanvas_3040003_平板兼容性`。MatePad Pro（WEB-W00，HarmonyOS 6.1.1.120，API 24）通过全部 18 项兼容性用例，告警和失败各 0 项。报告耗时 3 分 49 秒，平台计入 3 分钟赠送时长。覆盖范围为一台平板的兼容性。[云测试报告 1333903820576338494](https://developer.huawei.com/consumer/cn/service/josp/agc/cloud-testing/cn/index.html#/newTestReports/agAppStoreReport/1333903820576338494?productId=101653523865870582&ScenesType=28)
- 2026-11-29 云调试在项目控制台连接 MateBook Pro（HAD-W24，HarmonyOS 7.0.0.105，API 26），验证 HiLog 实时采集和设备释放。平台提示隐私限制，投屏未返回画面。本次未验证画面交互。同日较早会话已用这款电脑验证 3040003 安装、启动、桌面图标和墨迹选项切换。
- MatePad Air Z（API 26）验证自由多窗分离工具栏、返回桌面后重新打开 Ink Canvas、最右侧收回按钮完整显示并可用。
- MateBook Fold S（API 26）用最新签名包验证在最大化的系统文件管理器上写出红色笔迹。切回鼠标模式后打开另一个目录，笔迹留在原处。另验证书写模式下拖动工具栏、擦除、撤销恢复、重做擦除、清屏及收回工具栏。电脑端先前也验证了唤回主窗口和打开 MCP 面板。
- MateBook Fold S 复测从文件管理器切到系统浏览器时工具栏仍可操作。窗口跟随通过文件管理器移动、系统浏览器正文纵向滚动和滚动回位。外部缩放使用云机保留的浏览器前后画面验证局部匹配。外部 Word、PPT 的滚动和缩放待单独验收。
- MateBook Fold S 的 ArkWeb 通过 HTTPS 网页落笔、正文滚动往返、放大和缩小后的对齐验证。在 MDN 示例中也验证了点选独立滚动区后，笔迹随区域滚动并裁剪在区域边界内。[ArkWeb 网页缩放指南](https://developer.huawei.com/consumer/en/doc/HarmonyOS-Guides/web-scale-zoom/)
- 电脑实测连接 DeepWiki，加载工具列表并接收服务端参数校验响应。模拟服务验证了 MCP 会话头、目录分页、读取资源、获取提示词及工具调用的 SSE 响应。
- 本机通过 Node 执行同一份鸿蒙 MCP 客户端代码，以 `fetch` 替代系统 HTTP 接口。向 DeepWiki 发送有效参数并取得 `microsoft/TypeScript` 的文档目录，验证成功响应可以完整解码。[DeepWiki MCP 文档](https://docs.devin.ai/work-with-devin/deepwiki-mcp)
- 使用 HarmonyOS SDK 26.0.0.105 Release 构建并验签，鸿蒙对齐向量 636 项和墨迹回归 19 项通过。课件渲染器在 Edge 中读取有备注、入场动画、淡入转场和音频的 PPTX，并完成 DOCX 段落编辑与样式检查。此前 Windows 核心测试通过 1,334 项，ZIP 白板、`.icink` 和 PDF 内嵌墨迹流完成编解码双向测试。
- MateBook Fold S 执行了安装、打开 DOCX、进入正文编辑器和选择段落。云调试连接中断，未完成终端另存、PDF 连续阅读及外部放映联动的端到端验收。
- 2026-11-30 云调试在 MateBook Fold S 上传签名 Release HAP 3040008，平台「安装状态」显示安装成功。设备投屏只返回系统动态壁纸，未能取得可交互的应用画面，所以这次没有据此声称几何构造或 MCP 面板通过实机操作。
- 2026-11-30 重新构建并验签 Release API 26 包 3040009。云调试按电脑列表第一台连接 MateBook Fold S（SPN-W52，HarmonyOS 7.0.0.109，API 26），上传 HAP 后平台显示「安装成功」，启动应用后取得 720×1080 的云端画面和 Ink Canvas 窗口。使用 Shell 脚本执行 `pwd`、`aa start -a EntryAbility -b hehs.inkcanvas.qiqi` 和目录查询均返回结果。设备随后已释放。该会话没有完成文件选择器的端到端课件打开，因此没有把 Office 页面的云端画面结果记为通过。
- 同日使用 MatePad Air Z（ASTN-W10，HarmonyOS 7.0.0.111，API 26）重试，云调试报告「系统后台异常」和可用时长或套餐余额不足，未建立平板会话。云测试分别尝试上传 3040009 的签名 APP 与 HAP，HAP 重试在解析时报告上传失败，兼容性任务未提交。
- 本地 Office 专项样本覆盖 `pptx`、`ppsx`、`ppt`、`pps`、`docx` 和 `doc`。兼容渲染器完成旧格式转换、PPT 页序/备注/动画元数据读取和 Word 段落编辑写回。原生 ArkTS 预览路径覆盖常见 PPTX/PPSX 的显式文本框、矩形、椭圆和 PNG/JPEG 图片，并与缩放、触控板平移和墨迹变换共用坐标。复杂母版、主题色、组合对象、媒体或动画保留兼容渲染回退。

### SSH 模拟器联调

开发机已连上模拟器时，经 SSH 在开发机上运行 `hdc -t <目标> list targets`，用 `hdc -t <目标> shell uname -m` 核对架构。当前 HAP 只包含 ArkTS 字节码和资源，无原生库，项目的华为调试签名包可直接安装到 x86_64 模拟器。用 `hdc file send` 将项目样本写入测试设备的下载目录，再通过应用的系统文件选择器打开。用 `uitest dumpLayout`、`uitest uiInput` 和 `uitest screenCap` 验证交互并留存证据。

- 2026-12-28 在 MatePad Pro 13 配置的 HarmonyOS 7.0.0 模拟器（API 26，x86_64）安装并启动 3.5.0（3050019）。DOC、DOCX、PPT、PPTX 均打开并翻到第二页。DOCX 批注翻页返回后保留，导出的 PDF 在本机渲染出三页，笔迹保留在第一页。模拟器打开独立 PDF 时提示「此设备无法使用系统 PDF 渲染服务」，PDF 预览仍需在提供该服务的设备上复测。
- 模拟器白板通过书写、新建页面和翻页回读。修复工具栏和图层控件的触摸穿透后，截图逐像素核对了普通笔迹的撤销和重做。跨端笔迹插件通过系统文件选择器导入 5 笔、19 个采样点的样本，验证预览、插入白板和整组撤销重做。实际跨端配对、局域网翻页和实时画面未在这轮模拟器会话中测试。
- 本机 Windows InkCast 测试通过 39 项，互通脚本通过 13 项，鸿蒙对齐向量通过 691 项，Office 桥接回归通过 146 份课件、194 页。模拟器交互结果按上述样本记录。

#### PDF 渲染回退

- 设备缺少 PDF Kit、系统渲染器无法读取文件或生成首个预览、普通 PDF 超过 48 MiB 时，应用通过随包的 PDF.js 在 ArkWeb 内离线渲染，按需读取最大 512 KiB 的数据块。支持 200 MiB、2,000 页文档的批注另存，副本大小上限为 216 MiB，每次可追加最多 16 MiB 的批注增量。普通 PDF 的增量另存保留原页序、正文和已有对象。涉及移页、旋转或重新排序的另存仍受 48 MiB 上限约束。
- 受保护的 PDF 使用同一套增量保存流程。输入原密码且文档允许批注时，可另存保留原加密和权限的副本，重新打开后可编辑本应用生成的原生墨迹。增量保存使用固定线宽墨迹，数字签名文档和未授权批注的文档按只读打开。
- 选择「导入画板」时，优先准备所有页面预览，再将符合条件的单页 PDF 作为锁定底图的源页保存。对大文件，PDF Kit 一次最多处理两个选定页面。放大后按视口异步更新，失败时仍可使用预览。导入结束时会报告仅保留图像的页数。详见[PDF 导入画板](PDF.md#pdf-导入画板)。
- 2026-12-28 在同一台 MatePad Pro 13 模拟器中复测此前打不开的 PDF。另用两页合成样本验证书写、翻页返回、保存副本和重新打开。独立解析导出文件，第一页保留一条可编辑批注，第二页没有多余批注。
- 同日在 MatePad Pro 13 模拟器安装 x86_64 兼容的签名调试包。通过系统文件选择器打开 200 MiB 样本并渲染两页，打开 2,000 页样本并通过目录跳转到末页。向 AES-256 PDF 添加墨迹后，使用原密码重新打开系统保存的副本。独立验证确认副本保留原加密方式和权限，第一页有一条可见的原生墨迹。禁止批注的样本保持只读。
- 增量保存上线后，在 HarmonyOS 7.0.0（API 26，x86_64）云模拟器复测。200 MiB 原件经系统文件选择器另存后增加 5,032 字节，原件字节逐一保留，重开后可擦除批注。2,000 页副本保留目录书签和页数，重新跳到末页时显示可编辑批注。AES-256 R6 副本使用原密码重开，独立解析确认加密、权限和原生墨迹均保留。禁止批注的样本拒绝落笔，保存时提示「只读」。
- 平板界面复测覆盖白板落笔、撤销重做、新增页面和回到原页。黑色底板的实际渲染色值与 Windows 一致。PDF 命令区使用与桌面相同的 Fluent 图标和中性色。实测从 200 MiB 批注副本的页面浏览选中并导入第 1 页，白板显示正文和已恢复的墨迹。禁止批注的 PDF 保留页面浏览，编辑与保存动作按权限禁用。
- 在 MatePad Pro 13 云模拟器复测 PDF 三种阅读模式、PPT 全屏放映和 Word 正文编辑器。PDF 模式按钮即时更新标签与选中状态。PPT 上一页和下一页在首末页按实际页码禁用，退出放映返回当前页。Word 的正文编辑和另存回读由生产渲染桥联调覆盖。
- 退出放映时复现点击传到画布、留下一个墨点。已在课件命令区阻止点击穿透，调试包通过构建和验签。最后一包的 HDC 传输超时，修复后的装机复测待补。
- 使用 `node tools/check-harmony-pdf-fallback.mjs --protected --capacity` 验证加密权限、200 MiB 和 2,000 页样本的增量保存与重新打开。使用 `node tools/check-harmony-pdf-ranges.mjs` 验证容量边界和分段加载。样本由 `python tools/pdf-capacity-fixtures.py generate` 生成。第三方版本与许可随渲染资源打包。[Mozilla PDF.js](https://mozilla.github.io/pdf.js/)

### 平板 Office 实机缺陷与复测

2026-11-30，MatePad Air Z（ASTN-W10，HarmonyOS 7.0.0.111，API 26）。先用内置本地样本的临时签名包复现，再用签名 Release 包 3040016 通过系统文件选择器打开 PPTX 和 DOCX。

| 缺陷与复现步骤 | 修复及复测 |
| --- | --- |
| 自由多窗中打开 PPTX，点击「放映」。放映工具条出现后仍能看到应用标题栏和桌面。 | 由主窗口进入沉浸式全屏。若进入前已最大化，退出时恢复最大化。临时签名包 3040012 已复测全屏占满屏幕，并在退出后还原浮窗大小和位置。 [华为自由多窗适配指南](https://developer.huawei.com/consumer/en/doc/HarmonyOS-Guides/application-adaptation-freeform-window/) |
| 在自由多窗里以默认比例打开标题靠近顶部的静态 PPTX，预览工具条遮住标题部分文字。 | 普通 Office 预览为顶部工具预留空间，页面图像和墨迹使用同一视口。3040012 上验证标题完整显示，并验证 PPT 文字面板和 DOCX 正文面板可读。 |
| 全屏放映后同时显示普通阅读与全屏翻页控件。 | 全屏统一使用底部翻页控件并保留课件助手。返回键优先关闭文字或缩略图面板。3040016 上验证进入放映后只显示一套翻页控件，翻到第 2 页并退出放映。 |
| 竖屏点开紧凑工具栏，按钮组超出窗口，右端按钮被裁切。 | 按实际按钮数计算可用宽度，主按钮组横向滚动，拖动把手、手势和课件退出按钮留在可见区域。3040016 上验证展开后左右边距存在，横向滑动能显示右端按钮，打开课件后手势和退出按钮可见。 |

3040015 实机验证竖屏紧凑工具栏、横屏完整工具栏、横屏书写与撤销，以及切回竖屏。3040016 通过 HDC 核对安装版本号，从系统文件选择器导入公开 PPTX 和 DOCX 样本，验证 PPTX 放映、翻页和退出，以及 DOCX 版式和正文面板。Word 另存已打开系统保存对话框，云调试到期前未确认文件写入。分离工具栏本轮未做专项复测。本地回归通过 636 个鸿蒙对齐向量和 24 项墨迹与 MCP 测试。 [PPTX 样本](https://github.com/apache/poi/blob/trunk/test-data/slideshow/sample.pptx) · [DOCX 样本](https://github.com/apache/poi/blob/trunk/test-data/document/sample.docx)
- 2026-11-30 Release API 26 构建、签名和验签通过。`parity-check --final` 的 108 个锚点、墨迹与 MCP 回归 24 项通过。Windows 写出 UInk 1.1 文稿及 `.extra` 图片，鸿蒙读取、变换图片并写回，Windows 回读图片、透明度、旋转矩阵、多图层和笔迹通过；现有白板/板中板、`.icink` 与可编辑 PDF 双端回读也通过。
- 2026-12-08 使用工作区 Edge 上传鸿蒙 3.5.0（3050017）。Release HAP 构建、签名和验签通过，683 项黄金向量及 24 项墨迹与 MCP 回归通过。华为云接收并解析应用为 Ink Canvas 3.5.0，包名正确，最低 API Level 为 24。云测试设备页提示无可用设备，设备列表接口返回 `Param testCategories is invalid`；按兼容性类别查询所得 32 个手机/折叠屏机型最高 API Level 为 9，UX 类别及兼容性/UX 组合没有可用机型。目标 API 24/26 平板不在当时的设备列表中，测试任务未提交，未取得云端实机结果。今日赠送时长显示剩余 600 分钟。
