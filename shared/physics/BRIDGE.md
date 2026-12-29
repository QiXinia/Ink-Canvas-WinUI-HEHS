# 移动物理实验插件的宿主接口

两个宿主共用 `harmony/entry/src/main/resources/rawfile/physics/{index.html,lab.css,lab.js,signals.js,analysis.js,plots.js,format.js,experiment.js}`。示例和文件兼容范围见[物理实验室](README.md)。安卓在 syncInkAssets 中复制整个目录到 assets/physics。页面加载自专用的本地地址或受限的资源拦截器，禁止其他导航、外链、网络访问和任意脚本。由宿主承接权限、采样、文件、白板与跨端会话。页面在可用安全区域铺满并自带顶栏和返回，避免嵌套标题栏。入口用 `app.presentation.labTitle`。手机优先，平板左右两栏，大屏中图表优先。

## 消息

网页调用 `window.InkLabHost.postMessage(JSON.stringify(event))`。宿主调用 `window.InkLab.receive(event)`，event 是原生 JSON 对象，嵌入脚本时按平台 JSON 序列化并进行安全转义，不能直接拼接用户文本。第一帧 ready 后发送 configure。每种事件以 type 判别。宿主在进入后台/关闭时立刻停止采集、声音、蓝牙、网络和投屏。

| 网页发出 | 宿主操作 |
| --- | --- |
| `{"type":"ready"}` | 回复 configure |
| `{"type":"start","run":1,"sources":["acceleration","gyro"],"rate":50}` | 点击开始后才请求权限并启动，run 是本次数字 ID，按源分别交付批量 samples。1–200 Hz，audio 可为 8000–48000 Hz |
| `{"type":"stop","run":1}` | 停止这个 run 的传感器和音频。切换实验及退后台也必须停 |
| `{"type":"tone","run":1,"frequency":440,"duration":0.25,"amplitude":0.1,"endFrequency":440}` | 音频实验测量用限幅正弦信号，20–16000 Hz，最长 8 秒，默认低音量，可显式停止。与采集共用 run |
| `{"type":"insert","png":"...","frame":{...},"dataset":{...}}` | 预览图标准 Base64 PNG 不带前缀，不超过 2 MiB，frame 同演示协议。将带科学坐标和色标的图表作为可选、可移动、可撤销对象插到当前白板，随图保存本地 dataset 和预览 frame，双击回编。成功切回原白板。插件不能指定文件路径 |
| `{"type":"export","name":"data.csv","content":"..."}` | 仅 csv、json、phyphox 文本或 `{"type":"export","name":"data.xlsx","base64":"..."}` 及 zip；系统另存。限制 8 MiB，清理文件名 |
| `{"type":"import"}` | 通过系统文件选择器打开本地 .phyphox/.json/.csv/.xml，UTF-8 文字最大 4 MiB。回复 file |
| `{"type":"share","enabled":true,"target":"cloud","frame":{...}}` | 用户选择已登录的云账号（cloud）或配对 InkCast（lab）。只发送图表窗口，返回 sharing 或 error，不允许同意一种后切换用途。关闭为 enabled:false |
| `{"type":"frame","frame":{...}}` | 正在分享期间最多每秒约 3 次，用 [演示协议](../presentation/README.md) 限流、丢弃旧帧。时间戳和序号不可倒退。演示暂停时保留最后一帧 |
| `{"type":"close"}` | 返回原工作区，先释放会话。系统返回应先执行 `window.InkLab.back()`，页面会收起面板、暂停进行中的采集或请求 close |
| `{"type":"external","action":"connect"}` | 由宿主选择用户明确指定的可信局域网 phyphox 远程实验地址，读取 /config 和 /get，转换成 frame，按 run 推送样本。无能力时在 configure 隐藏 |

