# InkCanvas 多语言实现计划

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Windows 内置英文 + 22 个独立语言包插件、HarmonyOS 内置 5 语言，共享 `parity/i18n` 单一翻译源，设置面板可切换并重启生效，中日韩字体正确、阿拉伯语 RTL。

**Architecture:** `parity/i18n` 保存按语言/区域拆分的扁平键值表；`tools/gen-i18n.mjs` 生成 C# 内置表与键常量、Windows `LanguagePacks/<id>/` 数据包、ArkTS 5 个内置表。C# 与 ArkTS 各自提供纯逻辑 `LocaleResolver`/`MessageFormatter` 与运行时 `Loc`/`t()`；语言存 `Settings.json` 的 `appearance.language`，重启后按启动顺序解析。

**Tech Stack:** .NET 10 / WinUI 3 / System.Text.Json；ArkTS（兼容 TS 严格子集）/ @ohos.i18n；Node 22 ESM 工具；JSON Schema。

**Spec:** `docs/superpowers/specs/2026-12-07-localization-design.md`

## Global Constraints

- 支持语言（Windows 23）：`en-US`, `en-GB`, `zh-Hans`, `es-ES`, `es-419`, `fr-FR`, `de-DE`, `ru-RU`, `pt-BR`, `tr-TR`, `hi-IN`, `vi-VN`, `ja-JP`, `it-IT`, `th-TH`, `ko-KR`, `id-ID`, `ar`, `zh-Hant-HK`, `zh-Hant-TW`, `da-DK`, `sv-SE`, `nl-NL`。
- HarmonyOS 内置 5：`en-US`, `en-GB`, `zh-Hans`, `zh-Hant-HK`, `zh-Hant-TW`。
- Windows 仅 `en-US` 内置；其余 22 个是独立 `LanguagePacks/<packId>/` 数据包，随安装包分发、可删除。
- 设置键固定为 `appearance.language`，默认 `"auto"`；语言标签大小写按上表。
- 回退顺序：当前语言 → en-US → 返回 key。
- `.icink`、`Settings.json`、自动保存文件名与所有日志/文件名格式保持 invariant，不随语言变化。
- 翻译键为扁平点分；占位符使用非负十进制索引（如 `{0}`、`{10}`）；所有语言键集合必须与 en-US 完全一致。
- `parity-check`、`run-vectors`、`build.ps1 build/test` 必须通过；Harmony 真机/模拟器无法验证时明确标注「未验证」。
- 工作区已有大量未提交改动：只 `git add` 本任务文件，禁止 `git add -A`。

## Review Focus

- 语言包缺键、JSON 损坏、路径逃逸或超过 4 MiB 时：应用必须正常以 en-US 启动，设置页提示原因，不得崩溃或显示空白。
- 占位符数量/编号不一致的语言包：导入时必须拒绝并给出具体键，UI 不得抛 `FormatException`。
- 阿拉伯语：窗口文本方向为 RTL，按钮/标签不被裁切；墨迹、数字、文件名不受影响。
- 缺少区域字体的系统（如未安装 Yu Gothic/Malgun Gothic）：回退 Segoe UI/系统默认，不出现豆腐块。
- 删除当前语言包后重启：回退 en-US 并更新设置，不出现空语言或启动失败。

---

### Task 1: 语言元数据、目录校验与生成器骨架

**Files:**
- Create: `parity/i18n/locales.json`
- Create: `parity/i18n/glossary.json`
- Create: `tools/gen-i18n.mjs`
- Create: `tools/i18n-extract.mjs`
- Create: `parity/schemas/langpack.schema.json`
- Modify: `tools/parity-check.mjs`（`SCHEMAS` 数组加入 `langpack`）

**Interfaces:**
- `locales.json`：`{ schemaVersion, fallback: "en-US", source: "zh-Hans", locales: [{ tag, displayName, nativeName, platforms: ["windows"|"harmony"], builtIn: { windows: bool, harmony: bool }, rtl: bool, fonts: { windows: string, harmony: string }, packId: string|null }] }`
- `glossary.json`：`{ "_note": string, "terms": [{ "zh-Hans": string, "en-US": string, "note": string }] }`
- `gen-i18n.mjs` 导出 `loadCatalog()`, `validateCatalog()`, `generate({check})`；CLI `node tools/gen-i18n.mjs [--check]`。
- `i18n-extract.mjs` 输出 `artifacts/i18n-report.json`：`{ generatedAt, files: [{ path, literals: [{ line, text }] }], total }`。

- [ ] **Step 1: 写 `parity/i18n/locales.json`**

按 Global Constraints 的 23 个语言逐项填写；`en-US` 的 `builtIn.windows=true`，5 个语言 `builtIn.harmony=true`；`ar` 的 `rtl=true`。字体按设计 §4.6：zh-Hans `Microsoft YaHei UI`/`HarmonyOS Sans SC`，zh-Hant-* `Microsoft JhengHei UI`/`HarmonyOS Sans TC`，ja-JP `Yu Gothic UI`，ko-KR `Malgun Gothic`，hi-IN `Nirmala UI`，th-TH `Leelawadee UI`，其余 `Segoe UI`；Harmony 其余 `HarmonyOS Sans`。每个非 en-US 的 Windows 语言 `packId = "inkcanvas.lang." + tag.toLowerCase()`。

- [ ] **Step 2: 写 `parity/i18n/glossary.json`**

