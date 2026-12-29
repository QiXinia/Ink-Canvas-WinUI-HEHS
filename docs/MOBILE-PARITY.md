# 手机、平板与 Windows 的功能和维护

[Android](../android/README.md) 使用 Kotlin 和原生 View。[鸿蒙](HARMONY-PLUGIN-INTEROP.md) 使用 ArkTS 与 ArkUI。平板把文件、翻页和持续书写放在同一个工作区，手机优先处理临时记一笔、拍照、打开文档、批注和分享。Windows 可以作为白板主机，手机和平板还可以当翻页器。

## 不同大小的窗口

工具栏按去除系统遮挡后的可用宽高布局，Android 使用 dp，鸿蒙使用 vp。折叠、分屏、旋转或插入键盘时，同一台设备可能切换布局。硬件能力另行判断。

| 可用范围 | 重点 | 使用方式 |
| --- | --- | --- |
| 手机竖屏、窄分屏 | 快速书写和采集 | 优先保留笔、橡皮、撤销及更多。空间允许时加入选择、拍照或当前文档操作。安卓顶部可直达文件、页码和分享。 |
| 宽度大于高度且高度小于 480 | 阅读和翻页 | 侧边排列工具，为页宽和批注留出空间。弹层可滚动，离开批注模式后可单指浏览。 |
| 宽度至少 650，高度至少 480 | 平板课堂书写 | 展开文件、页面和图层操作。PDF 支持连续单页及双页，常用笔和颜色减少打开面板的次数。 |
| 宽度至少 1100，高度至少 600 | 大屏、桌面式窗口 | 共享工具尺寸从 48 增至 58。键盘、触控和手写笔走各自平台的输入事件。 |

布局尺寸和边界样例只维护在 [layout.json](../shared/mobile/layout.json)。运行 `node tools/gen-mobile-layout.mjs` 生成安卓的 [MobileSizing.kt](../android/app/src/main/java/hehs/inkcanvas/qiqi/MobileSizing.kt) 和鸿蒙的 [MobileSizing.ts](../harmony/controls/src/main/ets/MobileSizing.ts)。两端分别决定工具次序，修改后检查 320 宽、手机横屏、649/650 宽分界、平板双页、软键盘遮挡和旋转。

## 能力对照