| 宿主发出 | 说明 |
| --- | --- |
| `{"type":"configure","locale":"zh-Hans","dark":false,"sources":["acceleration","gyro"],"features":["insert","export","import","tone","lab","cloud"],"frame":null}` | 列真实可请求的硬件/功能。重新打开已插入图表时传 frame 和可选 dataset，优先恢复 dataset。不要把测试演示当作硬件 |
| `{"type":"samples","run":1,"source":"acceleration","rows":[[0.02,1,2,9.81],[0.04,1.1,2.1,9.8]]}` | 首列为同一 run 起点后的单调**秒**，后为数值，最多 512 行，批次间保留时间，20–50 ms 一批 |
| `{"type":"audio","run":1,"t":0,"rate":16000,"samples":[0,0.1,-0.1]}` | PCM 单声道浮点，范围 -1 到 1，首个样本时刻 t，至多 4096 个样本 |
| `{"type":"file","name":"sample.phyphox","content":"..."}` | 文件响应。XML 只作为不可信数据解析 |
| `{"type":"error","run":1,"message":"…"}` | 人类可读原因，run 可选。采集失败要停，禁止伪造数据。分享未能开始另发 sharing:false |
| `{"type":"sharing","enabled":true}` | 成功连接，断线或停止时为 false |
| `{"type":"pause"}` | 退后台/系统中断，宿主也停止传感器 |
| `{"type":"frame","frame":{...}}` | 外部实验/历史回读 |

## 本地回编与演示

`dataset` 只允许用于本地 insert 和 configure，字段与 frame 一致。保存用户当前可见的时间区间、曲线和校零后的数值，不带颜色、隐藏序列、原始传感器流或账号。保留双精度，每条曲线 1–65,536 个采样点，整个 JSON 按 UTF-8 限制 4 MiB。超过限额时提示用户缩小范围或隐藏部分曲线。旧文件仅有 frame 时仍能打开。图片直接用可见数据绘制。

`frame` 用于旧文件预览和同传、云协作演示。按区间保留局部极值、首点和末点，每条曲线最多 256 点，总计至多 6 条，UTF-8 限制 64 KiB。**禁止**向分享通道附加 dataset。

## 白板内的可编辑图表

图表写入 `inkcanvas-board` 的 `Pages[].Images[]`，沿用白板图片存储和变换。图片类型为 `image/png`，标识可用 `lab-` 加随机 UUID。识别图表只依据图片的可选字符串字段 `Metadata`，复制时图片标识允许改变。未安装实验插件的客户端仍应显示 PNG，保存时原样保留元数据。

| 前缀 | 紧随前缀的 JSON | 读取方式 |
| --- | --- | --- |
| `inkcanvas.physics.v1:` | 单个 `frame` 对象 | 还原精简帧 |
| `inkcanvas.physics.v2:` | 仅含 `frame`、`dataset` 两个字段的对象 | 校验两者后优先还原完整数据 |

`v1`、`v2` 是元数据容器版本。两种数值对象均使用[实验帧](../presentation/v1.json)的字段和版本 `v=1`。每条曲线必须与横轴等长，长度和字节数按上面的传输与本地限制分别校验。解码失败、字段越界或前缀未知时保留原图，不执行图表回编，不启动采集或通信。图表编辑仅替换原图及元数据，保留页面位置、尺寸和图层，撤销时一起恢复。

[跨端用例](chart-fixtures.json)中 `samples` 为期望读回的点数，0 表示拒绝回编。数值和 Unicode 文本按解析后的值比较。跨端存档还需遵守各端的整个白板大小预算。

## 传感器列约定