至少包含：浮条=Floating bar、白板=Whiteboard、黑板=Blackboard、批注=Annotation、墨迹=Ink、笔迹=Stroke、荧光笔=Highlighter、橡皮=Eraser、笔尖=Pen tip、图层=Layer、页面=Page、文稿库=Board library、视频展台=Visualizer、助教=Assistant、几何画板=Geometry board、设置=Settings、外观=Appearance、快捷键=Shortcut。

- [ ] **Step 3: 写生成器骨架与校验**

`validateCatalog()` 必须检查：en-US 键集合非空；每个语言目录只含 `.json` 且值为字符串；所有语言键集合 = en-US 键集合；同一键占位符编号集合一致；键匹配 `^[a-z][A-Za-z0-9]*(\.[a-z][A-Za-z0-9]*)+$` 且总长 ≤ 160；单值 ≤ 4000 字符。失败时打印 `locale + key + 原因` 并 `process.exit(1)`。`--check` 只校验目录，不写生成物。

- [ ] **Step 4: 写提取脚本**

扫描 `src/**/*.cs`、`harmony/**/*.ets|ts`（排除 `bin`、`obj`、`build`、`oh_modules`、`Diagnostics`），用正则提取含 `\p{Script=Han}` 的字符串字面量，跳过 `//` 注释与 `FileLog`/`Console` 行。输出按文件分组。

- [ ] **Step 5: 注册 schema 并验证工具可运行**

`langpack.schema.json` 约束 `Id`（小写点分）、`Name`、`Locale`（`locales.json` 的 tag）、`Version`（semver）、`ApiVersion`=1、`Strings`（相对文件名）。运行：

```bash
node tools/gen-i18n.mjs --check
node tools/i18n-extract.mjs
node tools/parity-check.mjs
```

Expected：第一条在目录为空时报告「no locales/catalog」并退出 1（后续任务补齐）；提取脚本生成报告；parity-check 仍通过。

- [ ] **Step 6: Commit**

```bash
git add parity/i18n parity/schemas/langpack.schema.json tools/gen-i18n.mjs tools/i18n-extract.mjs tools/parity-check.mjs
git commit -m "feat(i18n): add locale metadata, catalog generator skeleton and extractor"
```

---

### Task 2: C# 本地化纯逻辑与运行时门面

**Files:**
- Create: `src/InkCanvas.Core/Localization/LocaleResolver.cs`
- Create: `src/InkCanvas.Core/Localization/MessageFormatter.cs`
- Create: `src/InkCanvas.Core/Localization/LocalizationService.cs`
- Create: `src/InkCanvas.Core/Localization/Loc.cs`
- Create: `src/InkCanvas.Core/Localization/LocaleInfo.cs`
- Create: `src/InkCanvas.Core/Localization/InkFontDefaults.cs`
- Generated by Task 1 tool: `src/InkCanvas.Core/Localization/BuiltinStrings.cs`, `BuiltinLocales.cs`, `LocKeys.cs`
- Test: `tests/InkCanvas.Core.Tests/LocalizationTests.cs`

**Interfaces:**
- `public static string LocaleResolver.Resolve(string requested, IReadOnlyList<string> available, string systemLanguage, string fallback = "en-US")`
  - `requested == "auto"` 时用 `systemLanguage`；先精确匹配（忽略大小写），再语言匹配（`zh-CN`→`zh-Hans`、`zh-TW`→`zh-Hant-TW`、`zh-HK`→`zh-Hant-HK`、`es-419` 精确；其余取主语言），最后 `fallback`。
- `public static string MessageFormatter.Format(string template, IReadOnlyList<string> args)`
  - 只替换 `{n}`，`n` 越界保留原样；`{{`/`}}` 不特殊处理。
- `public sealed class LocalizationService(string currentTag, IReadOnlyDictionary<string,string> strings, bool isRightToLeft)`，方法 `T(string key)`, `T(string key, params object[] args)`, 属性 `CurrentTag`, `IsRightToLeft`。
- `public static class Loc`：`Initialize(LocalizationService)`, `T(...)`, `IsRightToLeft`, `CurrentTag`。
- `public static class InkFontDefaults`：`public static string TextFontFamily { get; }`，按 `Loc.CurrentTag` 返回设计 §4.6 的 Windows 字体，缺省 `Microsoft YaHei UI`。

- [ ] **Step 1: 写失败测试**

`LocalizationTests` 覆盖：auto+系统 zh-CN→zh-Hans；auto+未知系统→en-US；显式 de-DE 可用→de-DE；显式 de-DE 不可用→en-US；zh-TW→zh-Hant-TW；en-GB 精确；`{0}` 替换；`{1}` 越界保留；缺键回退 en-US；en-US 也缺时返回 key。

- [ ] **Step 2: 运行测试确认失败**

Run: `dotnet test tests/InkCanvas.Core.Tests/InkCanvas.Core.Tests.csproj --filter FullyQualifiedName~LocalizationTests`
Expected: 编译失败/测试不存在。

- [ ] **Step 3: 实现上述类型**

`LocalizationService.T` 用 `InvariantCulture` 调 `MessageFormatter.Format`。`Loc` 未初始化时返回 key（不抛异常）。`InkFontDefaults` 不引用 WinUI。

- [ ] **Step 4: 运行测试确认通过**

Run: 同 Step 2。Expected: PASS。

- [ ] **Step 5: Commit**

```bash
git add src/InkCanvas.Core/Localization tests/InkCanvas.Core.Tests/LocalizationTests.cs
git commit -m "feat(core): add locale resolution, message formatting and Loc facade"
```

