# 安卓白板云同步

从工具菜单选择「云同步」，输入学校的 HTTPS 同步地址、邮箱和密码。地址没有预设值。登录成功后会查询最近 100 份云端文稿。手机使用可滚动面板，每次显示 4 份。较宽的平板将账号和上传区放在一侧，另一侧每次显示 6 份。

- 上传前填写文稿名并点「上传当前白板」。本次操作发送整份 `.icink`，包括主板、侧板和嵌入的媒体。后续编辑不会自动上传。
- 点文稿上的「恢复副本」会将它保存到本机文稿库。已存在的同名文稿保留，新增文稿自动加上 ` (2)` 等编号。此时白板内容保持原样。若再点「打开文稿」，宿主会检查当前白板的未保存修改。
- 点「注销当前设备」会请求服务端撤销当前会话。直接关闭面板只会取消本机操作并清除登录状态。中断传输时，已提交到服务端的版本或已保存到本机的副本仍可能保留。
- 本机每份传输最多 64 MiB。读取文稿还要满足安卓白板自身的页数、墨迹点数和媒体等限制。服务端可能另设文件或账号配额。超出客户端传输上限的条目在列表中禁用。

## 维护和互通

安卓 [CloudSession](../android/app/src/main/java/hehs/inkcanvas/qiqi/cloud/CloudSession.kt) 与鸿蒙 [BoardCloud](../harmony/platform/src/main/ets/net/BoardCloud.ts) 及 Windows [CloudSyncService](../src/InkCanvas.Modules.CloudSync/CloudSyncService.cs) 使用仓库的 [自托管服务](../server/cloud-sync/README.md)。协议和字段以 [v1 路由](../server/cloud-sync/app/main.py) 和 [存储实现](../server/cloud-sync/app/storage.py) 为准。

| 流程 | 接口或规则 |
| --- | --- |
| 账号 | `POST v1/auth/login` 和 `POST v1/auth/logout`。安卓仅在面板打开期间持有访问令牌，不保存密码、刷新令牌、地址或邮箱。关闭后需重新登录。 |
| 列表 | `GET v1/files?limit=100`。按文稿 ID 区分同名历史版本，跳过格式不正确的元数据。 |
| 上传 | 序列化一次到应用私有缓存，按文件实际长度和 SHA-256 请求 `POST v1/files/uploads`。服务端已持有相同内容时检查返回的文件记录。否则向签名地址 PUT，再调用 `POST v1/files/{id}/commit` 并核对返回记录。 |
| 下载 | `GET v1/files/{id}/download`。先对照文件 ID、名称、大小与 SHA-256，再从签名地址下载。检查实际字节数和摘要，调用 `BoardSnapshot.load` 解码，再由 `LocalBoardStore.saveCopy` 写入私有文稿库。 |
| 传输 | API 和对象请求仅使用 HTTPS，禁用自动重定向和缓存。对象请求不附带账号令牌。允许的 PUT 标头与本地存储及 OSS 签名协议一致。临时传输文件在任务退出时清理。 |

安卓当前仅支持已有账号手动上传和恢复白板。注册、账号偏好同步、后台自动备份和管理功能仍由其他客户端或服务端提供。

## 验证

`CloudSessionTest` 用离线模拟 HTTPS 连接检查服务协议、篡改或损坏的数据、重定向、撤销、超限和同名处理。`CloudUiTest` 用 Robolectric API 35 验证布局切换、登录结果、手动传输、恢复后打开的确认边界和关闭后的凭据清理。运行项目的 `tools/android-build.ps1` 会包括这两组测试。模拟响应使用虚构域名和测试白板，未连接学校服务或真实对象存储。
