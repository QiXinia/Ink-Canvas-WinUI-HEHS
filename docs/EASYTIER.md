# 使用 EasyTier 连接异地设备

适用于装有同传插件 `inkcanvas.inkcast` 1.1.x 的 Windows x64 主机。连接方式由可选模块 `inkcanvas.easytier` 提供。当前依赖区间为 `[1.1.0, 2.0.0)` 且同传必须声明 `inkcast.transport.v1`。移动设备需要能通过受信任的虚拟网络访问这台电脑，并支持所选的同传用途。

## 配对

1. 在两个设备上使用自己的 EasyTier 客户端加入同一个受控私有网络。优先使用[官方安全模式和节点身份验证](https://easytier.cn/guide/network/secure-mode.html)。只给可信设备分配独立的私有 IPv4。网络成员、密钥、访问控制、打洞或中继均由 EasyTier 管理，Ink Canvas 不接管系统 VPN。
2. 在 Windows 插件设置里确认「同传」和「EasyTier 异地互联」都已安装并启用。进入同传，选择连接通道「EasyTier」，打开设备列表。本机 RPC 默认端口为 15888，若客户端使用其他本地端口，在此填入对应端口。RPC 应仅在本机回环地址开放。
3. 如果找不到匹配的命令行工具，使用该窗口的官方发布页链接下载 [EasyTier 2.7.2 Windows x64 ZIP](https://github.com/EasyTier/EasyTier/releases/tag/v2.7.2)，点「导入 EasyTier ZIP」。选择本机完整 ZIP。应用校验后只保留 CLI、Packet.dll 和 wintun.dll，不安装服务、驱动或证书。已配好的客户端仍需保持连接。
4. 刷新后核对设备名、虚拟地址、网络及直连或中转状态。选择唯一的目标设备和本次允许的动作。由另一端扫描或输入本次配对码，两端核对相同的数字，再由电脑批准。请勿公开二维码、配对文本或验证码。
5. 结束时点停止或关闭该窗口。切换设备或用途需要重新配对。保持局域网模式时无需安装 EasyTier。

## 连接限制与故障定位

| 现象 | 检查 |
| --- | --- |
| 插件未启动 | 查看设置中的必需依赖状态。安装并启用正确版本的同传，在设置要求时重启应用 |
| 无法读取设备 | 确认客户端和本机 RPC 已打开，端口在 1024–65535。不要把 RPC 暴露到网络 |
| 工具校验失败 | 核对版本和处理器架构。仅支持[已固定的文件摘要](../shared/plugins/easytier-win-x64.json)。安装目录有残缺或陌生文件时，应用不会覆盖它们 |
| 列表为空 | 等待 EasyTier 完成连接。确认本机和目标各有唯一 IPv4，路由经过本机 EasyTier 网卡。避免不同网络重复使用相同地址 |
| 配对超时或断开 | 配对码有效期最多两分钟。检查实际路由、对端地址和防火墙是否允许所选会话。路由失效应重新选择设备和配对 |

只接受 `10.0.0.0/8`、`172.16.0.0/12` 或 `192.168.0.0/16`。Windows 用 [GetBestInterface](https://learn.microsoft.com/en-us/windows/win32/api/iphlpapi/nf-iphlpapi-getbestinterface) 验证目标接口，绑定已选本地虚拟地址，只接受所选远端地址。筛选设备不能替代同传握手验证。应用沿用 [InkCast TLS 配对及授权](INKCAST.md#协议)。路由或提供者消失时取消租约，不切换到其他接口继续发送。

工具只向 `127.0.0.1` 查询节点列表。主程序不从 PATH 执行同名工具，不读取 VPN 网络密钥，不将 CLI 标准错误转发到日志或界面。受支持的文件在独立临时目录校验后执行，超时或超量输出会结束查询。设备名仅用于显示。

## 离线准备与复测

生产机器也可以用 PowerShell 7 的 `tools/prepare-easytier.ps1 -Archive <本地官方 ZIP>` 在当前用户目录准备同一版本。省略 `-Archive` 会访问固定的 GitHub 官方发布地址。开发环境可以按以下方式运行隔离检查。

```powershell
pwsh -NoProfile -File tools/prepare-easytier.ps1 -ForTests -Archive .\easytier-windows-x86_64-v2.7.2.zip
python -B tools/check-easytier-loopback.py
dotnet test tests/InkCanvas.Core.Tests/InkCanvas.Core.Tests.csproj -p:Platform=x64 --filter "FullyQualifiedName~EasyTier|FullyQualifiedName~InkCastSessionTests"
```

`-ForTests` 只在项目 `artifacts` 下准备临时验证所需的客户端和核心。回环测试以随机身份运行三个私有节点，关闭 TUN 和外部发现，检查直连、两跳中继、生产 CLI 校验、设备解析及缺少正确网卡和路由时的拒绝行为。这个测试不验证公网穿透、真实 VPN 路由或物理设备互联。发布前应另用两个受控终端验收地址重叠、路由中断及主动停止。

Windows 开发构建使用 `-p:IncludeEasyTierModule=true`，默认同时引入同传。分发时两个模块各有自己的安装包，第三方客户端与密钥不随任一插件包分发。