---

### Task 3: ArkTS 本地化纯逻辑与向量

**Files:**
- Create: `harmony/core/src/main/ets/i18n/LocaleResolver.ts`
- Create: `harmony/core/src/main/ets/i18n/MessageFormatter.ts`
- Create: `harmony/core/src/main/ets/i18n/I18n.ts`
- Create: `parity/vectors/i18n-resolve.json`
- Create: `parity/vectors/i18n-format.json`
- Modify: `harmony/core/Index.ts`（导出）

**Interfaces:**
- `export function resolveLocale(requested: string, available: string[], systemLanguage: string, fallback?: string): string`
- `export function formatMessage(template: string, args: string[]): string`
- `export function t(key: string, ...args: (string|number)[]): string`；`export function setLanguage(tag: string): void`；`export function currentLanguage(): string`；`export function isRightToLeft(): boolean`。
- 每个新 `.ts` 首行 `// @parity src/InkCanvas.Core/Localization/<file>.cs`。

- [ ] **Step 1: 写向量文件**

`i18n-resolve.json` 的 `entry` 为 `harmony/core/src/main/ets/i18n/LocaleResolver.ts`，`fn` 为 `resolveLocale`，cases 覆盖 Task 2 的 8 种场景。`i18n-format.json` 的 `entry` 为 `MessageFormatter.ts`，`fn` 为 `formatMessage`，覆盖 `{0}`、多参数、越界、无占位符。

- [ ] **Step 2: 运行向量确认失败**

Run: `node --experimental-transform-types --experimental-loader ./parity/ts-resolve-loader.mjs parity/run-vectors.mjs --only i18n`
Expected: 模块/导出不存在。

- [ ] **Step 3: 实现三个文件**

`I18n.ts` 内置表由 Task 7 生成；本任务先用 `const TABLES: Record<string, Record<string,string>> = {}` 占位并保证类型可编译。`setLanguage` 解析后设置模块级 `current`。

- [ ] **Step 4: 运行向量确认通过**

Run: 同 Step 2。Expected: `vectors: 2 passed, 0 failed`。

- [ ] **Step 5: Commit**

```bash
git add harmony/core/src/main/ets/i18n harmony/core/Index.ts parity/vectors/i18n-resolve.json parity/vectors/i18n-format.json
git commit -m "feat(harmony): add locale resolution and message formatting with golden vectors"
```

---

### Task 4: Windows 语言包存储、校验与导入

**Files:**
- Create: `src/InkCanvas.Core/Localization/LanguagePack.cs`
- Create: `src/InkCanvas.Core/Localization/LanguagePackValidator.cs`
- Create: `src/InkCanvas.App/Services/LanguagePackStore.cs`
- Test: `tests/InkCanvas.Core.Tests/LanguagePackTests.cs`

**Interfaces:**
- `public sealed record LanguagePack(string Id, string Name, string Locale, string Version, int ApiVersion, string Directory);`
- `public static class LanguagePackValidator`：
  - `ValidateManifest(LanguagePack pack, IReadOnlySet<string> supportedLocales)` 返回 `string?`（null 表示通过）。
  - `ValidateStrings(IReadOnlyDictionary<string,string> strings, IReadOnlyDictionary<string,string> baseline)` 返回 `IReadOnlyList<string>` 错误键列表。
- `public sealed class LanguagePackStore(string appDirectory, string userDirectory)`：
  - `IReadOnlyList<LanguagePack> Discover()`：先随包目录后用户目录；同 Locale 取版本高者。
  - `string? Import(string sourcePath)`：接受 `.iclang`/`.zip` 或目录，校验后复制到 `userDirectory/<packId>`，返回错误或 null。
  - `void Remove(string packId)`。
  - `IReadOnlyDictionary<string,string> LoadStrings(LanguagePack pack)`。

- [ ] **Step 1: 写失败测试**

覆盖：合法清单通过；`ApiVersion != 1` 拒绝；locale 不在支持清单拒绝；`Strings` 为 `../evil.json` 拒绝；键缺失返回该键；占位符不一致返回该键；导入 zip 后 `Discover()` 能看到；超大文件（>4 MiB）拒绝；删除目录后不再发现。

- [ ] **Step 2: 运行测试确认失败**

Run: `dotnet test tests/InkCanvas.Core.Tests/InkCanvas.Core.Tests.csproj --filter FullyQualifiedName~LanguagePackTests`
Expected: FAIL。

- [ ] **Step 3: 实现校验与存储**

路径校验用 `Path.GetFullPath` + `StartsWith(directory + separator)` + reparse point 检查（参考 `ExtensionPackages.EntryPath`）。ZIP 用 `System.IO.Compression.ZipFile`，只解压白名单文件（`langpack.json`、`strings.json`）。上限 4 MiB。

- [ ] **Step 4: 运行测试确认通过**

Run: 同 Step 2。Expected: PASS。

- [ ] **Step 5: Commit**

```bash
git add src/InkCanvas.Core/Localization/LanguagePack.cs src/InkCanvas.Core/Localization/LanguagePackValidator.cs src/InkCanvas.App/Services/LanguagePackStore.cs tests/InkCanvas.Core.Tests/LanguagePackTests.cs
git commit -m "feat(i18n): add language pack discovery, validation and import"
```

---

### Task 5: 设置契约与跨平台 codec

