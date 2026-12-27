# Android 本地课件放映与批注

在文件选择器中打开 PPT、PPS、PPTX 或 PPSX，等首张幻灯片出现后选择「放映」。旧版文件先在设备内转换，再通过与鸿蒙相同的[阅读引擎](OFFICE-ENGINE.md)取页。进入放映、横竖屏切换和退出放映都沿用原有阅读会话，保留当前页、动画步骤、手写笔迹及撤销记录。

## 在手机和平板上操作

- 手机底栏保留退出、上一页、前进、批注和更多功能。点页码可跳转，页码下方显示当前动画进度。窗口窄于 294 dp 时，选择「更多功能」中的「总览」跳转。
- 窗口宽度达到 660 dp 后，当前页有媒体或备注时，底栏会直接显示相应按钮。手机也能通过「更多功能」访问这些功能。
- 前进会依次显示当前页的入场动画组，再进入下一页。最后一页仍可逐步显示内容。上一页直接回到前一页。转场期间页面与手写共用一个视图，旋转屏幕会立即结束过渡。
- 选择批注后可书写、擦除、撤销或重做。放映时按返回键先回到阅读器，再次关闭时会检查未保存的修改。

| 按键 | 用途 |
| --- | --- |
| F5、Shift + F5 | 从首页或当前页开始放映 |
| F11、Esc | 切换放映、退出当前放映或媒体窗口 |
| 空格、右方向键、Page Down、媒体下一首 | 下一组动画或下一页 |
| Shift + 空格、左方向键、Page Up、媒体上一首 | 上一页 |
| Home、End | 首页初始状态、末页最终状态 |
| Ctrl + G、Ctrl + F | 跳转、搜索 |
| F3、Shift + F3 | 下一处或上一处搜索结果 |
| Ctrl + Z、Ctrl + Y、Ctrl + Shift + Z | 撤销、重做、重做 |
| Ctrl + S | 课件另存批注 PDF。Word 无笔迹且批注状态已保存时另存 DOCX，其他情况另存批注 PDF |
| Ctrl + Shift + S | Word 始终另存 DOCX。课件另存批注 PDF |

Word 刚擦空手写时，批注状态仍有修改，Ctrl + S 会导出擦除后的 PDF。DOCX 保存正文，手写另存到 PDF。导出 PDF 会依次读取**所有页面的最终帧**，只有写入成功且当前笔迹与导出前一致时才清除批注的未保存标记。选页导入白板与整份 PDF 导出独立。Office 另存使用宿主的同文档判断，防止用户误选源文件。

## 嵌入音频与视频

打开「内嵌媒体」，选择当前页的音频或视频。可通过进度条定位，通过空格、媒体播放键或屏幕按钮暂停和继续。进入后台会取消等待中的媒体请求或暂停已有播放。回到应用后可手动继续。关闭媒体或解码失败时返回原页。

播放器接收[共享契约](../shared/courseware/contract.json)中 `media(page, choice)` 返回的本地数据。页面上的文件名仅作标签。宿主按原始索引读取用户选定的项目，分块解码、核对文件头，通过 Android `MediaDataSource` 提供随机读取。播放链路不加载网络地址，不把标签拼接成路径，也不执行文档脚本。

每页最多检查前 256 条媒体描述，单项解码后的媒体数据上限为 32 MiB。支持尝试播放 MP3、M4A、WAV、AAC、MP4、M4V、MOV 和 WebM，实际可播放范围仍取决于容器、编码和设备。外部链接媒体不在播放范围内。放映仅展示引擎可识别的分步入场组，推入、覆盖、擦除等转场采用位移淡入近似，其余特效可能简化为淡入或直接切页。PDF 保存静态页面及笔迹，不保留可播放媒体、动画或演讲备注，也不回写源 PPT。

## 本地验证

先准备项目 Android 构建缓存，在仓库根目录运行下列命令。

```powershell
node tools/gen-courseware-contract.mjs --check
pwsh -NoProfile -File tools/android-build.ps1 -UseProjectCache -Offline -Evidence -CheckInterop
```

- [PresentationTest](../android/app/src/test/java/hehs/inkcanvas/qiqi/features/PresentationTest.kt) 覆盖分步前进、转场参数、媒体筛选、分块边界、随机读取、异常和取消。
- [PresentationUiTest](../android/app/src/test/java/hehs/inkcanvas/qiqi/features/PresentationUiTest.kt) 使用 Robolectric 的 Android 35 环境、可重现的页面数据和模拟播放器。它会检查手机竖屏、横屏、平板、手写、转屏、键盘、退出、播放中断、进度和另存保护。界面样张位于 `artifacts/android-ui/slides-*.png`。同一目录下的 `reader-word-*-130.png` 展示了 320 × 620 dp 窄屏、1.3 倍字体下的 Word 翻页、段落分组和编辑。
- 实际课件解析和版式比对参见[共享引擎验证](OFFICE-ENGINE.md)。界面测试无法衡量真实文档解析率。仍需在真机上验证系统解码、音频焦点、屏幕边缘手势、投屏和不同厂商的手写笔。
