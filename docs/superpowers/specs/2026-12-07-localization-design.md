# InkCanvas 多语言（本地化）设计

- 日期：2026-12-07
- 状态：已批准（用户授权自主决策；语言包作为独立插件、英文内置、鸿蒙完整内置）
- 上游基线：Ink Canvas Artistry（中文 UI）；WinUI 3 迁移版 v3.24.1；HarmonyOS 移植版 3.4.0
- 知识库：`.claude/skills/harmony-os/dev/references/localization-kit.md`、`docs/superpowers/research/harmony/11-devices-design.md` §6.8

## 1. 目标与验收口径

| 编号 | 目标 | 验收 |
|---|---|---|
| G1 | Windows 支持 23 个语言 + 跟随系统 | 设置→外观→界面语言可选择；切换后重启，全部 UI 使用目标语言 |
| G2 | Windows 英文内置，其余语言为独立语言包插件 | 删除 `LanguagePacks` 后应用仍以英文启动；每个非英文语言是独立目录/包 |
| G3 | HarmonyOS 内置 5 个语言 | en-US、en-GB、zh-Hans、zh-Hant-HK、zh-Hant-TW 无需外部包 |
| G4 | 语言设置持久化且跨平台键名一致 | `Settings.json` 出现 `appearance.language`；两侧 codec 往返一致 |
| G5 | 中日韩字形正确 | 简中/繁中/日/韩分别使用区域字形字体；不把日文字形用于简中 |
| G6 | 阿拉伯语可读 | 阿拉伯语下窗口文本方向为 RTL，文本右对齐，布局不溢出 |
| G7 | 翻译完整、无缺失键 | 生成器校验每个语言键集合与 en-US 完全一致；占位符一致 |
| G8 | parity 契约不破 | `parity-check`、`run-vectors`、C# 测试全部通过 |
| G9 | 格式不随语言变化 | `.icink`、`Settings.json`、自动保存文件名仍为 invariant |

## 2. 已核实事实

| 编号 | 事实 | 证据 |
|---|---|---|
| F1 | Windows 侧无任何本地化基础设施 | 0 个 `.resw`/`x:Uid`/`ResourceLoader`；UI 为 C# 命令式构建 |
| F2 | Windows App 层约 1,110 行含中文字面量，全 `src` 约 6,167 行 | `src/InkCanvas.App/Views` 846 行、`Services` 261 行 |
| F3 | HarmonyOS 侧 0 个 `app.string` 资源、0 个语言限定符目录 | 仅 `base` 资源；`$r('app.string...')` 使用数为 0 |
| F4 | HarmonyOS 约 1,446 处中文字面量 | `.ets` 1,047、`.ts` 399；`Index.ets` 8,608 行/682 处 |
| F5 | `Settings.json` 是跨平台共享契约 | `AppSettings.cs` / `AppSettings.ts` / `SettingsCodec.ts` / `settings-roundtrip.json` |
| F6 | 现有扩展机制为代码插件（独立进程）与原生模块（DLL） | `PluginManager`、`plugin.json`、`module.json`、`docs/EXTENSIONS.md` |
| F7 | 两侧均未打包 CJK 字体 | Windows 仅 Fluent 图标字体；Harmony 仅 `rawfile/fonts` 图标字体 |
| F8 | 设置窗口仅在主题变化时重建 | `SettingsWindow.Commit()`：`if (S.Appearance.Theme != _theme) QueueRebuild();` |
| F9 | 大量诊断回归断言中文 UI 文本 | `src/InkCanvas.App/Diagnostics/*Regression.cs` |
| F10 | `SettingsWindow.Availability.cs` 以中文设置标题作为键 | `RequireSetting("停笔吸附等待时间 (毫秒)")` 等 |
| F11 | 模块显示名硬编码在 17 个 `module.json` | 如 `"Name": "视频展台"` |
| F12 | HarmonyOS Localization Kit 支持模拟器、无特殊权限 | `localization-kit.md` |
| F13 | HarmonyOS Sans 覆盖多语言，但区域字形需按 locale 验证 | 研究 §6.8；本机无真机/模拟器 |