**Files:**
- Modify: `src/InkCanvas.Core/Settings/AppSettings.cs`（`AppearanceSettings`）
- Modify: `src/InkCanvas.Features/Persistence/Stores.cs`（如需要默认处理）
- Modify: `harmony/core/src/main/ets/settings/AppSettings.ts`
- Modify: `harmony/core/src/main/ets/persistence/SettingsCodec.ts`
- Modify: `parity/schemas/settings.schema.json`
- Modify: `parity/vectors/settings-roundtrip.json`
- Modify: `tests/InkCanvas.Core.Tests/AppearanceSettingsTests.cs`

**Interfaces:**
- C#：`[JsonPropertyName("language")] public string Language { get; set; } = "auto";`
- ArkTS：`AppearanceSettings.language: string`；`createDefaultSettings()` 写入 `'auto'`；`SettingsCodec` 的 appearance `FieldDef` 增加 `language`（字符串，默认 `auto`）。

- [ ] **Step 1: 写失败测试**

C# 测试断言：`new AppSettings().Appearance.Language == "auto"`；序列化包含 `"language":"auto"`；反序列化 `{"appearance":{"language":"ja-JP"}}` 得到 `ja-JP`；未知/空值回落 `auto`。

- [ ] **Step 2: 运行 C# 测试确认失败**

Run: `dotnet test tests/InkCanvas.Core.Tests/InkCanvas.Core.Tests.csproj --filter FullyQualifiedName~AppearanceSettingsTests`
Expected: FAIL。

- [ ] **Step 3: 修改 C#/ArkTS/schema/向量**

`settings.schema.json` 的 `appearance.properties` 增加 `"language": { "type": "string", "enum": ["auto", ...23 tags] }`，不加入 `required`。`settings-roundtrip.json` 的 6 个 expected 的 `appearance` 都增加 `"language": "auto"`。

- [ ] **Step 4: 运行两侧验证**

Run: `dotnet test ... --filter FullyQualifiedName~AppearanceSettingsTests`；`node --experimental-transform-types --experimental-loader ./parity/ts-resolve-loader.mjs parity/run-vectors.mjs --only settings-roundtrip`。
Expected: 都 PASS。

- [ ] **Step 5: Commit**

```bash
git add src/InkCanvas.Core/Settings/AppSettings.cs src/InkCanvas.Features/Persistence/Stores.cs harmony/core/src/main/ets/settings/AppSettings.ts harmony/core/src/main/ets/persistence/SettingsCodec.ts parity/schemas/settings.schema.json parity/vectors/settings-roundtrip.json tests/InkCanvas.Core.Tests/AppearanceSettingsTests.cs
git commit -m "feat(settings): persist appearance.language across both platforms"
```

---

### Task 6: Windows 设置页语言入口、导入与重启提示

**Files:**
- Create: `src/InkCanvas.App/Views/SettingsWindow.Language.cs`
- Modify: `src/InkCanvas.App/Views/SettingsWindow.Categories.cs:222-260`（`BuildAppearanceSettings`）
- Modify: `src/InkCanvas.App/Services/AppServices.cs`（初始化 `LocalizationService`、暴露 `LanguagePacks`）
- Modify: `src/InkCanvas.App/Views/SettingsWindow.cs`（重建/关闭时刷新）
- Create: `src/InkCanvas.Controls/Theming/LocalizedTypography.cs`
- Test: `src/InkCanvas.App/Diagnostics/LanguageRegression.cs`（诊断入口）
- Modify: `src/InkCanvas.App/App.xaml.cs`（注册 `--languagecheck=`）

**Interfaces:**
- `AppServices.LanguagePacks`（`LanguagePackStore`）、`AppServices.Localization`（`LocalizationService`）。
- `LocalizedTypography.Apply(FrameworkElement root)`：按 `Loc.CurrentTag` 设置 `FontFamily` 与 `FlowDirection`。
- 语言选项：`("auto", "跟随系统")` + en-US + 每个已发现语言包的 `Locale`/`Name`。
- `SelectLanguage(string tag)`：写 `S.Appearance.Language = tag`，`Commit()`，弹 `ContentDialog`（“重启 Ink Canvas 后生效” / 按钮“立即重启”“稍后”）。

- [ ] **Step 1: 接入启动顺序**

`AppServices` 构造函数在 `Settings = Store.Load()` 之后、其余 UI 服务之前：`LanguagePacks = new LanguagePackStore(AppContext.BaseDirectory, Store.Directory); var packs = LanguagePacks.Discover(); Localization = new LocalizationService(...); Loc.Initialize(Localization);`。缺包时回退 en-US 并把 `Appearance.Language` 改回 `en-US`。

- [ ] **Step 2: 实现设置行**

在 `BuildAppearanceSettings()` 顶部加入 `LanguageRow()`：`ComboBox` + “导入语言包…” + “打开语言包文件夹”。导入成功后刷新选项并提示。

- [ ] **Step 3: 实现重启提示**

`ContentDialog` 的“立即重启”执行 `Process.Start(Environment.ProcessPath); Application.Current.Exit();`；“稍后”仅关闭。

- [ ] **Step 4: 写诊断并运行**

`--languagecheck=<dir>`：设置 `Appearance.Language="ja-JP"`、保存、重启进程后检查设置窗口标题/语言下拉/一个按钮文本为日文；输出 `languagecheck: ok/failed`。先运行：

```powershell
.\build.ps1 build
.\build.ps1 run -- --languagecheck=D:\tmp\langcheck
```

