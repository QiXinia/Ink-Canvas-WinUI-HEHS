# 跨端笔迹插件

教师可以把选区里的坐标轴、示意线和手写标记存成一份笔迹模板。在另一端导入后，先核对笔画数和采样点数，再确认插入。应用将笔迹居中放进当前视区，写入当前图层，可以整组撤销。

还可以在手机或平板上当场翻动 Windows 白板的已有页面。两种操作分别配对。即使已收到笔迹模板，手机也需要新的配对码和电脑端确认才能翻页。

## 模板

[坐标轴和手写标注示例](../samples/InkCast/lesson.inkaction.json) 共 5 笔、19 个采样点，含压感、倾角、荧光笔和水墨笔。

- 导出优先使用选区。没有选区时，使用当前图层。只选中图片等非笔迹对象时，提示先选择或书写笔迹。
- 模板只含笔迹绘制数据。原始 ID、图层、文档路径、图片、来源公式、第三方脚本和聊天记录不会写入。需要继续编辑原公式时，请保存完整白板。
- 仅接受 `.inkaction.json` 的 `Version=1` 和动作 `Action=ink.insert`。无脚本解释器，无系统命令，未识别的字段和动作会被拒绝。此格式不加载 Windows DLL。
- 每份不超过 1 MiB，最多 256 笔，每笔最多 4,096 点，合计最多 16,384 点。文件采用 UTF-8 无 BOM，字段名均为 ASCII 字面量。

字段沿用单页 `.icink` 的绘制约定。

| 字段 | 约定 |
| --- | --- |
| `Strokes` | 按绘制顺序排列，至少一笔 |
| `Color`、`Width` | 必填，无符号 ARGB 整数、0.5 至 120 的笔宽 |
| `Points` | 必填，点行由 x、y、压感、点宽、毫秒组成，可在末尾追加 X 倾角、Y 倾角和硬件压感标志三个值 |
| 坐标与采样 | 坐标绝对值至多 100,000，压感 0 至 1，点宽 0 至 512，毫秒 0 至 86,400,000。倾角为 ±90° 以内，标志为 0 或 1 |
| `Highlighter`、`HighlighterAlpha` | 布尔值和 0 至 255 的透明度 |
| `Taper`、`Nib`、`NibRotation` | 0 至 7 的笔锋、0 或 1 的笔尖及弧度 |
| `Shape` | 布尔值，标记几何笔迹 |
| `InkWash`、`InkWashSeed` | 干湿度 `Dryness` 为 0 至 1，角度 `Angle` 为 −180 至 180，扁平度 `Flatness` 为 0 至 0.9。种子为 32 位有符号整数 |

## 配对与操作

1. Windows 安装并启用 `inkcanvas.inkcast` 模块，在白板的「更多 → 插入」中打开「跨端笔迹插件」。电脑和移动端接入同一个可信私有网络。设备时间应同步。
2. 选择电脑的专用 IPv4 地址。需要把手机笔迹传到电脑时，在电脑上点「接收笔迹」。需要把电脑笔迹传到手机时，先选中要发送的墨迹，再点「发送」。电脑此时才会临时监听选定地址的随机端口。
3. 在 Android 或鸿蒙的「跨端笔迹插件 → 配对码」里扫码，也可以手动粘贴配对文本。核对电脑地址和收发方向后点「发送」或「接收笔迹」。请把配对码当作临时凭据，仅向要配对的设备展示。手动复制时，系统剪贴板的留存规则由操作系统和用户设置决定。
4. 两端显示六位核对数字。电脑上同时显示对端地址。确认设备和数字均正确，再在电脑点「允许本次传输」。如有疑问，点「停止配对」。
5. 接收后核对预览及数量，再点「插入白板」。关闭预览会放弃本次接收。发送方的「已送达」只表示对端已读取并校验模板。再次传输需要重新配对。

Windows 的 `127.0.0.1` 选项用于本机联调或用户自行配置的受信任回环转发。普通局域网需要两端可互访，访客 Wi-Fi 的设备隔离、系统防火墙或局域网权限都可能阻止连接。此时可以使用离线模板。旧版课堂演示的 InkCast TCP 9091 开关仍是独立路径，新配对不会自动开启它。

## 用手机或平板翻页

1. 在 Windows 上打开主白板，准备好要讲解的页面。在「更多 → 插入 → 跨端笔迹插件」里选择电脑的专用网络地址，点「白板翻页器」。
2. 在移动端的「更多」或「工具」中找到「跨端笔迹插件 → 白板翻页器」。扫码或粘贴配对码。确认目标地址和操作类型后，点「连接翻页器」。
3. 核对两端的六位数，确认匹配后在电脑点「允许翻页」。可把电脑的插件窗口最小化。移动端显示页码与总页数，点击上一页、下一页，可手动刷新。连接只返回页码、总页数和忙碌状态。
4. 在电脑上书写、编辑、回放或打开页面管理时先完成当前操作。收到忙碌提示后，可点刷新或等待下次自动刷新。到达末页时不会新建页面。该授权只适用于本次打开的主白板，不会翻动侧板、桌面批注、文档阅读器或外部幻灯片。
5. 任一端点「断开」即可结束。移动端离开插件或退到后台，电脑切换工作区、关闭白板或增删、重排页面，都会结束本次授权。重新打开前一块白板也需要再次配对。

## 协议

