# LiveScan 实时取景与视频展台

在安卓白板中打开「纸张扫描」，点「实时」进入相机。这个入口只在主包发现同签名的 LiveScan 后显示，已添加过页面时也可以从扫描菜单进入。首次使用时由插件请求相机权限。点快门对焦拍摄后，照片回到白板的裁边、滤镜、校正、插入与导出流程。取消、拒绝权限或预览失败都会回到扫描器，可自行选择系统相机或图库。

「更多功能 → 视频展台」打开独立取景窗口。点取景画面对焦，捏合或点缩放按钮调整大小。可切换前后镜头并在有补光灯的镜头上开启补光。点「拍照」对焦并保留照片，也可点「冻结」快速保留当前画面。冻结后可旋转、镜像、用红笔标注和撤销。点「恢复实时」继续取景，或点「插入白板」把当前图片作为可移动对象插入。无相机或权限不可用时，可重试或从图库导入。

Windows 接收静态画面时，先在 Windows 端打开媒体接收，从安卓展台的冻结画面选择「发送媒体」并核验配对。接收实时画面时，改用 Windows 的实时展台接收方式。已连接的实时展台会在冻结期间展示包含标注的画面，返回或退出前台则停止传送。

## 构建与安装

使用 JDK 17、Android SDK 35，从项目根目录执行以下 PowerShell 命令。两包需使用同一签名。主包与插件都支持 Android 8.0 及以上，插件没有独立桌面图标。

```powershell
.\android\gradlew.bat -p android :app:assembleDebug :livescan:assembleDebug
.\android\gradlew.bat -p android :app:testDebugUnitTest --tests '*LiveScanHostTest' :livescan:testDebugUnitTest :livescan:lintDebug
node --experimental-transform-types --loader ./parity/ts-resolve-loader.mjs --test parity/paper-camera.test.mjs parity/paper-tracking.test.mjs
adb install -r android/app/build/outputs/apk/debug/app-debug.apk
adb install -r android/livescan/build/outputs/apk/debug/livescan-debug.apk
```

发布构建需使用同一发行证书签署两包。不同机器的默认调试证书通常不同。安装或移除插件后，请重新打开扫描器或展台。

## 权限与处理范围

- 主应用 `hehs.inkcanvas.qiqi` 沿用系统拍照，不声明相机权限。[Android 系统拍照说明](https://developer.android.com/reference/android/provider/MediaStore#ACTION_IMAGE_CAPTURE)解释了拒绝已声明的相机权限对系统拍照的影响。
- 插件 `hehs.inkcanvas.qiqi.livescan` 仅声明相机权限，不能联网。主包固定插件组件并校验签名。插件先校验主包签名、调用组件、请求动作和一次性写入授权，再请求相机权限。唯一输出目标为主应用交换目录中的随机 UUID 临时 JPEG。取消时主包撤销授权并清理空文件，成功导入后删除临时照片。
- 取景使用 [Camera2 和 SurfaceView](https://developer.android.com/media/camera/camera2/camera-preview)。支持前后镜头切换、自动对焦、数字变焦和曝光补偿，具体取决于设备能力。预览最长边按比例适配，照片单独设置 [JPEG 方向](https://developer.android.com/reference/android/hardware/camera2/CaptureRequest#JPEG_ORIENTATION)。横屏工具靠边排列。
- 纸边跟踪器最多每秒读取 8 帧 YUV 亮度平面，长边降采样到 192 像素以内。只把四角坐标交给界面。缺少同宽高比的分析流或设备拒绝三路输出时，尝试保留预览和拍照。浅色桌面、暗光、纸张过小或铺满画面时可能不显示辅助线。最终裁切由主应用基于原图重新计算，可手动调整。

## 验收

Kotlin 测试和鸿蒙的 `PaperTracker.ts` 都读取 [共享纸边样例](../../shared/mobile/paper-tracking.json)。Robolectric 预览图使用合成四角坐标，黑色取景区不含真实相机画面。

真机仍需核对以下操作。

1. 主包独立安装时测试扫描器、画板拍照和配对拍照。安装同签名插件后，核对从扫描器主动打开「实时」或打开视频展台时才请求权限。
2. 分别测试允许、拒绝、取消、相机占用、切换应用和重新进入。检查返回后没有自动拍照，相机指示灯熄灭。
3. 用带有文字的纸张切换前后摄像头并旋转屏幕，核对预览纸边、照片文字方向和裁边。测试连续拍摄多页，校正并导出。
4. 在手机和平板上测试横竖屏、分屏与大字体，核对快门、关闭和辅助工具的位置。
5. 用合成相机图或经同意的示例文档冻结画面。分别检查旋转后标注、撤销、插入对象与已配对 Windows 收到的方向和画面。
