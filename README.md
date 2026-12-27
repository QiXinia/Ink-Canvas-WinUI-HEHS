<div align="center">

<picture><source media="(prefers-color-scheme: dark)" srcset="./Images/Brand/InkCanvas.Dark.svg"><img src="./Images/Brand/InkCanvas.Light.svg" width="96" alt="Ink Canvas"/></picture>

# Ink Canvas WinUI HEHS

[![LICENSE](https://img.shields.io/badge/License-GPL--3.0-red.svg)](./LICENSE)

面向课堂的开源白板与批注工具。Windows 版使用 WinUI 3，鸿蒙与 Android 版提供手机和平板预览。

项目源自 Ink Canvas Artistry 和 Ink Canvas，现于本仓库独立维护。 [Ink Canvas Artistry](https://github.com/InkCanvas/Ink-Canvas-Artistry) · [Ink Canvas](https://github.com/WXRIW/Ink-Canvas)

[官网试写与三端演示](https://inkcanvas-hehs.pages.dev/) · [GitHub Pages 镜像](https://qixinia.github.io/Ink-Canvas-WinUI-HEHS/site/) · [下载最新版本](https://github.com/QiXinia/Ink-Canvas-WinUI-HEHS/releases/latest)

[x64 与 ARM64 安装说明](./docs/INSTALLATION.md) · [提交与贡献历史](https://github.com/QiXinia/Ink-Canvas-WinUI-HEHS/commits/feat/winui3-migration/)

</div>

## 项目介绍

把原来的 WPF / .NET Framework 4.7.2 应用整体迁移到 **WinUI 3（Windows App SDK）**，
界面按 Fluent 重做并完整适配触摸与动画，同时修掉了**笔锋闪烁**。

- **目标框架**：`net11.0-windows10.0.26100.0`，x64 与 ARM64，**非打包**部署（无需 MSIX、无需 VS UWP 工作负载）。
- **墨迹引擎重写**：WinUI 3 没有 `InkCanvas` / `System.Windows.Ink`，改用 Win2D 自绘可变宽度笔画。
- **图形识别自研**：以托管几何拟合替换 Tablet PC `InkAnalyzer`，因此不再被锁在 x86。
- **PPT / WPS**：COM `dynamic` 后期绑定，不再依赖 Office PIA。
- 构建与最小环境说明见 **[BUILDING.md](./BUILDING.md)**；架构与取舍见
  **[设计文档](./docs/superpowers/specs/2026-11-13-winui3-migration-design.md)**。

## 鸿蒙与 Android

[Android 工程](./android/README.md)使用 Kotlin 开发。平板沿用 Windows 的文件、翻页和书写分区。手机将速记、相机、文件和分享放在常用位置，横屏时为阅读和批注留出空间。[鸿蒙工程](./docs/HARMONY-PLUGIN-INTEROP.md)覆盖手机、平板和电脑，按窗口可用区域切换工具栏。

- [移动端功能与维护](./docs/MOBILE-PARITY.md)介绍两端的共用实现、平台差异和验证入口。
- [本地 Office 阅读器](./docs/OFFICE-ENGINE.md)支持 DOC、DOCX、PPT、PPTX、PPS、PPSX。可以翻页、查找文字、书写批注，另存为可继续编辑笔迹的 PDF。
- [跨端笔迹插件](./docs/INKCAST.md)支持在 Windows、鸿蒙和 Android 之间传递笔迹。可通过文件交换，或与 Windows 在局域网内扫码配对。手机和平板还可以在电脑单独授权后，翻动当前白板的已有页面。

## 多语言

Windows 版内置英语（美国），并提供 22 个独立语言包：英语（英国）、简体中文、繁体中文（香港/台湾）、西班牙语（西班牙/拉丁美洲）、法语、德语、俄语、葡萄牙语（巴西）、土耳其语、印地语、越南语、日语、意大利语、泰语、韩语、印度尼西亚语、阿拉伯语、丹麦语、瑞典语、荷兰语。在「设置 → 外观 → 界面语言」切换，重启生效。HarmonyOS 和 Android 随包提供同一组 23 种语言。

语言包是数据型插件，可单独删除；格式、导入与制作见 [docs/LANGUAGE-PACKS.md](docs/LANGUAGE-PACKS.md)。

## 笔锋闪烁是怎么修的

原实现在 `StrokeCollected`（**抬笔之后**）才计算笔锋，并整体替换 `StylusPoints`：
`InkStyle=0` 把末尾 10 点的压感从 0.5 斜坡降到 0.1，`InkStyle=1` 按速度重算**每一个点**。
于是抬笔瞬间笔尾（或整笔）宽度突变。另外手掌误触判定会把整个墨迹层 `Opacity` 压到 0.1 再拉回 1，
造成第二处明暗跳变。

本分支的做法：

1. **宽度逐点增量计算并落库**。`InkPoint.Width` 是存储值，渲染是存储数据的纯函数。
2. **笔锋只跟移动的笔尖走**。末尾 N 点的滚动窗口内收窄，笔尖移过即冻结为全宽；
   某点宽度随时间单调不减，所以视觉变化只发生在笔尖处，读起来是笔锋而不是跳变。
3. **速度笔锋改为因果**：只用已到达的点做后向差分，绝不引用未来点。
4. **抬笔不重算**，提交是「完成 + 入文档 + 记历史」的原子操作，只触发一次重绘。
5. **手掌判定不再改墨迹层透明度**，只影响输入路由。

判据被测试钉住：`TaperTests.LastLiveFrameEqualsCommittedGeometry`，
以及运行时 `--selftest` 里的 `widthsIdentical` / `outlineIdentical`。

## 模块划分

插件 SDK、内置模块生命周期、独立进程宿主和分包方式见 [模块与插件](docs/EXTENSIONS.md)。屏幕内容跟随已拆成可选模块，外部插件通过“设置 → 模块与插件”管理。

从「更多设置 → 无边画布」打开连续白板。可平移和缩放，插入图片、文本框、彩色便签和公式，使用书签跳转或按画板区域导出 PNG。`.icboard` 文稿会保留墨迹、对象和导航位置。

PDF 阅读与批注作为原生 WinUI 3 可选模块分发，支持原主工具栏批注、矢量墨迹保存、再次编辑、直接打开 PDF 和导入画板。安装、触摸交互及验证方法见 [PDF 模块](docs/PDF.md)。

解析几何模块支持函数、隐式方程、参数方程和极坐标，提供原生公式键盘、Windows 本地手写候选及画布实时预览。插入的图形保留公式，可整体选择、变换、克隆及再次编辑。用法见 [解析几何](docs/ANALYTIC-GEOMETRY.md)。

屏幕批注的滚动、缩放和页面记忆可在“设置 → 实验性设置”启用，默认关闭。适配 Word、PowerPoint 与 Edge，识别范围及验证方法见 [屏幕内容跟随说明](docs/SCREEN-TRACKING.md)。

```
src/InkCanvas.Core        纯域模型（无 UI 依赖）：墨迹、笔锋曲线、几何、撤销、设置、图形生成与识别
src/InkCanvas.Platform    Win32：分层透明覆盖层窗口、笔/触摸输入、手掌判定、热键、置顶、自启
src/InkCanvas.Ink         Win2D 渲染 + InkController（对外唯一墨迹入口）+ 双指手势
src/InkCanvas.Controls    WinUI 3 控件、主题 token、动画、触摸尺寸
src/InkCanvas.Features    画板分页 / PPT / 倒计时 / 抽奖 / 截图 / 回放 / 持久化
src/InkCanvas.App         应用头：窗口外壳、模式切换、依赖装配
tests/InkCanvas.Core.Tests  单元测试（含笔锋回归）
```

依赖单向：`App → Features → Controls → Ink → Platform → Core`。

## 为什么覆盖层不是 WinUI 3 窗口

**WinUI 3 的 XAML 窗口无法逐像素透明。** 实测五种手法（空 backdrop + 透明根、
`WS_EX_NOREDIRECTIONBITMAP` 在 XAML 初始化前/后、DWM blur-behind、两种 accent 政策）
输出与不透明对照组**逐像素一致**。

因此屏幕画笔的墨迹面用 **Win32 分层窗口 + Win2D 预乘 alpha**（实测背景保留率 97.65%、
半透明笔画正常），而**其余所有界面（工具栏、画板、设置、对话框）都是 WinUI 3 窗口**。

## 快速开始

开发主线与默认分支为 `feat/winui3-migration`。已有本地克隆可切换远端并保留工作树中的更改。

```powershell
git remote set-url origin git@github.com:QiXinia/Ink-Canvas-WinUI-HEHS.git
git fetch origin
```

由旧仓库发布的安装包使用旧更新地址。更新地址切换后的版本需要从新仓库手动下载安装一次。 [GitHub Releases](https://github.com/QiXinia/Ink-Canvas-WinUI-HEHS/releases)

主程序和可选扩展独立分发。安装主体后，可在「设置 → 模块与插件」按需获取 PDF、AI 助手、解析几何和无边画布等功能。 [安装与分包说明](docs/INSTALLATION.md)

鸿蒙交互实现提示与源码入口见[代码参考](docs/code-reference/ai-assisted-development.md)。

```powershell
.\build.ps1 build
.\build.ps1 test
.\build.ps1 run
```

## 文件与设置兼容性

选择、旋转、克隆与套索擦的操作说明和验证范围见 [SELECTION.md](./docs/SELECTION.md)。选择模式下从空白处拖动即可框选；顶部圆形控制柄负责旋转，Shift 按 15° 吸附；开启「克隆」后可从选区连续拖出副本；「套索擦」可圈选后整项删除对象，并一次撤销恢复。

- Windows 安装并启用旧版导入插件后，文稿库、打开对话框和启动参数支持读取 `.isf`、`.icstk`、`.icart`。旧文件按只读方式导入，续写后另存为 `.icink`。跨端交换建议使用单页 JSON 墨迹或含媒体的 ZIP 白板，扩展名均为 `.icink`。
- 设置文件 `Settings.json` **保持原 JSON 键名**，可直接沿用。
- 图形识别为自研拟合，判定边界与 `InkAnalyzer` 不完全一致。
- 上游 502 KB 单体设置 XAML 未逐像素复刻，改为按真实设置模型重建的分组设置页。

## 已验证范围与限制

主要功能缺口已在 3.1.0–3.3.0 持续补齐。3.4.0 修复窗口拖动与工具栏折叠状态，并补充白板双指手势、嵌入式视频与原版工具入口。鼠标模式用独立指针图标；颜色/图形菜单用独立窗口避免工具栏宿主裁切。

Windows x64 Release 已通过应用内自检，包括桌面透明合成和工具栏回退。历史性能测量见 [性能说明](./docs/PERFORMANCE.md) 与 [白板对照](./docs/board-porting-notes.md)。真实触控、压感笔与屏幕帧率仍需目标设备验证。

| 项 | 现状 |
|---|---|
| 特殊屏 / QuadIR / `touchMultiplier` / 笔尖-手指分档 | **已 1:1 移植，但未验证**。语义取自原 `MW_TouchEvents.cs`（四边红外取 `sqrt(w·h)`；特殊屏倍数为 0 时禁用橡皮），阈值手感需在真实红外屏上复核 |
| 手势枢轴选项、文件日志、主题判定、手指翻页 | **已 1:1 移植，但未验证** |
| 真实压感笔与触摸屏 | **未在硬件上验证**。开发机无数位板；已验证部分也是走真实输入管线的合成样本 |
| WPF 白板 | 已重建分页、三栏底栏、图片与视频对象、保存和打开。旧版笔尖、压力与部分媒体属性可能有差异 |
| PowerPoint 适配 | COM 服务、按页墨迹、导航与四个页码/箭头面板已接线；隐藏页/计时提示有确认对话框；**本轮未验证 WPS/Office 实机 COM 行为** |
| 旧版墨迹 | Windows 导入插件需单独启用。手动导入白板与放映时自动恢复按页批注是独立流程 |
| 设置页外观 | 按原字段重建响应式分组，非上游逐像素复刻 |

覆盖层性能：已提交层缓存 + 只回读活动笔画包围盒。实测**连续书写时每帧回读约 205 KB，
相当于整屏 8.29 MB 的 2.5%（约 40× 降低）**；整轮自检（含多次提交，每次提交需重建缓存）
平均为整屏逐帧方案的 10.4%。数据见 `docs/superpowers/evidence/runtime-selftest.json`。

## 许可与致谢

GPL-3.0，见 [LICENSE](./LICENSE)。原项目作者与贡献者保留全部署名；
`MW_SimulatePressure&InkToShape.cs` 中 WXRIW 的版权声明所述算法在本分支被重写，
其笔锋意图（末尾收细、速度影响粗细）被保留并以因果方式重新实现。Git 提交历史保留原作者及署名。 [贡献者](https://github.com/QiXinia/Ink-Canvas-WinUI-HEHS/graphs/contributors)