Expected: 构建成功；诊断输出 ok。若没有日文包，先放入 Task 7 生成的包。

- [ ] **Step 5: Commit**

```bash
git add src/InkCanvas.App/Views/SettingsWindow.Language.cs src/InkCanvas.App/Views/SettingsWindow.Categories.cs src/InkCanvas.App/Views/SettingsWindow.cs src/InkCanvas.App/Services/AppServices.cs src/InkCanvas.Controls/Theming/LocalizedTypography.cs src/InkCanvas.App/Diagnostics/LanguageRegression.cs src/InkCanvas.App/App.xaml.cs
git commit -m "feat(winui): add language picker, pack import and restart prompt"
```

---

### Task 7: en-US 目录编写与生成物落地

**Files:**
- Create: `parity/i18n/catalog/en-US/*.json`（按区域：`app.json`, `settings.json`, `floating-bar.json`, `board.json`, `dialogs.json`, `controls.json`, `modules-pdf.json`, `modules-ai.json`, `modules-geometry.json`, `modules-library.json`, `modules-infinite.json`, `modules-other.json`）
- Generate: `src/InkCanvas.Core/Localization/BuiltinStrings.cs`, `BuiltinLocales.cs`, `LocKeys.cs`, `src/InkCanvas.Core/InkCanvas.Core.csproj`（EmbeddedResource）
- Generate: `language-packs/inkcanvas.lang.<tag>/langpack.json + strings.json`（先由 Task 8 翻译后生成）
- Test: `tests/InkCanvas.Core.Tests/LocalizationCatalogTests.cs`

**Interfaces:**
- 区域文件为扁平 `{ "key": "English text" }`。
- 键前缀：`app.`, `settings.`, `floatingBar.`, `board.`, `dialogs.`, `controls.`, `modules.pdf.`, `modules.ai.`, `modules.geometry.`, `modules.library.`, `modules.infinite.`, `modules.other.`。
- 生成器把 en-US 作为 `BuiltinStrings`，并生成 `LocKeys` 常量（键中 `.`→`_`，非字母数字→`_`）。

- [ ] **Step 1: 运行提取脚本并按区域归档**

运行 `node tools/i18n-extract.mjs`，按文件归属把字面量分到 12 个区域；排除 `Diagnostics/`、`FileLog`、内部异常文本。每个区域文件先写英文，键名使用“区域.对象.动作/标签”，例如 `settings.appearance.language.title`、`floatingBar.hide.tooltip`。

- [ ] **Step 2: 生成并写完整性测试**

Run: `node tools/gen-i18n.mjs`。测试断言：`BuiltinStrings` 非空、所有 `LocKeys` 常量在字典中存在、`Loc.T` 对随机键返回非空、`InkFontDefaults` 按标签返回预期字体。

- [ ] **Step 3: 运行测试**

Run: `dotnet test tests/InkCanvas.Core.Tests/InkCanvas.Core.Tests.csproj --filter FullyQualifiedName~LocalizationCatalogTests`
Expected: PASS。

- [ ] **Step 4: Commit**

```bash
git add parity/i18n/catalog/en-US src/InkCanvas.Core/Localization/BuiltinStrings.cs src/InkCanvas.Core/Localization/BuiltinLocales.cs src/InkCanvas.Core/Localization/LocKeys.cs src/InkCanvas.Core/InkCanvas.Core.csproj tests/InkCanvas.Core.Tests/LocalizationCatalogTests.cs
git commit -m "feat(i18n): author English catalog and generate built-in tables"
```

---

### Task 8: 22 个语言翻译与 Windows 语言包生成

**Files:**
- Create: `parity/i18n/catalog/<tag>/*.json`（22 个非 en-US 语言）
- Generate: `language-packs/inkcanvas.lang.<tag>/langpack.json + strings.json`（22 个）
- Create: `tools/check-i18n-quality.mjs`
- Modify: `.github/workflows/dotnet-desktop.yml`（构建后运行 `gen-i18n --check` 与 `check-i18n-quality`）

**Interfaces:**
- 每个语言目录的键集合与 en-US 完全一致；占位符一致；术语遵循 `glossary.json`。
- `check-i18n-quality.mjs` 检查：空值、首尾空白、连续空格、CJK 出现在非 CJK 语言（允许品牌名/技术词白名单）、英文残留比例（非 en-US 语言中与 en-US 完全相同的值超过 10% 时警告）、长度膨胀（>1.35× 警告）。

- [ ] **Step 1: 按语言并行翻译**

每个语言一个子代理，读取 en-US 全部区域文件与 `glossary.json`，写该语言同名区域文件。要求意译、保留占位符、术语一致、按钮文本简洁（德语/俄语允许 1.3× 长度）。

- [ ] **Step 2: 运行生成与质量检查**

Run: `node tools/gen-i18n.mjs && node tools/check-i18n-quality.mjs`。
Expected: 0 错误；警告列表记录到 `docs/harmony-porting-notes.md` 的验证边界。

- [ ] **Step 3: 抽查 6 个语言**

人工抽查 zh-Hans、ja-JP、de-DE、ru-RU、ar、hi-IN 各 10 个键，确认占位符、术语、RTL 文案（ar）无方向性错误；发现的问题就地修正。

- [ ] **Step 4: Commit**

```bash
git add parity/i18n/catalog language-packs tools/check-i18n-quality.mjs .github/workflows/dotnet-desktop.yml
git commit -m "feat(i18n): add 22 translations and generate Windows language packs"
```

