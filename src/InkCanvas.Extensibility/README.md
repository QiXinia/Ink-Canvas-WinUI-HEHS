# InkCanvas.Extensibility

InkCanvas 的 API v1 契约包，面向 .NET 11 和当前 x64 宿主。该包不引用 WinUI、主程序或墨迹引擎实现。

外部插件实现 `IInkCanvasPlugin`，在 `InitializeAsync` 中通过 `IPluginContext.RegisterCommand` 登记命令。宿主为每个插件启动独立工作进程，并通过命名管道交换声明式数据。

```csharp
public sealed class ExamplePlugin : IInkCanvasPlugin
{
    public ValueTask InitializeAsync(IPluginContext context, CancellationToken token)
    {
        context.RegisterCommand(new PluginCommand("hello", "示例命令"),
            (canvas, cancellation) => ValueTask.FromResult(new PluginCommandResult
            {
                Notification = "插件已运行",
            }));
        return ValueTask.CompletedTask;
    }
}
```

项目启用 `EnableDynamicLoading`，包目录包含 `plugin.json`、入口 DLL、`.deps.json` 和私有依赖。清单指定 `ApiVersion` 为 1，只声明需要的 `Notifications`、`CanvasWrite` 或 `FileImport`。文件导入还需实现 `IInkFileImporter` 并在 `ImportExtensions` 列出扩展名。引用 SDK 时设置 `Private="false"`，工作进程提供共享的契约程序集。

API v1 支持命令、视口尺寸、画布类型、通知和可编辑笔画输出。结果由宿主验证后应用，画布变更记录为单次撤销。每个插件最多登记 32 个命令，每次结果最多包含 256 条笔画和 16384 个点。

插件自己的数据目录由 `IPluginContext.DataDirectory` 提供。初始化及命令需要及时完成，并能处理工作进程被终止的情况。宿主停用插件时撤回入口，且仅应用当前获授权工作进程返回的结果。进程隔离用于故障和依赖隔离，插件仍以当前 Windows 用户权限运行。包批准、升级与旧配置迁移见 [Windows 模块与插件](../../docs/EXTENSIONS.md#在线下载安装与更新)。

清单可通过 `Provides`、`Dependencies` 和 `Requirements` 声明对外协议与直接依赖。初始化和执行命令时可以从 `context.Dependencies` 读取当前可用性、版本区间和能力。可选依赖应检查 `Available` 后再使用。具名协议与本包的授权分开，依赖不会传递权限。详见[跨平台目录规范](../../shared/plugins/README.md)和[模块生命周期](../../docs/EXTENSIONS.md)。

仓库中的 `samples/InkCanvas.SamplePlugin` 提供完整示例。