## 3. 平台能力边界

- WinUI 3 没有全局字体属性；需在窗口根元素设置 `FontFamily` 并由子元素继承，弹出层/对话框单独设置。
- WinUI 3 语言切换以“重启生效”为准；不使用 `ApplicationLanguages.PrimaryLanguageOverride`（会与自维护语言包冲突）。
- HarmonyOS HAR 模块没有独立 `resources`，且 `$r` 资源在运行时切换不响应；采用生成式 TS 字符串表 + 重启生效。
- HarmonyOS 系统字体族名（`HarmonyOS Sans SC/TC`）是否可直接指定需真机验证；未验证时回退系统默认。
- 阿拉伯语 RTL：v1 做窗口级 `FlowDirection` 与文本对齐；图标镜像、复杂图形编辑器内部坐标不镜像。

## 4. 架构

### 4.1 单一翻译源

```text
parity/i18n/
  locales.json                 # 语言元数据：标签、显示名、平台、RTL、字体映射
  glossary.json                # 术语表（浮条、白板、批注、墨迹…）
  catalog/
    en-US/
      app.json                 # 按区域拆分，便于并行维护
      settings.json
      floating-bar.json
      board.json
      dialogs.json
      modules-pdf.json
      ...
    zh-Hans/
      app.json
      ...
    ja-JP/ ...
    （共 23 个语言目录；Windows 全量，Harmony 只消费 5 个）
```

- 键为扁平点分命名：`settings.appearance.language.title`、`floatingBar.hide.tooltip`。
- 值支持 `{0}`、`{1}` 占位符；生成器校验同一键在各语言中的占位符集合一致。
- en-US 为**完整性与回退基线**；源语言仍保留 zh-Hans（现有文案）。
- `locales.json` 是语言清单与字体映射的唯一来源。

### 4.2 生成器

`tools/gen-i18n.mjs`：

| 输出 | 用途 |
|---|---|
| `src/InkCanvas.Core/Localization/BuiltinStrings.cs` | 内置 en-US 字典 + 键常量 |
| `src/InkCanvas.Core/Localization/LocKeys.cs` | 强类型键常量 |
| `language-packs/inkcanvas.lang.<tag>/langpack.json + strings.json` | Windows 22 个独立语言包 |
| `harmony/core/src/main/ets/i18n/Strings.<Tag>.ts` | Harmony 5 个内置表 |
| `harmony/core/src/main/ets/i18n/GeneratedKeys.ts` | ArkTS 键常量 |
| `parity/i18n/generated-manifest.json` | 键数、语言数、哈希，供 parity-check 校验漂移 |

`node tools/gen-i18n.mjs --check` 只校验不写盘；`tools/parity-check.mjs` 调用它检查漂移。

### 4.3 Windows 运行时

- `InkCanvas.Core.Localization.LocalizationService`：
  - 持有 en-US 基线 + 已安装语言包；
  - `Resolve(tag)`：`auto` → 系统语言 → 精确匹配 → 语言匹配 → en-US；
  - `T(key, args)`：当前语言 → en-US → 返回 key（并记录一次日志）。
- `Loc` 静态门面由 `AppServices` 在 UI 构建前绑定；`AppServices` 构造函数顺序：
  1. `Store.Load()`；
  2. `LocalizationService` 扫描 `AppContext.BaseDirectory/LanguagePacks` 与 `%AppData%/InkCanvas/LanguagePacks`；
  3. 解析并绑定 `Loc`；
  4. 其余服务与窗口按当前语言构建。
- `LanguagePackStore`：
  - 发现、校验、导入（`.iclang` ZIP 或目录）、删除；
  - 校验：ID 正则、locale 在支持清单、`ApiVersion == 1`、字符串文件在包内、≤4 MiB、键集合与 en-US 完全一致、占位符一致；
  - 用户包优先于随包分发的同名包，版本高者优先。