---

### Task 9: Windows 核心外壳文案迁移

**Files:**
- Modify: `src/InkCanvas.App/Views/SettingsWindow.cs`
- Modify: `src/InkCanvas.App/Views/SettingsWindow.Categories.cs`
- Modify: `src/InkCanvas.App/Views/SettingsWindow.Archive.cs`, `.Availability.cs`, `.Calibration.cs`, `.Displays.cs`, `.Extensions.cs`, `.ExtensionRepository.cs`, `.Guide.cs`, `.Lottery.cs`, `.Modules.cs`, `.Search.cs`, `.Shortcuts.cs`, `.Storage.cs`
- Modify: `src/InkCanvas.App/Views/YesOrNoWindow.cs`, `NoticeWindow.cs`, `InfoWindow.cs`, `MessageDialogLayout.cs`
- Modify: `src/InkCanvas.Controls/Controls/FloatingBar.cs`, `SelectionToolbar.cs`, `PenPalette.cs`, `EraserPalette.cs`, `InkColorPalette.cs`, `BoardGesturePanel.cs`
- Modify: `src/InkCanvas.App/Views/BoardWindow.cs`, `BoardWindow.More.cs`, `FloatingBarWindow.cs`, `BarPanelWindow.cs`, `FoldedBarHandleWindow.cs`
- Modify: `src/InkCanvas.Core/Settings/SettingsCategoryCatalog.cs`, `SettingsSearch.cs`, `OriginalMenuCatalog.cs`
- Test: `src/InkCanvas.App/Diagnostics/SettingsActivationRegression.cs` 等改为用 `Loc.T` 期望值

**Interfaces:**
- 所有用户可见文案改为 `Loc.T(LocKeys...)`；组合框选项在构建时 `new[] { Loc.T(...), ... }`。
- `SettingsCategoryCatalog.Pages` 改为键而非中文；路由与搜索用稳定 id。
- `SettingsWindow.Availability.cs` 的 `RequireSetting` 改为设置路径 id（如 `"canvas.holdMilliseconds"`），不再用中文标题。

- [ ] **Step 1: 迁移设置面板与对话框**

逐文件替换；每个 `ContentDialog`/窗口标题/按钮/提示文字使用对应键。搜索索引在 `EnsureSearchIndex()` 中使用当前语言标题 + 中英关键词别名。

- [ ] **Step 2: 迁移浮条与板工具栏**

`FloatingBar` 的 `AddPrimary`/`ExtraCell`/`Command` 调用改传 `Loc.T`；`RefreshSettingsVisuals()` 不负责重译（重启生效）。

- [ ] **Step 3: 迁移目录与可用性键**

`SettingsCategoryCatalog` 使用 id + `Loc.T`；`Availability` 按 id 判断；`SettingsSearchTests` 改为断言 id/键，不再断言中文。

- [ ] **Step 4: 构建与诊断**

Run: `.\build.ps1 build`；`.\build.ps1 run -- --settingscheck=D:\tmp\settingscheck`；`--languagecheck=D:\tmp\langcheck`。
Expected: 构建成功；设置在 en-US/zh-Hans/ja-JP 下均能打开、搜索、保存。

- [ ] **Step 5: Commit**

```bash
git add src/InkCanvas.App/Views src/InkCanvas.Controls/Controls src/InkCanvas.Core/Settings tests/InkCanvas.Core.Tests/SettingsSearchTests.cs
git commit -m "feat(winui): localize settings, dialogs, floating bar and board chrome"
```

---

### Task 10: Windows 模块文案迁移

**Files:**
- Modify: `src/InkCanvas.Modules.Pdf/PdfWindow*.cs`, `PdfModule.cs`
- Modify: `src/InkCanvas.Modules.AiAssistant/AssistantWindow*.cs`, `AiConnectionSettingsView.cs`, `AssistantChatCard.cs`
- Modify: `src/InkCanvas.Modules.AnalyticGeometry/GeometryWorkbenchWindow*.cs`, `GeometryWindow.cs`
- Modify: `src/InkCanvas.Modules.Library/LibraryWindow*.cs`, `LibraryModule.cs`
- Modify: `src/InkCanvas.Modules.InfiniteBoard/InfiniteBoardWindow*.cs`
- Modify: `src/InkCanvas.Modules.Visualizer`, `RenderHud`, `InteractionHints`, `ScreenTracking`, `ToolProfiles`, `InkLayers`, `CloudSync`, `FormatCompatibility`, `FloatingWindowInterceptor` 的用户可见文案
- Modify: 17 个 `src/InkCanvas.Modules.*/module.json`（增加 `"NameKey"`）
- Modify: `src/InkCanvas.App/Services/AppServices.cs`（模块名解析）

**Interfaces:**
- `module.json` 保留 `Name`（兼容），新增 `"NameKey": "modules.pdf.name"`；加载时 `NameKey` 存在则 `Loc.T(NameKey)`。
- 模块内文案使用 `modules.<area>.*` 键。

- [ ] **Step 1: 模块清单与加载**

在 17 个 `module.json` 增加 `NameKey`；`AppServices.StartModules`/模块注册处优先 `Loc.T(NameKey)`，缺键回退 `Name`。

- [ ] **Step 2: 按模块并行迁移**

每个模块一个子代理，只改该模块目录；使用 Task 7/8 已定义的键；不得改公共 API。

- [ ] **Step 3: 构建与模块诊断**

