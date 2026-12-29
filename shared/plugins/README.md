# Ink Canvas 跨平台插件目录 v1

[目录](catalog.json) 是随应用构建的共同声明。[结构定义](catalog.schema.json) 用于编辑器提示，[生成器](../../tools/gen-plugin-catalog.mjs) 检查跨字段约束、必需依赖图和 Windows 清单，再生成 Kotlin 与 ArkTS 目录。每个宿主提供自己的实现。目录不含可下载地址、脚本、安装命令、凭据或运行时权限。

## 三端如何协作

| 插件 ID | 对外声明 | 宿主的额外检查 |
| --- | --- | --- |
| `inkcanvas.inkcast` | `inkcast.transport.v1`、`inkcast.pairing.v2`、`presentation.viewer.v1` | 逐用途配对、证书、对端确认、连接生命周期 |
| `inkcanvas.easytier` | `inkcast.easytier.v1` | 依赖同传。用户主动选择已存在的虚拟网络，检查隧道和路由 |
| `inkcanvas.cloud-sync` | `presentation.cloud.v1` | 同账号授权、演示 ID、接收端选择和停止 |
| `inkcanvas.analytic-geometry` | `geometry.construction.v1` | 本地构造模型、导入验证、白板撤销 |
| `inkcanvas.shape-expansion` | `selection.transforms.v1` | 旋转与对称的本地预览，应用一次只记一步撤销。关闭插件不影响基础选择、移动和缩放。 |
| `inkcanvas.visualizer` | `visualizer.capture.v1` | 相机可用性、系统授权、前后台切换 |
| `inkcanvas.physics-lab` | `physics.chart.v1` | 移动端提供采集。同传和云同步均为可选，电脑通过演示协议接收可见数据 |

`Platforms` 列出协议适配目标。生成的目录仅陈述实现约定。宿主还须把未接线的功能、当前系统缺失的能力和正在失败的服务标记为不可用。运行时依次检查用户意图、依赖状态、当前授权和资源。用户关闭某个插件后，宿主需要撤销该插件及失去必需依赖的会话。可选依赖失效只撤销用到该依赖的操作。

跨端数据采用 [InkCast](../../docs/INKCAST.md)、[演示帧](../presentation/README.md) 和 [本地实验桥](../physics/BRIDGE.md)。发送命令时只允许协议内定义的用途。远端提交的清单、文本、图片、文件名或图表均无权挑选本机入口类或启动另一个插件。Android 和 HarmonyOS 不运行 Windows DLL。

## 兼容性

- `Id` 与 `Provides` 使用 3–64 位小写 ASCII 标识符，首位为字母或数字，后续还可有点和连字符。大小写敏感。保留同一 ID，更换协议主版本时增加版本化能力，如 `inkcast.pairing.v2`。
- `Version` 为二至四段十进制数字，每段在 0 到 2147483647 之间，禁止前导零和预发布后缀。比较时补足四段零，故 `1.1` 与 `1.1.0.0` 等价，`1.10` 高于 `1.9`。宿主 API 保持版本 1。
- `Dependencies` 保留 v1 的必需 ID 列表。`Requirements` 可按 ID 增加版本下界（含）、上界（不含）和具名能力。必需项必须同时登记在 `Dependencies`，可选项必须只写在 `Requirements` 且显式设置 `Optional`。仅声明 ID 的旧清单仍按必需依赖解析。
- 同一 ID 最多出现一条规则，不得依赖自身。直接依赖总计最多 32 项，对外声明最多 32 项。必需依赖图最长 64 层。生成器拒绝缺失必需提供者、循环、无效区间、平台不匹配、未声明字段和 Windows 版本漂移。
- `Provides` 只声明服务或协议。Windows 外部插件自己的 `Capabilities` 仍须由宿主验证，依赖不会传递文件、画布、网络、传感器或系统权限。内置服务按已声明的直接依赖查询。隔离工作进程只获得元数据，进程隔离本身不限制 Windows 用户权限。

### 示例