- 语言包格式：

```json
// langpack.json
{
  "Id": "inkcanvas.lang.zh-hans",
  "Name": "简体中文",
  "Locale": "zh-Hans",
  "Version": "1.0.0",
  "ApiVersion": 1,
  "Strings": "strings.json"
}
```

### 4.4 HarmonyOS 运行时

- `harmony/core/src/main/ets/i18n/I18n.ts`：
  - `t(key, ...args)`、`setLanguage(tag)`、`currentLanguage()`、`isRightToLeft()`；
  - 启动时从 `Settings.json` 读取语言，`auto` 用 `@ohos.i18n` 的系统语言；
  - 内置 5 个语言表由生成器写入，缺失键回退 en-US。
- `Index.ets`、`SettingsNavigation.ets`、`FloatingBar`、`DesktopToolbarPage`、对话框等改为 `t(...)`。
- 重启生效：设置保存后提示“重启应用后生效”。

### 4.5 设置项

- `AppSettings.Appearance.Language`（C#）与 `AppearanceSettings.language`（ArkTS），默认 `"auto"`。
- `Settings.json` 键：`appearance.language`。
- Windows 设置→外观：下拉框列出“跟随系统”、English（内置）、已安装语言包（按本地名称排序）；按钮“导入语言包…”“打开语言包文件夹”。
- Harmony 设置→外观：5 个语言 + 跟随系统。
- 切换后：保存设置，弹窗提示重启；Windows 提供“立即重启”。

### 4.6 字体与 RTL

`parity/i18n/locales.json` 中每语言声明：

| 语言 | Windows 字体 | Harmony 字体 |
|---|---|---|
| zh-Hans | Microsoft YaHei UI | HarmonyOS Sans SC（未验证） |
| zh-Hant-HK/TW | Microsoft JhengHei UI | HarmonyOS Sans TC（未验证） |
| ja-JP | Yu Gothic UI | — |
| ko-KR | Malgun Gothic | — |
| hi-IN | Nirmala UI | — |
| th-TH | Leelawadee UI | — |
| ar | Segoe UI | — |
| 其他 | Segoe UI | HarmonyOS Sans |

- Windows：`LocalizedTypography.Apply(FrameworkElement root, string tag)` 设置根元素 `FontFamily` 与 `FlowDirection`；所有窗口/对话框在构建时调用。
- 墨迹文字对象缺省字体改为按当前语言选择（新对象生效，旧对象保持原字体）。
- 公式仍用 Cambria Math；代码/日志仍用 Consolas，不受 UI 语言影响。
- Harmony：zh-Hans/zh-Hant 尝试设置对应家族，失败回退默认；仅 5 语言，无日韩字形需求。

## 5. 跨架构互认契约

- `parity/manifest.json` 新增 feature `system-localization`：
  - C#：`LocalizationService.cs`、`LanguagePackStore.cs`、`AppSettings.cs`、`Stores.cs`；
  - ArkTS：`I18n.ts`、`AppSettings.ts`、`SettingsCodec.ts`；
  - vectors：`i18n-resolve.json`、`i18n-format.json`；
  - 同步 `denominator` 与 `coverage`。
- 新 `harmony/core/src` 文件必须带 `@parity` 锚点；更新 `parity/anchors.json`（双向一致）。
- 新 schema：`parity/schemas/langpack.schema.json`，并加入 `tools/parity-check.mjs` 的 `SCHEMAS` 数组。
- `settings.schema.json` 的 `appearance` 增加 `language: string`（不加入 `required`，兼容旧文件）。
- `settings-roundtrip.json` 的 6 个 expected 全量对象增加 `appearance.language`。
- 纯逻辑向量：语言解析、回退、占位符格式化由两侧共同消费。
- 不修改 `.icink`/白板包/PPT 清单的键名与数值格式。

## 6. API 版本策略