Run: `.\build.ps1 build`；依次 `--workspacecheck`、`--librarycheck`、`--aiconnectionscheck`、`--boardchromecheck`（存在则运行）。
Expected: 构建成功；诊断输出 ok。

- [ ] **Step 4: Commit**

```bash
git add src/InkCanvas.Modules.* src/InkCanvas.App/Services/AppServices.cs
git commit -m "feat(modules): localize module windows and manifest display names"
```

---

### Task 11: Windows 字体、RTL 与安装包分发

**Files:**
- Modify: `src/InkCanvas.Ink/Rendering/FormulaSceneRenderer.cs`（`ContainsCjk` 分支改用 `InkFontDefaults.TextFontFamily`）
- Modify: `src/InkCanvas.Ink/Rendering/AiTextLayout.cs`
- Modify: `src/InkCanvas.Features/Board/AiObjects/BoardTextObject.cs`, `BoardFormulaObject.cs`, `BoardAiObjectSerialization.cs`
- Modify: `src/InkCanvas.Features/AiAssistant/BoardPlanWriter.cs`
- Modify: 所有顶层窗口构造函数调用 `LocalizedTypography.Apply(root)`（Task 6 已建 helper）
- Modify: `src/InkCanvas.App/InkCanvas.App.csproj`（复制 `language-packs/**` 到输出 `LanguagePacks/`）
- Modify: `InkCanvas.iss`（安装 `LanguagePacks/`）
- Test: `src/InkCanvas.App/Diagnostics/LanguageRegression.cs` 增加字体/方向断言

**Interfaces:**
- `InkFontDefaults.TextFontFamily` 在 ja-JP 返回 `Yu Gothic UI`，zh-Hant 返回 `Microsoft JhengHei UI`，缺省 `Microsoft YaHei UI`。
- `LocalizedTypography.Apply` 对 `ar` 设置 `FlowDirection.RightToLeft`，其他 `LeftToRight`。

- [ ] **Step 1: 字体默认值**

替换 4 处硬编码 `Microsoft YaHei UI` 为 `InkFontDefaults.TextFontFamily`（公式仍 `Cambria Math`）。

- [ ] **Step 2: 窗口级字体/方向**

逐个窗口在根元素构建后调用 `LocalizedTypography.Apply`；ContentDialog 单独调用；确认浮条、板工具栏、设置页、模块窗口都覆盖。

- [ ] **Step 3: 打包语言包**

csproj 增加：

```xml
<ItemGroup>
  <Content Include="$(MSBuildThisFileDirectory)..\..\language-packs\**\*.*" Link="LanguagePacks\%(RecursiveDir)%(Filename)%(Extension)" CopyToOutputDirectory="PreserveNewest" CopyToPublishDirectory="PreserveNewest" />
</ItemGroup>
```

`InkCanvas.iss` 的 `[Files]` 增加 `LanguagePacks\*`；安装器语言列表至少保留现有语言并加入语言包目录。

- [ ] **Step 4: 构建并验证**

Run: `.\build.ps1 build`；检查 `artifacts`/bin 下存在 `LanguagePacks/inkcanvas.lang.ja-jp/`；运行 `--languagecheck` 断言 `FontFamily` 为 `Yu Gothic UI`、ar 为 `RightToLeft`。
Expected: 通过。

- [ ] **Step 5: Commit**

```bash
git add src/InkCanvas.Ink src/InkCanvas.Features src/InkCanvas.App/Views src/InkCanvas.App/InkCanvas.App.csproj InkCanvas.iss src/InkCanvas.App/Diagnostics/LanguageRegression.cs
git commit -m "feat(winui): apply localized fonts, RTL and ship language packs"
```

---

### Task 12: HarmonyOS 设置入口与 5 语言文案迁移

**Files:**
- Modify: `harmony/entry/src/main/ets/pages/Index.ets`（设置→外观语言行、启动时 `setLanguage`、核心文案）
- Modify: `harmony/controls/src/main/ets/SettingsNavigation.ets`
- Modify: `harmony/entry/src/main/ets/pages/DesktopToolbarPage.ets`
- Modify: `harmony/controls/src/main/ets/FloatingBar.ets`
- Modify: `harmony/controls/src/main/ets/{FloatingBarCatalog,ShapePickerCatalog,PenPaletteCatalog}.ts`
- Modify: `harmony/core/src/main/ets/settings/OriginalMenuCatalog.ts`
- Modify: `harmony/entry/src/main/ets/entryability/EntryAbility.ets`（启动初始化）
- Modify: `harmony/entry/src/main/ets/entryability/DesktopToolbarAbility.ets`
- Generate: `harmony/core/src/main/ets/i18n/Strings.{EnUs,EnGb,ZhHans,ZhHantHk,ZhHantTw}.ts`（Task 8 生成器）
- Test: `parity/run-vectors.mjs` 全量

**Interfaces:**
- `I18n.ts` 的 `TABLES` 由生成器填充 5 个语言；`setLanguage(settings.appearance.language)` 在 `aboutToAppear` 早期调用。
- 设置语言行：`SettingOptions('界面语言', ['跟随系统','English (United States)','English (United Kingdom)','简体中文','繁體中文（中国香港）','繁體中文（中國台灣）'], ...)`；保存后 `promptAction.showToast({ message: t('settings.appearance.language.restart') })`。

- [ ] **Step 1: 生成 5 语言表并接入启动**

