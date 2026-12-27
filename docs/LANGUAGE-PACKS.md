# 语言包（Language Packs）

Ink Canvas 的界面语言来自以下两处：

- **内置英语**（`en-US`）：编译进 Windows 主程序，删除所有语言包后仍可运行。
- **语言包**：数据型插件，放在应用目录或用户目录的 `LanguagePacks/` 下；Windows 随安装包分发 22 个语言包，可单独删除。

HarmonyOS 在代码中内置 `en-US`、`en-GB`、`zh-Hans`、`zh-Hant-HK`、`zh-Hant-TW`。构建 HAP 时再从仓库同步 18 种语言的 JSON。Android APK 从同一份翻译源打包 23 种语言。两个移动端都可以离线使用这些翻译，Windows 的外部导入流程只用于 Windows。构建后运行 `python.exe -B tools/check-mobile-packages.py`，逐个核对实际安装包中的语言文件。

## 目录结构

```text
LanguagePacks/
  inkcanvas.lang.zh-hans/
    langpack.json
    strings.json
  inkcanvas.lang.ja-jp/
    langpack.json
    strings.json
```

应用目录：`<InkCanvas.exe 所在目录>/LanguagePacks/`
用户目录：`%AppData%/InkCanvas/LanguagePacks/`
同名语言以用户目录、版本较高者优先。

## langpack.json

```json
{
  "Id": "inkcanvas.lang.zh-hans",
  "Name": "简体中文",
  "Locale": "zh-Hans",
  "Version": "1.0.0",
  "ApiVersion": 1,
  "Strings": "strings.json"
}
```

| 字段 | 规则 |
| --- | --- |
| `Id` | 小写点分标识，`^[a-z0-9][a-z0-9.-]{2,63}$` |
| `Name` | 语言本地名称，≤100 字符 |
| `Locale` | 必须是支持的语言标签（见下表） |
| `Version` | `System.Version` 可解析 |
| `ApiVersion` | 当前固定 `1` |
| `Strings` | 包内相对路径，必须以 `.json` 结尾，不得逃逸包目录 |

## strings.json

扁平对象，键与 `en-US` 完全一致：

```json
{
  "settings.appearance.language.title": "界面语言",
  "floatingBar.hide.tooltip": "隐藏控制"
}
```

校验规则：

- 键集合必须与内置 `en-US` 完全一致（缺键、多键都会拒绝导入）。
- 占位符使用非负十进制索引，例如 `{0}`、`{10}`；运行时只替换已提供的参数索引，越界占位符保留原样。同一键的占位符集合必须与 `en-US` 一致。
- 单文件总解压大小 ≤4 MiB。
- 只接受 JSON；拒绝符号链接、路径逃逸、绝对路径。

## 支持的语言

`en-US`（内置）、`en-GB`、`zh-Hans`、`es-ES`、`es-419`、`fr-FR`、`de-DE`、`ru-RU`、`pt-BR`、`tr-TR`、`hi-IN`、`vi-VN`、`ja-JP`、`it-IT`、`th-TH`、`ko-KR`、`id-ID`、`ar`、`zh-Hant-HK`、`zh-Hant-TW`、`da-DK`、`sv-SE`、`nl-NL`。

## 制作语言包

1. 复制 `parity/i18n/catalog/en-US/` 下的 12 个 JSON 文件到 `parity/i18n/catalog/<tag>/`。
2. 翻译值，保留键与占位符。
3. 运行：

```bash
node tools/gen-i18n.mjs --allow-missing
node tools/check-i18n-quality.mjs
```

生成器会把每个非 `en-US` 语言输出为 `language-packs/inkcanvas.lang.<tag 小写>/`，并生成 C#/ArkTS 内置表与 `parity/i18n/generated-manifest.json`。

## 安装与卸载

- 设置 → 外观 → 界面语言 → “导入语言包…”，选择 `.iclang` 或 `.zip` 包，或直接把解压后的目录放进 `LanguagePacks/`。
- “打开语言包文件夹”打开用户目录。
- 删除语言包目录后重启；若当前语言被删除，应用回退到 `en-US` 并把设置改回 `en-US`。
- 切换语言后需要重启 Ink Canvas 生效。

## 翻译质量

翻译由生成器校验键集与占位符；`tools/check-i18n-quality.mjs` 额外检查空值、空白差异、非 CJK 语言中的 CJK 残留、以及与英文完全相同的比例。发布前建议由母语者审校，尤其是法律文本、几何/统计术语与按钮长度。