- `acceleration` 带 g、`linear` 去 g、`gravity` 重力，均为 x,y,z m/s²。设备坐标统一 x 向右，y 向上，z 朝观察者。
- `gyro` 为 x,y,z rad/s，`magnetic` x,y,z µT，`rotation` 四元数 x,y,z,w，`orientation` 方位、俯仰、滚转（°）。
- `light` lx，`proximity` cm，`pressure` hPa，`temperature` °C，`humidity` %，`steps` 累计步数。
- `location` 纬度、经度、高度 m、速度 m/s、精度 m。仅在用户发起定位实验后申请前台权限。
- `camera` 为单源采集，行格式是 `[t,luma,red,green,blue,hue,saturation,value]`。时间用秒，色相取 [0,360) 度，其他列在 [0,1]。从取景中心宽、高各 20% 的区域抽取至多 256 个像素。色相取环形平均，亮度按红、绿、蓝的均值加权，相应系数为 0.2126、0.7152、0.0722。
- `audio` 使用专用事件。`bluetooth` 仅接收用户选择的环境测量。`depth` 使用米。硬件不支持时可以导入有效数据，不启动不可用来源。
- 输出 PNG 由页面渲染。移动应用负责在后台停用采集和按权限分享。实验数据传输只含用户选中的可见曲线，默认不自动连接。

### 蓝牙环境传感器

宿主仅在可以向用户请求使用蓝牙时将 `bluetooth` 列在 `configure.sources`。一次只读一个已配对设备的一项环境测量，固定 1 Hz。

```json
{"type":"start","run":2,"sources":["bluetooth"],"rate":1,"bleMetric":"temperature"}
{"type":"samples","run":2,"source":"bluetooth","bleMetric":"temperature","rows":[[0.08,22.5],[1.09,22.49]]}
{"type":"stopped","source":"bluetooth","run":2}
```