| 功能 | 两端共同路径 | 平台差异和限制 |
| --- | --- | --- |
| 白板、侧板和文稿库 | 笔迹、图层、图像、可缩放画布、侧板、历史检查点和本地副本。用 ICINK 保存原稿，或用带伴随资源的 UInk 和 [ENB 副本](../shared/mobile/enb-slides.md)交换。 | [安卓白板](../android/BOARD.md) 和 [鸿蒙文件互通](HARMONY-PLUGIN-INTEROP.md#互通范围) 列出各对象、历史和旧格式的适用范围。Windows 旧版 ISF 需要桌面转换。 |
| 停笔成形 | 白板用钢笔画线、圆、椭圆、三角形、矩形或平行四边形，笔尖停留后继续拖动微调，抬笔确认。撤销可找回手写原迹。 | 两端使用[同一批几何样本](../shared/mobile/held-shapes.json)校验识别结果。立方体需要完整的十二条棱，坐标轴需要两条接近垂直且在内部交叉的线。 |
| 白板橡皮 | 可在面积、整笔和套索之间切换。切回钢笔再选橡皮，或重新打开白板，仍会保留已选的方式。 | 套索擦除只在白板生效。面积擦的速度调节使用[相同的运动样本](../shared/mobile/eraser-speed.json)。PDF 批注和临时笔尾擦除保留独立的行为。 |
| 选区 | 套索和矩形选择后可移动、旋转、镜像、缩放，或将选中对象另存为透明 PNG。 | 导出只包含所选对象，不会把选区内其他笔迹和锁定底图一起截入。系统选择文件期间更换页面或重新选择对象后，需从当前选区重新发起导出。 |
| 随写美化 | [Smart Script](../shared/mobile/smart-script.md) 支持五种风格、四档强度、汉字结构、基线、选区间距与当前层整理。设置可对照原笔迹和各风格的效果。 | 在设备本地处理，预览使用相同的中英文样本。各端独立处理触摸、压感、撤销和后台任务。 |
| Word、PowerPoint | 本地打开 DOC、DOCX、PPT、PPTX、PPS、PPSX，查看与查找文字，在当前页书写，另存带可编辑笔迹的 PDF。 | 两端使用相同的页面引擎。鸿蒙可优先走系统能力并有原生正文读取路径。嵌入对象、动画、媒体和外部放映各有适用条件，见[阅读引擎](OFFICE-ENGINE.md)和[安卓放映](ANDROID-PRESENTATION.md)。 |
| PDF | 支持单页、连续单页、连续双页、缩略图、页面整理、书写和图层批注。200 MiB 和 2,000 页样本支持离线阅读和批注另存。 | 大文件与加密 PDF 的增量另存仅追加可编辑的固定线宽墨迹，保留原页序、既有表单和第三方批注。加密副本保留原加密和权限。鸿蒙和 Android 的页面结构另存上限仍为 48 MiB。 |
| [PDF 导入画板](PDF.md#pdf-导入画板) | 底图保留预览，合格页面附带独立单页 PDF，放大时重绘视口。原稿另存 ICINK 后可跨设备重开。 | 扫描图像受原始分辨率限制。无法安全提取源页或容量不足时保留预览并提示涉及的页数。页面导入与阅读器里的 PDF 批注另存分别处理。 |
| 断点恢复 | 按文稿标识和原件校验重新定位未另存的笔迹，Word 另校验批注页图像。 | 本地恢复文件各自管理。需要保留跨端批注位置时，分享带固定页面底图的 PDF 副本。详见[恢复与防错页](MOBILE-INK-RECOVERY.md)。 |
| 拍照和扫描 | 可导入照片、校正透视、增强纸面并插入白板，纸边跟踪采用[同一批样例](../shared/mobile/paper-tracking.json)。 | 安卓取景与扫描已[合入主应用](../android/VISUALIZER.md)，鸿蒙通过系统相机能力判断可用性。普通拍摄和图库导入保留。 |
| 视频展台 | 在主应用的插件目录安装配置包，拍摄或从图库取图，定格后批注并插入白板。 | 离线配置、文件安装和官网下载沿用同一版本校验。相机权限按需申请，发送至电脑还需要单独配对。安卓见[安装展台](../android/VISUALIZER.md#安装展台)。 |
| 跨应用批注 | 安卓开启后可在悬浮工具栏切换触控和书写，退出会移除窗口。 | 安卓需要单独允许显示在其他应用上层。鸿蒙平板的自由多窗工具栏由系统管理，显示条件见[鸿蒙窗口说明](HARMONY-PLUGIN-INTEROP.md)。 |
| 课堂和数学 | 倒计时、点名、课堂练习、计算、交互几何和函数绘图。 | [课堂工具](ANDROID-CLASSROOM.md)和[几何文件](../android/GEOMETRY.md)说明了安卓交互。GGB 支持的对象以两端实际识别范围为准。 |
| 助教与云同步 | 本地处理文档后，由用户选择要交给助教的内容。可使用自托管服务同步文稿副本。 | 网络操作需要可用服务和相应凭据。阅读、书写和本地导出不依赖账号。[安卓同步](ANDROID-CLOUD.md)与鸿蒙各自处理登录和文件选择。 |
| 跨端操作 | [InkCast](INKCAST.md) 可离线交换笔迹模板。手机和平板可与 Windows 在私有网络内配对，分别授权笔迹、当前白板翻页、文件展示或实时展台。照片可在 Windows 定格批注后插入白板，PDF 可按页导入。 | 每次配对只有一个用途。两端均从应用内安装展台资源包。翻页只发送步长，返回页码、总页数和忙碌状态。手机没有桌面全局按键、任意脚本或跨应用控制入口。 |
| 物理实验 | 用[物理实验室](../shared/physics/README.md)打开本地实验、记录数据、插入白板和双击回编。选中的曲线可通过同传或云协作展示。 | 蓝牙环境测量需手动选择已配对设备。实际输入取决于设备和权限。每条本地曲线最多 65,536 点，演示最多 256 点。外部实验采用受限的本地子集。 |
| 插件与远程连接 | 按[三端插件目录](../shared/plugins/README.md)校验能力和依赖。EasyTier 扩展依赖同传，在已有专网内选择对端。 | 桌面核对本机的 EasyTier 工具、对端和路由，移动系统需已建立可用的 VPN。远程连接仍需按用途配对和确认。 |

系统级的桌面悬浮批注、跟随其他窗口、外部放映软件联动和桌面 MCP 需相应的窗口或系统能力。手机和平板的应用内书写与放映使用本机工作区。这些差异保留在平台层。

## 用手机或平板核对停笔成形

1. 打开白板，在「设置」的「画布与识别」里启用墨迹识别。默认停笔等待 450 毫秒，可从 300 到 1,500 毫秒按 50 毫秒调节。需要时单独开启方向对齐，容差可选 1° 到 12°。
2. 用钢笔画一条长斜线。在末端停住，看到线条变直后继续向下拖动。起点应固定，末端跟随笔尖。抬笔后按一次撤销，应看到原来的斜线和笔宽变化。重做后应与最后的预览一致。
3. 另画两条同色的交叉线，在第二条末端停笔，检查坐标轴。再把两条线改为仅在一端接触，检查未误判成轴。最后检查换页和双指缩放不会提交遗留预览。
4. 手机竖屏、短横屏和平板分别检查左上角返回、系统返回和设置搜索。安卓的悬浮批注需要独立的系统权限，白板测试不需要授权。

## 怎样同步维护

1. 要改变两端都会读写的内容，先扩充仓库里的样例，并说明遇到缺失字段、旧版文件和不支持对象时怎样处理。保留原件，加入打开、修改、另存、回读的双向检查。白板互操作样例见 [BOARD.md](../android/BOARD.md)。
2. 统一不依赖窗口和硬件的规则。[PDF 阅读](../shared/mobile/pdf-reading.json)、[纸面跟踪](../shared/mobile/paper-tracking.json)、[几何命令](../shared/geometry/ggb-cases.js)、[课堂示例](../shared/classroom/examples.json)和[助教供应商](../shared/assistant/providers.json)各有共用数据。平台分别处理权限、系统选择器、手写笔事件、进程生命周期、凭据和无障碍操作。
3. Office 只维护[一份引擎](../harmony/entry/src/main/resources/rawfile/courseware)和[一份契约](../shared/courseware/contract.json)。增加脚本时同步登记资源路径、MIME 和入口加载顺序。修改桥接方法或上限后，运行 `node tools/gen-courseware-contract.mjs`。两端都将 `https://courseware.inkcanvas.invalid/` 映射到包内资源。检查离线模式、禁止意外外联和工作线程加载，防止只在桌面浏览器可用。
4. 由[安卓 OfficeBridge、OfficeSession 和 OfficeReader](../android/app/src/main/java/hehs/inkcanvas/qiqi/features)及[鸿蒙 OfficePageSource](../harmony/entry/src/main/ets/pages/OfficePageSource.ets)处理宿主差异。改动后分别测试取消选择、打开失败保留当前文稿、快速切换、切后台、翻页、缩放、书写、另存及重新打开。涉及字体与分页时，检查批注是否仍对准原段落。
5. 用项目语言包添加按钮名称、读屏提示和失败原因，运行 `node tools/gen-i18n.mjs`。同一术语在不同设备保持一致。新增功能需同时检查小屏入口，确认隐藏到更多菜单后仍能访问。

## 验证入口

在仓库根目录下使用 PowerShell。下列命令按涉及的模块分别运行。安卓离线构建需要先按[工程说明](../android/README.md)准备本机缓存。向量测试需先按 [parity](../parity) 的工程说明生成输入。

```powershell
pwsh -NoProfile -File android/check-board-interop.ps1
node tools/gen-mobile-layout.mjs --check
node tools/gen-courseware-contract.mjs --check
node tools/gen-i18n.mjs --check
node tools/parity-check.mjs --final
node --no-warnings --experimental-transform-types --experimental-loader ./parity/ts-resolve-loader.mjs --test parity/*.test.mjs
node --no-warnings --experimental-transform-types --experimental-loader ./parity/ts-resolve-loader.mjs parity/run-vectors.mjs
pwsh -NoProfile -File tools/check-inkcast-interop.ps1
pwsh -NoProfile -File tools/android-build.ps1 -UseProjectCache -Offline -Evidence -CheckInterop
```

完成[鸿蒙构建](HARMONY-PLUGIN-INTEROP.md#云真机与构建验证)和安卓构建后，执行 `python.exe -B tools/check-mobile-packages.py`，逐项核对包内 Office、PDF 渲染资源以及语言与图标文件。结果记录分别列出纯逻辑测试、宿主与浏览器联调、[安卓设备](ANDROID-DEVICE.md)和[鸿蒙云真机](HARMONY-PLUGIN-INTEROP.md#云真机与构建验证)。Office 用[文档级和逐页指标](OFFICE-ENGINE.md)区分正文、页数、布局与批注回读。修改以后复测过的样本应当列为回归集。

## 本地验收记录

2026-12-29 对照 Windows 核对了 20 组停笔样本，覆盖闭合图形、回钩、重复描线、坐标轴和立方体。安卓使用 Android 10 和 15 的本地交互测试检查预览、取消、撤销和回读。鸿蒙使用同一构建的 ArkUI 预览检查手机停笔、拖动、抬笔、撤销和重做。两者的真实硬件测试需另记设备和操作。

同日核对安卓主包和鸿蒙签名包，各包含 32 项 Office 资源、210 项 PDF 资源、8 项物理实验资源和一份展台配置包。界面语言共 23 种。

2026-12-27 验证了 Android 0.1.0 的 Kotlin 主包和同签名的 LiveScan，分别通过 257 项和 9 项测试。鸿蒙 3.5.0（3050019）生成了云调试签名包和发布签名包。安卓主包和两份 HAP 都核对了包内 32 个 Office 引擎资源、11 份许可与来源文件、图标字体和各自的语言资源。

Windows、鸿蒙和安卓已验证对白板文稿、笔迹、PDF 批注和公式对象的往返编辑。维护检查已登记正文返回、公式布局和生成的公式符号表，并通过全部 129 个源文件锚点检查。InkCast 的三端本机回环验证覆盖配对确认、翻页授权、边界页、断开会话与笔迹往返。用引擎 `90f2cf67` 联调两端宿主与桌面 Edge 时，146 份课件的 194 页尺寸和导出 JPEG 逐页一致。设备型号、系统版本及当前复测范围见 [Android 10 云机主应用验收](ANDROID-DEVICE.md#android-10-云机主应用验收)与[鸿蒙云真机记录](HARMONY-PLUGIN-INTEROP.md#云真机与构建验证)。