```json
{
  "Dependencies": ["inkcanvas.inkcast"],
  "Requirements": [
    {
      "Id": "inkcanvas.inkcast",
      "MinimumVersion": "1.1.0",
      "MaximumVersionExclusive": "2.0.0",
      "Capability": "inkcast.transport.v1"
    },
    {
      "Id": "inkcanvas.cloud-sync",
      "MinimumVersion": "1.0.1",
      "MaximumVersionExclusive": "2.0.0",
      "Capability": "presentation.cloud.v1",
      "Optional": true
    }
  ]
}
```

| 状态 | 含义 |
| --- | --- |
| `Missing` | 没有安装包或没有匹配身份 |
| `Disabled` | 用户已停用 |
| `IncompatibleVersion` | 版本格式错误或不在区间内 |
| `CapabilityMissing` | 提供者未声明要求的协议 |
| `Unavailable` | 服务未启动、启动失败、系统不可用，或其必需依赖未就绪 |
| `Cycle` | 必需依赖中存在循环 |
| `Ready` | 直接依赖就绪。执行动作前仍需检查授权 |

## 原生入口

Windows 通过 `IModuleContext.Dependencies` 或 `IPluginContext.Dependencies` 查询只读快照。可选提供者可能在消费者之后启动。执行命令时重新读取快照，避免长期缓存状态。保留缺失、禁用和失败的区别，避免自动启用用户关闭的提供者。

移动宿主调用 `MobilePlugins.all()`、`get(id)`、`ready(id, disabled, unavailable)`、`available(id, capability, disabled, unavailable)` 和 `inspect(id, disabled, unavailable)`。返回的目录项是副本。持久化设置应当区分未设置和显式启用，首次遇到 `DefaultEnabled=false` 的新 ID 按关闭处理。仅在用户已批准的功能允许执行时交给原生服务。

## 从一个插件使用另一个插件

`available` 检查提供者自身是否可用。由插件发起的操作还要在入口和生效前调用 `canUse(consumerId, providerId, capability, disabled, unavailable)`。只有调用者可运行、存在直接声明、能力非空且与声明一致、提供者及其必需依赖都可运行并满足版本区间时，才可继续申请宿主授权。

| 发起方 | 提供者 | 操作 | 提供者关闭或不兼容时 |
| --- | --- | --- | --- |
| 实验室 | 同传 | `inkcast.transport.v1` | 停止配对演示，保留本地采集和独立云演示 |
| 实验室 | 云协作 | `presentation.cloud.v1` | 停止云演示，允许本机图表与已授权的局域网演示 |
| 同传 | 云协作 | `presentation.cloud.v1` | 撤销云端操作，保留局域网功能 |
| EasyTier | 同传 | `inkcast.transport.v1` | 必需依赖失效，停止异地会话 |

旧版只列 ID 的声明仍会参与启动顺序和可用性计算。调用具名能力时需要显式声明。不能借用另一插件的传递权限。重新启用提供者后要按当前清单和用户授权重新判断，已停止的录屏、取景或演示需要用户重新发起。

## 开发与验收

1. 修改目录和相关 Windows `module.json`，为新功能实现每端适配和状态撤销，再增加中英文名称及其他语言翻译。
2. 运行以下命令。生成器只写两端目录文件。Windows 清单和移动原生行为代码需要单独维护。
3. 用 [共享用例](dependency-cases.json) 覆盖上下界、依赖禁用、失败、协议缺失及脱机降级。三端测试另验环路、恢复和传递失效。

```powershell
node tools/gen-plugin-catalog.mjs
node tools/gen-plugin-catalog.mjs --check
node --experimental-transform-types --experimental-loader ./parity/ts-resolve-loader.mjs --test parity/plugin-catalog.test.mjs
dotnet test tests/InkCanvas.Core.Tests/InkCanvas.Core.Tests.csproj -p:Platform=x64 --filter "FullyQualifiedName~PortablePluginTests|FullyQualifiedName~ExtensionRuntimeTests"
android\gradlew.bat -p android :app:testDebugUnitTest --tests hehs.inkcanvas.qiqi.plugins.PluginCatalogTest
```