- 仅点「开始」或「继续」时允许弹出原生授权及已配对设备选择器。选择前不连接，不主动扫描、配对、自动重连、写配置或订阅通知。每次都重新选择，名称和设备标识只留在宿主中。实验定义不参与选择。
- 源、速率、正整数 run 和测量项目必须匹配。每行仅有相对秒和一个物理量。页面拒收过期 run、错误项目、非单调时间或每批超过 512 行的数据。拒绝授权、取消、超时、断线、暂停和离开实验时释放请求、定时器和 GATT 连接，晚到的回调不能复活会话。
- 宿主只读环境感知服务 `0x181A` 下的指定特征。下表按[蓝牙分配编号](https://www.bluetooth.com/specifications/assigned-numbers/)和 [GATT 规范补充](https://www.bluetooth.com/specifications/gss/)换算，字节序均为小端。长度不符的值整条丢弃。跨端解码用例见 [ble-environment.json](ble-environment.json)，`null` 表示丢弃。

| bleMetric | 特征 | 整数格式 | 发送至页面的值 |
| --- | --- | --- | --- |
| `temperature` | `0x2A6E` | int16 | 除以 100 得 °C，范围 −273.15 至 327.67，舍弃未知值 `0x8000` |
| `humidity` | `0x2A6F` | uint16 | 除以 100 得 %，范围 0 至 100，舍弃未知值 `0xFFFF` |
| `pressure` | `0x2A6D` | uint32 | 除以 1000 得 hPa，本项目额外舍弃全 1 读数 |

[phyphox 蓝牙输入](https://phyphox.org/docs/file-format/bluetooth-low-energy/)只接收单一 `input/bluetooth`。要求 `mode="poll"`、`rate="1"` 和完整 128 位环境感知服务 UUID。一个 `output` 声明同一项特征的完整 UUID 和对应转换（`int16LittleEndian`、`uInt16LittleEndian` 或 `uInt32LittleEndian`），可再带一个同特征的 `extra="time"` 输出。页面在本地恢复整数后交给分析模块，避免定义中的缩放重复生效。不能指定地址、正则、写入、额外服务或连接参数。实验导入、回放、白板回编和接收图表均不得启动采集。

### 可选的测量详情

`samples.details` 是可选对象数组，与 `rows` 逐行对应。它不会增加基础行的列数。整批缺失、长度不一致或单项格式错误时，页面仍使用有效的基础行。没有读数的字段留空，不用 0 填补。导入文件不能自行请求定位、改变传感器校准模式或启动分享。

| 来源 | 可选字段 | 含义 |
| --- | --- | --- |
| `magnetic` | `accuracy` | 系统校准状态。-1 为不可靠，0 为原始未校准信号，1、2、3 分别为低、中、高 |
| `location` | `z`、`zwgs84` | 单位为米。前者是平均海平面以上高度，后者是 WGS84 椭球高度。仅提供已知基准的读数，基础行的设备高度不自动代替任何一个 |
| `location` | `dir`、`zAccuracy` | 正北为 0°，顺时针增加。垂直定位精度以米为单位 |
| `location` | `satellites`、`status` | 参与本次定位的卫星数。状态为 -1 不可用、0 搜索中或 1 有效定位 |
| `camera` | `iso`、`shutterSpeed`、`aperture` | 该次测量的 ISO、快门时间（秒）与光圈值。无法读取的项省略 |
| `camera` | `redLinearMean`、`greenLinearMean`、`blueLinearMean` | 按像素解码 sRGB 后的各通道均值，范围 [0,1] |

### 相机测量

宿主仅在能提供测量时声明 `camera`，用户点击开始后再在原生界面确认。保持一个取景租约，不保存图片，每秒最多 10 个样本。只传数值，禁止向 WebView 暴露相机帧或临时文件。宿主停止或取消时发 `{"type":"stopped","source":"camera","run":1}`。页面仅接受当前 run 的消息。授权弹窗可能短暂遮挡 WebView，切入后台、离开实验或失去相机使用权时，原生层必须同时撤销等待授权的请求和活动会话。

按 [phyphox 输入格式](https://phyphox.org/docs/file-format/input/)将线性均值乘以 `100 × aperture² / (60 × iso × shutterSpeed)` 计算曝光归一值。缺任一曝光项时相应通道留空。非线性相对亮度（Luma）可独立绘制，二者都不能当作以勒克斯为单位的照度。只有用户选择的可见曲线进入插入与演示消息。

### 前台原生测量窗口

Android 宿主在 `configure.features` 声明 `nativeOpticalActivity` 后，新开始的 `camera` 或 `spectroscopy` 采集才可在前台原生窗口遮住 WebView 时继续收取数值。宿主负责确认、采集超时和失焦释放。通知 `stopped` 时要带正确的 `source` 和 `run`。中途新增该能力不能延长已有采集，撤回该能力会结束使用它的会话。其他数据源仍按页面可见性停止。切入原生窗口即停止图表演示，重新开始采集也需重新确认演示。显式暂停与页面退出始终终止采集。

### 相机光谱

`spectroscopy` 与 `camera` 共享相机使用权，不能同时采样。用户在原生界面确认后，宿主每秒最多传入 5 组中心横带的列均值。只接收本次光谱采集的 `run`。停止事件的 `source` 为 `spectroscopy`。

```json
{"type":"spectrum","run":3,"t":0.2,"positions":[300,400,500],"redLinear":[0.1,0.6,0.2],"greenLinear":[0.05,0.9,0.12],"blueLinear":[0.2,0.3,0.15]}
```

- `t` 是本次采集的相对秒数，必须严格递增。`positions` 是严格递增的非负像素位置，最大 65535。四个数组必须等长，每个数组有 2 至 256 个有限数值。线性通道均值的取值范围是 [0,1]。无效的一组会整体丢弃，图表保留上一组有效测量。
- 同帧的 `iso`、`aperture`、`shutterSpeed` 是可选顶层数值。三项齐全且有效时按上方公式归一化，否则仅显示相对强度。模式变化时停止演示，避免两种读数混淆。
- 通道数组只在设备上处理。插入和同传使用当前曲线的通用数据格式。校准点、曝光元数据、原始图像和镜头参数不会附加到该格式中。

字段与 [phyphox 输入定义](https://phyphox.org/docs/file-format/input/) 对应。只在已授权的采集中传递当前来源的标量。不要附带地址、设备标识、位置历史或系统返回的原始对象。