- 语言包 `ApiVersion: 1`；宿主只加载同名版本，未来扩展时递增。
- HarmonyOS 仅使用稳定 API：`@ohos.i18n`（系统语言）、现有资源管理；不依赖 API 26 独有字体管理能力。
- 字体家族名不可用时静默回退系统默认，不阻断启动。

## 7. 验证策略

| 层级 | 方式 | 状态 |
|---|---|---|
| 逻辑 | C# 单元测试：解析/回退/占位符/包校验/设置往返 | 待运行 |
| 逻辑 | ArkTS 向量：同一 `i18n-*.json` | 待运行 |
| 契约 | `node tools/parity-check.mjs --final` | 待运行 |
| 向量 | `node ... parity/run-vectors.mjs` | 待运行 |
| Windows 构建 | `.\build.ps1 build`（先结束 InkCanvas.App） | 待运行 |
| Windows 运行 | 23 语言逐一切换、重启、截图抽查设置/浮条/对话框 | 待运行 |
| Harmony 构建 | `hvigorw assembleHap`（26.0.1 Beta1 工具链） | 待运行 |
| Harmony 真机/模拟器 | 5 语言切换、字体字形 | **未验证（无设备）** |
| 翻译质量 | 生成器完整性 + 术语表 + 人工抽查 | 待运行 |

## 8. 风险与取舍

| 风险 | 处理 |
|---|---|
| 23 语言翻译量大且质量参差 | 统一术语表、占位符校验、按语言抽查；文档注明建议母语审校 |
| 字符串迁移遗漏 | 提取脚本统计剩余中文字面量；诊断/日志类明确排除 |
| 诊断断言中文文本 | 诊断统一在 zh-Hans 下运行，或断言改为 `Loc.T` 期望值 |
| 语言包是数据插件，需防路径逃逸/超大文件 | 严格校验、大小上限、相对路径、JSON only |
| 重启才生效影响体验 | 保存后明确提示，Windows 提供立即重启 |
| Harmony 字体家族名不确定 | 回退系统默认；标注未真机验证 |
| 现有工作区有大量未提交改动 | 实现按区域增量提交，避免混入无关改动 |

## 9. 自主决策记录

1. 用户 2026-12-07 留言：语言包以独立插件提供、英文内置、鸿蒙完整内置；授权自主决策且不打扰。据此：
   - Windows 内置 en-US；其余 22 个语言为 `LanguagePacks/` 数据包，随安装包一并分发，可单独删除；
   - HarmonyOS 内置 5 个约定语言，不做外部包；
   - 采用重启生效，避免两侧窗口树重建风险。
2. 不使用系统原生资源限定符（`.resw`/`x:Uid`/`app.string`）作为主方案，因为两侧共享翻译源与 HAR 资源限制；OS 级字符串（应用名、权限说明）仍用原生资源单独处理。
3. 语言包采用数据型扩展而非独立进程，降低复杂度；严格校验保证安全。
4. 默认语言 `auto`；系统语言无对应包时回退 en-US。
5. 翻译由 AI 精修生成，统一术语；发布前建议母语审校（文档与 CHANGELOG 如实标注）。

## 10. 需真机验证清单

- HarmonyOS：5 语言切换后全部页面文本；`HarmonyOS Sans SC/TC` 家族名是否生效；繁中字形是否为台湾/香港字形；长文本是否溢出。
- Windows：23 语言下设置面板、浮条、板工具栏、对话框、模块窗口的截断/换行；阿拉伯语 RTL；日语汉字与简中汉字字形差异。
- 语言包导入/删除/缺失回退。
- 安装器是否随包分发 `LanguagePacks/`。

## 11. 参考

- `docs/EXTENSIONS.md`（扩展包目录与校验）
- `docs/superpowers/research/harmony/11-devices-design.md` §6.8
- `.claude/skills/harmony-os/dev/references/localization-kit.md`
- `parity/manifest.json`、`parity/schemas/settings.schema.json`
