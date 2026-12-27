# Android 课堂工具

从白板的文件菜单或更多菜单进入「课堂工具」。平板把内容和控制区并排，方便投屏和手写笔操作。手机竖屏把主操作放在下方，横屏将控制区移到侧边。进入小窗后可继续在白板书写。

| 工具 | 使用方法 | 适用范围 |
| --- | --- | --- |
| 倒计时 | 点时间或编辑按钮设置时长，支持 30 秒、1 分钟、3 分钟、5 分钟预设。可暂停、复位、加减一分钟、循环、静音、全屏或收进白板小窗。 | 1 秒至 99 小时 59 分 59 秒。加减只影响正在计时或暂停的这一轮。 |
| 秒表 | 点击开始后按「计次」，查看每次与累计用时。键盘空格可开始或暂停。 | 每轮最多记录 512 次。计次列表在复位时清空。 |
| 随机点名 | 默认从 60 个数字中抽取。点名单按钮输入、粘贴或导入名单。设置中可打开「不重复抽取」或单次抽选。 | 数字池 1 至 200，单次最多抽 99 人。抽完后可重置本轮，历史保留最近 20 次。 |
| 计分板 | 点设置可改组数和组名，按加减键记分。可撤销改名、删减小组和清零操作。 | 2 至 8 组，每组分数从 −9999 到 9999，最多撤销 64 步。 |
| 聚光灯 | 拖动位置，双指或加减键调整大小。更多菜单可切换圆形和矩形、调整遮罩、保存或切换区域。键盘方向键移动，Page Up 和 Page Down 切换。 | 只覆盖应用内的白板。每次打开最多保存 24 个区域，退出聚光灯后清空。 |
| 计算器 | 支持四则、括号、一元正负号及后缀百分号。键盘可用 `*`、`/`、退格及回车。 | 表达式最长 128 个字符，括号至多 16 层。百分号表示该项除以 100，乘法需要显式运算符。 |

计时器小窗可拖动，点击后恢复大面板。正在计时时按返回会收进小窗。小窗跟随当前白板窗口，不申请跨应用悬浮权限。倒计时和秒表使用系统单调时钟，刷新延迟时补算经过的整轮。应用进入后台时不播放结束提示，进程结束后不会继续计时。

## 名单和结果

- 名单可使用 TXT、CSV 或 TSV。优先识别「姓名」「名字」「name」「student name」列，未找到时取首列。支持 UTF-8、带 BOM 的 UTF-16 和 GB18030。逗号和双引号可用标准 CSV 引号转义。每条记录占一行。
- 导入上限为 8 MiB、10,000 名、每名 128 个字符，编辑文本总长最多 131,072 个字符。读取失败保留原名单。替换规则每行一条，例如 `甲-->第一组`，按文件顺序整行匹配。
- 每次抽选按行号去重，同名的两行可分别抽中。打开本轮不重复后，重新保存相同名单会保留已抽记录。改变生效名单、数字池大小或抽选方式会重置本轮。单次抽选在显示结果 1.5 秒后自动关闭。
- 名单编辑器的保存只更新当前应用会话。工具不自动把名单写入白板、剪贴板或网络。只有按下插入白板按钮后，当前抽选结果、比分或算式才会作为可撤销的文本对象加入文稿，并随白板草稿和导出保存。

## 跨端维护

入口位于 [ClassroomTools.kt](../android/app/src/main/java/hehs/inkcanvas/qiqi/classroom/ClassroomTools.kt)。视图依赖项目的 `FeatureHost`、`InkUi`、`InkSheet` 和 `FeatureWindow`，模型可在普通 JVM 上独立测试。翻译和图标复用项目资源，结束提示音由 Android 构建任务直接从鸿蒙资源目录打包。

| 对照行为 | 共享样例 | 两端执行入口 |
| --- | --- | --- |
| 倒计时、名单解析、整行替换、抽选、结果分组 | [5 组跨端向量](../parity/vectors/) | [ClassroomParityTest.kt](../android/app/src/test/java/hehs/inkcanvas/qiqi/classroom/ClassroomParityTest.kt) 与 [run-vectors.mjs](../parity/run-vectors.mjs) |
| 算式校验、记分、清零、撤销 | [examples.json](../shared/classroom/examples.json) | 同一 Kotlin 测试与 [classroom.test.mjs](../parity/classroom.test.mjs) |

新增或修改行为时，先在同一份 JSON 文件中加入例子，再同步更新 Kotlin 模型及 ArkTS 模型。算式不可解析时预期值为 `null`，有效答案按绝对误差 `1e-9` 校验。计分步骤中的二元数组依次表示从 0 开始的组号和 ±1 分，`reset` 清零，`undo` 回退一步。

从仓库根目录运行下列命令。需要 JDK 17、Android SDK 35 和支持 TypeScript 转换的 Node.js。完整环境见 [Android 构建说明](../android/README.md)。

```powershell
.\android\gradlew.bat -p android :app:testDebugUnitTest --tests '*Classroom*' "-PandroidEvidenceDir=$PWD/artifacts/android-ui"
node --experimental-transform-types --experimental-loader ./parity/ts-resolve-loader.mjs parity/run-vectors.mjs --only countdown --only roster --only lottery --only lottery-draw --only lottery-roll
node --experimental-transform-types --experimental-loader ./parity/ts-resolve-loader.mjs --test parity/classroom.test.mjs
```

[ClassroomUiTest.kt](../android/app/src/test/java/hehs/inkcanvas/qiqi/classroom/ClassroomUiTest.kt) 通过 Robolectric API 35 的原生图形渲染检查触控、窗口缩放、阿拉伯语夜间大字号和白板操作。可在 `artifacts/android-ui/classroom-*.png` 查看截图。设备扬声器音量、厂商后台限制及实际多指手势仍需在 Android 真机上核验。
