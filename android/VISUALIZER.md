# Android 取景与视频展台

在白板打开「纸张扫描」，点「实时」可以查看纸边并对焦拍摄。照片会进入裁边、滤镜、透视校正、插入与导出流程。取景失败或不想启用相机时，可以从图库选图。普通扫描、配对拍照和物理实验相机独立于展台资源包。

## 安装展台

打开「设置 → 模块与插件 → 视频展台」，也可以从白板的「视频展台」进入安装页。安装有三个来源。

- 「安装离线资源包」使用主应用内附的配置。
- 「从文件安装」通过系统文件选择器读取 `.icplugin` 文件。[资源包下载](https://qixinia.github.io/Ink-Canvas-WinUI-HEHS/site/plugins/visualizer-1.2.1.icplugin)
- 「从项目网站下载并安装」先访问项目域名，未取得有效文件时尝试项目的 GitHub Pages 地址。取消操作后会保留原有配置。

安装完成后，点「打开」进入展台。切换镜头、补光、对焦和数字变焦取决于设备能力。点「拍照」对焦拍摄，或点「冻结」保留当前画面。可以旋转、镜像和批注，再点「插入白板」。发送给 Windows 需要通过跨端笔迹插件单独配对和确认。「移除资源包」保留已插入的白板对象。

## 权限和数据

- 主应用按需申请相机权限。安装、启用和更新资源包均不会发起相机授权或开始分享。相机硬件为可选功能。相机页面只接受白板主界面发出的内部请求，输出位置限定为主应用预先创建的单个空白 JPEG 临时文件。
- Android 和鸿蒙使用[同一份配置](../harmony/entry/src/main/resources/rawfile/plugins/visualizer-1.2.1.icplugin)，其中包含工具顺序、色板和线宽。应用根据[目录版本](../shared/plugins/catalog.json)、文件大小、SHA-256 和可识别的字段校验资源包。资源包不包含可执行代码。
- 纸边跟踪在本机分析降采样画面，只向界面提供四角坐标。设备不支持分析流时优先保留预览和拍照。暗光或纸张与桌面颜色接近时可手动调整裁边。

## 开发与验收

在仓库根目录运行 `pwsh -NoProfile -File tools/android-build.ps1 -Evidence -CheckInterop`。取景、展台、物理实验相机及其测试都编入 `:app`。安装调试版只需 `android/app/build/outputs/apk/debug/app-debug.apk`。

只验收安装和图片批注时，可用 Gradle 参数 `-PpresenterDeviceProbe :app:assemblePresenterDeviceProbe` 构建 `hehs.inkcanvas.qiqi.presenterprobe`。它有独立的数据目录，仅声明网络访问和网络状态权限。使用 `adb shell am start -n hehs.inkcanvas.qiqi.presenterprobe/hehs.inkcanvas.qiqi.MainActivity` 打开，测试后卸载该包。它不会注册桌面、文件打开或分享入口。

纸边跟踪测试与鸿蒙共用[固定样例](../shared/mobile/paper-tracking.json)。自动截图使用合成素材。验收真实相机时需另行核对镜头切换、闪光灯、横竖屏、离开页面后停止取景、对焦与照片方向。跨端展示还需在已配对的 Windows 端检查画面与停止共享。