- 模板本身为版本 1。传输采用版本 2，在单条 TLS 1.2 或 1.3 连接中使用 InkCast 的逐行 JSON。每帧为单行 ASCII JSON 加一个 LF。每次配对只能传输一次模板或控制一次白板翻页会话。协议没有系统命令、脚本、清屏或 AI 指令。
- 配对文本按竖线分隔，依次为 `INKCAST2`、方向、电脑 IPv4、端口、到期时间、令牌、证书。方向以移动端为准，`push` 表示移动端发送，`pull` 表示移动端接收，`pages` 表示白板翻页。时间为 Unix 毫秒。令牌为 24 个随机字节，证书为本次会话的 X.509 DER，两者均用无填充 Base64URL。令牌、证书和地址必须来自同一份可信配对码。
- 电脑显式选择私网 IPv4 或回环地址。服务仅允许来自相应地址类型的连接，握手最多 8 秒，连续 5 次不合格连接后关闭。配对从签发开始最多 120 秒。首条合法凭据会消耗配对码并停止监听，即使随后拒绝或取消也不能重用。
- 移动端使用配对证书验证 TLS 对端并核对实际叶证书。验证成功后才发送包含 `Version`、`Type=pair`、`Mode`、`Token` 的握手帧。电脑核对方向和令牌后返回 `Type=check` 及字符串 `Number`。双方显示本次核对数字，用户在电脑批准后，服务端发送 `Type=ready`。在 `push` 或 `pull` 模式接着发送一帧 `ink.insert` 模板，接收端校验后返回 `Type=received`。模板传输阶段最多 20 秒，始终受原 120 秒期限约束。
- `pages` 模式在获批后延长当前连接，最多 30 分钟，连续 45 秒无请求即关闭。只能发送形如 `{"Version":2,"Type":"page","Step":0}` 的规范行。第一帧必须查询状态。后续的 `Step` 可以为 `-1`、`0`、`1`，对应上页、查询、下页。每次只允许一个未完成请求。主机回复形如 `{"Version":2,"Type":"pages","Index":2,"Count":3,"Busy":false}`，页码从 1 开始。移动端翻页间隔至少 250 毫秒，电脑在一秒窗口最多接受六帧，额外字段和越界步长会终止会话。切换页与本机导航使用相同的自动保存入口。
- 插件不保存配对码或相机图像，不安装系统信任根。Windows 使用 [SslStream](https://learn.microsoft.com/dotnet/core/extensions/sslstream-best-practices) 和 [QRCoder](https://www.nuget.org/packages/QRCoder/1.10.0)。Android 使用 [平台 TLS](https://developer.android.com/privacy-and-security/security-ssl)、[系统相机的缩略图返回路径](https://developer.android.com/reference/android/provider/MediaStore#ACTION_IMAGE_CAPTURE) 和 [ZXing Core](https://github.com/zxing/zxing/tree/zxing-3.5.4/core)。鸿蒙使用 Scan Kit 和 Network Kit 的 TLS 套接字。

## 本地复测

在仓库根目录使用 .NET 11、Node 24、JDK 17 和 Kotlin 2.x。互通脚本会使用 Android 工具链缓存，也可通过 `-Java`、`-KotlinCompilerDirectory`、`-JsonJar` 和 `-ZxingJar` 指定编译与测试依赖。

```powershell
dotnet test tests/InkCanvas.Core.Tests/InkCanvas.Core.Tests.csproj -p:Platform=x64 -c Release --filter FullyQualifiedName~InkCast
node --experimental-transform-types --experimental-loader ./parity/ts-resolve-loader.mjs --test parity/inkcast*.test.mjs
pwsh -NoProfile -File tools/check-inkcast-interop.ps1
```

- .NET 用例验证模板和本机回环中的证书不符、错误令牌、错误方向、拒绝、取消、重放、超时与非法动作。Node 用例运行鸿蒙生产解析代码，覆盖视图变换、撤销重做、私有字段过滤、半包、粘包与容量限制。
- 互通脚本让 Windows 生成样本，经过 Kotlin 和 ArkTS 各自修改，再由 Windows 回读。交换顺序后重复。联网用例只在本机回环运行，使用 Windows 实际服务端、Kotlin 客户端及连接到 Node TLS 的 ArkTS 解析器。安卓扫码用例直接把 Windows 生成的二维码模块矩阵渲染为合成缩略图，在内存中解码。配对文本和矩阵只通过测试进程管道传递。传入 `-OfflineOnly` 可只运行模板往返。
- 用 `dotnet build src/InkCanvas.App/InkCanvas.App.csproj -p:Platform=x64 -p:IncludeOptionalModules=true -c Release` 将当前可选模块复制到主程序目录。仅编译解决方案可能留下旧模块。启动该目录的 `InkCanvas.exe --inkcastcheck=输出目录` 可在本机回环执行 24 项 WinUI 白板与授权检查。测试从白板菜单打开插件，输出 `inkcast.json`、插入菜单和授权后的页码截图，不保存配对内容。验证以 JSON 中的 `passed` 为准。
- 互通脚本额外在 Windows 服务端与安卓直连、安卓二维码解码及鸿蒙协议解析器之间验证翻页和状态刷新。测试没有使用物理局域网、真实相机、用户文稿、平台账户或外部服务。不同手机相机缩略图的清晰度、鸿蒙原生 TLS 证书行为以及真实 Wi-Fi 环境仍需实机验证。