Run: `node tools/gen-i18n.mjs`；确认生成 5 个 `Strings.*.ts`。在 `Index.ets`/`EntryAbility.ets` 启动早期读取设置并 `setLanguage`。

- [ ] **Step 2: 迁移设置与外壳**

`Index.ets` 的 `SettingSection`/`SettingToggle`/`SettingButton`/`SettingInfo` 标题与说明、设置侧栏 `SettingsNavigation`、浮条与桌面工具栏、常用对话框改用 `t(K...)`。`SettingsNavigation` 的搜索关键词按语言提供（至少中英）。

- [ ] **Step 3: 迁移目录与状态文本**

`OriginalMenuCatalog`、`FloatingBarCatalog`、`ShapePickerCatalog`、`PenPaletteCatalog` 及 `DesktopToolbar` 状态文本改为 `t(...)`；`.ts` 目录保留纯数组结构，语言取值在调用处 `t` 或由生成器提供数组键。

- [ ] **Step 4: 运行逻辑验证与 HAP 构建**

Run:

```bash
node --experimental-transform-types --experimental-loader ./parity/ts-resolve-loader.mjs parity/run-vectors.mjs
. tools/harmony-env.ps1; hvigorw assembleHap --mode module -p product=default -p buildMode=debug --no-daemon
```

Expected: 向量全通过；HAP 编译成功（未签名）。真机/模拟器 5 语言切换标注「未验证」。

- [ ] **Step 5: Commit**

```bash
git add harmony/entry harmony/controls harmony/core/Index.ts harmony/core/src/main/ets/i18n harmony/core/src/main/ets/settings/OriginalMenuCatalog.ts
git commit -m "feat(harmony): add language setting and localize shell in five built-in locales"
```

---

### Task 13: parity 契约、文档与全量验证

**Files:**
- Modify: `parity/manifest.json`（新增 `system-localization`，更新 denominator/coverage）
- Modify: `parity/anchors.json`
- Modify: `tools/parity-check.mjs`（若需校验生成物）
- Modify: `docs/harmony-porting-notes.md`
- Modify: `CHANGELOG.md`
- Modify: `README.md`（语言支持与语言包说明）
- Modify: `docs/EXTENSIONS.md`（语言包格式）
- Create: `docs/LANGUAGE-PACKS.md`（导入/制作/校验/卸载）

**Interfaces:**
- manifest feature：
  - csharp：`src/InkCanvas.Core/Localization/LocalizationService.cs`, `LocaleResolver.cs`, `MessageFormatter.cs`, `LanguagePackValidator.cs`, `src/InkCanvas.App/Services/LanguagePackStore.cs`, `src/InkCanvas.Core/Settings/AppSettings.cs`
  - arkts：`harmony/core/src/main/ets/i18n/I18n.ts`, `LocaleResolver.ts`, `MessageFormatter.ts`, `harmony/core/src/main/ets/settings/AppSettings.ts`, `harmony/core/src/main/ets/persistence/SettingsCodec.ts`
  - vectors：`parity/vectors/i18n-resolve.json`, `parity/vectors/i18n-format.json`, `parity/vectors/settings-roundtrip.json`

- [ ] **Step 1: 更新 manifest 与 anchors**

运行 `node tools/parity-check.mjs` 查看缺失锚点；给所有新 `harmony/core/src` 文件加 `// @parity ...`；把扫描结果写入 `anchors.json`（双向一致）；更新 coverage。

- [ ] **Step 2: 全量验证**

Run:

```powershell
node tools/gen-i18n.mjs --check
node tools/check-i18n-quality.mjs
node tools/parity-check.mjs --final
node --experimental-transform-types --experimental-loader ./parity/ts-resolve-loader.mjs parity/run-vectors.mjs
.\build.ps1 build
.\build.ps1 test
```

Expected: 全部通过；记录向量数、锚点数、语言键数。

- [ ] **Step 3: 文档与验证边界**

`docs/harmony-porting-notes.md` 增加：语言数/键数、生成器命令、Windows 23 语言验证结果、Harmony 5 语言仅逻辑与编译验证（真机未验证）、翻译建议母语审校。`CHANGELOG.md` 增加多语言条目。`docs/LANGUAGE-PACKS.md` 写清 `langpack.json`/`strings.json`、`.iclang` ZIP 结构、校验规则与卸载。

- [ ] **Step 4: Commit**

```bash
git add parity docs CHANGELOG.md README.md
git commit -m "docs(i18n): register localization parity feature and document language packs"
```

---

## Self-Review

- 规格覆盖：G1–G9 分别由 Task 6（G1/G4）、Task 4/Task 7（G2）、Task 12（G3）、Task 2/3（G4/G7）、Task 11（G5/G6）、Task 13（G8/G9）覆盖。
- 类型一致性：`LocaleResolver.Resolve`、`MessageFormatter.Format`、`LocalizationService.T`、`LanguagePackValidator` 在 C#/ArkTS 两侧命名一致；`appearance.language` 两侧一致。
- 未覆盖项：安装器 23 语言 UI 本身（仅分发语言包）——设计 G1 只要求应用内；已在 Task 11 说明。
- 验证边界：Harmony 真机字形、Windows 23 语言人工截图抽查列为待运行/未验证，不声称通过。

## Execution Handoff

用户已明确要求“多子代理集群协调快速推进”，执行方式采用 **Subagent-driven**：每个 Task 由独立子代理实现，关键 Task（1/2/4/5/7/13）完成后由审查子代理复核，最后做整分支审查。
