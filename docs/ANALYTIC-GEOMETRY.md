# 数学工作区与解析几何模块

`inkcanvas.analytic-geometry` 是独立安装的 WinUI 3 模块。界面使用项目的 `WindowFrame`、`SegmentedSelector`、`PointerSlider` 和墨迹输入控件，图形通过 Win2D 绘制。本地符号计算使用 AngouriMath，JavaScript 事件使用 Jint，概率和统计计算使用 Math.NET Numerics。依赖库和许可证随模块分发。

桌面与白板工具栏的「更多 → 解析几何」打开数学工作区。顶部「工作区」提供代数、几何、电子表格、CAS、三维图形、概率与统计入口。侧栏可移至右侧，拖动分隔条可调整宽度，双击可恢复自动宽度。底部提供指令输入、数学键盘和 Windows 本地手写候选。「指令与示例」提供可直接编辑的分类示例。

工作区全部使用 WinUI 3 原生控件与项目自定义触控组件。图形区采用独立的 Win2D 渲染面，侧栏和分析面板使用轻量化虚拟内容。视图菜单中的「在图形下方停靠」可以停靠表格、构造步骤、概率与统计或函数表，拖动横向分隔条调整高度，双击或按 Home 恢复自动高度。停靠视图与侧栏视图共享同一份构造、撤销栈和计算缓存。

## GeoGebra 功能对照

工作区和命令行为以 GeoGebra Classic 官方手册、命令索引及部分构造文件结构为基准。下表列出已有功能、本轮的 WinUI 3 补充和仍需实现的部分。命令覆盖按实际参数重载和可编辑构造验证。[GeoGebra Classic 视图](https://geogebra.github.io/docs/manual/en/Views/) [GeoGebra 命令索引](https://geogebra.github.io/docs/manual/en/commands/All_Commands/)

| 功能 | Ink Canvas 支持 | 剩余差距 |
| --- | --- | --- |
| 对象创建与编辑 | 中点、交点、路径与区域点、附着与脱离、网格捕捉、动态坐标点和重叠对象右键选择。输入栏支持带参数占位符的命令补全 | 各作图工具仍有专用重载和交互分支待覆盖 |
| 对象样式 | 原生属性面板提供五种线型、十一种点形状、点半径、自定义标题、名称与值等标签模式。主要样式可在 `.ggb`、白板矢量、SVG、PNG 和 PDF 中保留 | 文字样式、全部填充纹理、标签偏移及其余样式命令 |
| 多边形与点集 | 多边形相交、并集、差集，直线剪裁到凹多边形，空间正多边形，凸包、最小生成树、最短路径、Delaunay 三角剖分、Voronoi 图、最短闭合路径 | 含空洞的结果、复杂退化输入的精确三角剖分。最短闭合路径采用精确算法，最多 16 个点 |
| 电子表格 | 单元格编辑、区间、相对和绝对引用、拖动填充、TSV 复制粘贴、批量撤销、列表、点列、矩阵、常见图表和拟合。支持 Cell、ColumnName、FillCells、FillRow、FillColumn。WinUI 3 表格面板支持粗体、斜体、居中、右对齐、清除格式，样式随 icgeo 保存，ggb 交换保留公式和对象定义 | 非连续选区、完整 GeoGebra 单元格格式 XML、其余可填充对象类型 |
| 构造步骤 | 逐步预览、播放、断点、依赖顺序约束、拖放重排和 HTML 导出 | GeoGebra 构造协议的全部列配置与多输出步骤表现 |
| 概率和统计 | 19 种分布，常用拟合、直方图、样本检验和置信区间 | 其余概率和统计命令重载，以及数据分析选项 |
| 函数值表与函数检测 | 多函数并列、自定义范围和步长、虚拟化列表、复制和生成点列。提供点检测、切线、坐标投影、密切圆及区间指标 | 检测列独立配置、精度设置及完整区间图形标注 |
| 图形视图 | 第一、第二图形视图及独立三维视图共享构造，各自保存视区。可并排或上下排列、分配对象和导出活动视图。侧栏支持换边与拖动调整宽度，表格、步骤、概率和函数表可以在图形下方停靠并拖动调整高度 | 任意嵌套布局和其余视图样式选项 |
| CAS、轨迹与证明 | CAS 工作表支持可编辑行、静态与动态行引用、注释行、行插入/删除、图形区显隐、CAS 赋值与代数视图双向联动。支持精确特征多项式和有理矩阵最小多项式、特征值、数值特征向量和矩阵分解，三种 Gröbner 基排序、消元、复数求解、数值多元求解、三角形重心曲线、迭代/迭代列表和图表命令。三角、埃尔朗及逆二项最少试验次数分布可计算和绘图 | Jordan 分解、符号数值混合的全部重载和部分高阶统计命令仍待补齐 |
| 文件、导出与脚本 | 常用构造、样式、PNG/JPEG 图片和 CAS 行可用 `.ggb` 双向交换。公开 GeoGebra XML 的 cascell 赋值、注释行和 CAS 对象可回读并继续联动。原始工作区快照可在 Ink Canvas 中恢复本地扩展构造。支持矢量、动态 GIF 与 PSTricks 导出，以及本地 Applet 的对象和事件接口 | 高级对象、自定义工具、复杂脚本和三维相机的跨程序保存，以及 GeoGebra 命令索引中约 123 个工具/命令仍待逐项映射 |

### 工作区入口

- 「表格」可编辑单元格，并通过数据操作生成构造对象。输入 `FillCells(B2,{{1,2},{3,4}})` 把矩阵展开为四个独立的单元格。用 `Cell(2,2)` 或 `B2` 在其他构造中引用数据。填充动作整体撤销。[电子表格](https://geogebra.github.io/docs/manual/en/Spreadsheet_View/) [FillCells](https://geogebra.github.io/docs/manual/en/commands/FillCells/)
- 「步骤」可播放和跳转构造过程。用断点限制停靠位置。拖动步骤可调整顺序，依赖对象须出现在引用它的步骤之前。[构造步骤](https://geogebra.github.io/docs/manual/en/Construction_Protocol/)
- 「概率」提供分布图、尾部与区间概率、临界值，以及常见统计检验。结果可插入为构造值。[概率计算器](https://geogebra.github.io/docs/manual/en/Probability_Calculator/)
- 「函数表」的「值表」可复制 TSV 或生成点列。右键函数选「检测函数」，在「点检测」拖动画布上的红点或输入横坐标，即可查看相邻九点、导数、曲率与差值。「区间」显示零点、最小值、最大值、积分、面积、均值和弧长。区间结果使用有界数值计算，尖峰、奇点或高频振荡可能超出采样分辨率。[函数检测](https://geogebra.github.io/docs/manual/en/tools/Function_Inspector/)
- 「视图与网格选项 → 第二图形视图」打开同构造的独立图形视区。从对象右键菜单指定在哪个视图显示。点选视区或视区左上角按钮可切换作图和导出的目标。[图形视图](https://geogebra.github.io/docs/manual/en/Graphics_View/) [点捕捉](https://geogebra.github.io/docs/manual/en/Point_Capturing/)
- 「视图与网格选项 → 图形视图排列」可选择自动、左右并排或上下排列。自动布局在视区宽度不足、高度充足时切换为上下排列。[工作区布局](https://geogebra.github.io/docs/manual/en/Perspectives/)
- 选中对象后打开「属性 → 线型、点和标签」。标签标题可输入 `中点 %n %v`，对象移动时更新名称和值。[对象样式](https://geogebra.github.io/docs/manual/en/Style_Bar/) [标签与标题](https://geogebra.github.io/docs/manual/en/Labels_and_Captions/)

公式手写区的“手写模型”菜单支持导入 [Professor Euler m6](https://github.com/dawei7/professor-euler-math-recognition/releases/tag/m6) 发布页的原始模型 ZIP。导入后，矢量笔画经过本地渲染和单线程 CPU 推理，结果可预览并插入公式编辑器。“移除本地模型”可恢复默认识别。“更正”模式继续支持逐个符号调整。模型权重由上游提供，适用 CC BY-NC-SA 4.0。

## 对象联动与操作

输入 `A=(1,2); B=(4,3); s=Segment(A,B); M=Midpoint(A,B)` 创建依赖构造。修改 A 的定义或拖动 A，会更新线段与中点。相同名称重新赋值会更新已有对象。自由点仅包含常量坐标，`P=(a,a^2)` 这样的依赖点通过其参数 a 驱动。

二维视图支持自由点拖动、空白处平移、滚轮与双指缩放。三维视图支持轨道旋转、正交、透视、倾斜投影、红青和红蓝立体显示。选择“工具 → 附着 / 脱离”，点击自由点后再点击目标轮廓或支持的区域内部。点击已附着的点可在当前位置解除约束。属性面板也可按名称指定路径，或附着到圆、椭圆、多边形和平面内部。二维坐标轴保持等比例。

切到「3D → 工具」后，可在视图中点选构造平面、空间圆、球、圆柱、圆锥、立方体、正四面体、棱柱及棱锥。也可生成多面体展开图和旋转曲面，计算截线、体积与表面积，或执行平面对称和绕轴旋转。需要半径、高度或角度时，选完对象后会打开数值输入。

在「视图与网格选项 → 工作平面」选择 XY、XZ 或 YZ 并设置偏移量。例如将 XY 平面偏移 3，点击空白处即可在 z=3 的位置落点。自由点默认沿平行于工作平面的方向拖动，也可启用「沿工作平面法向拖点」。观察方向可切换为斜视、俯视、正视或侧视。工作平面及偏移随 `.icgeo` 保存。

在工作区左侧打开「工具」，可按分类选择作图工具。使用「中点 / 中心」时，可点两个点、线段、圆、椭圆或双曲线。垂直平分线支持点选线段或两个端点，角平分线支持点选两条线或三个点。交点支持依次点选两个对象，也可直接点选交会处。在路径或支持的区域内可直接放置约束点。

工具还包括平行线、垂线、切线、极线与径线、拟合直线、轨迹、函数零点与极值、正多边形、圆规、圆锥曲线、度量及变换。多边形可回点首个顶点或点击「完成」，折线与拟合直线用「完成」提交。定长、定半径、定角、旋转和位似通过数值对话框确认。一次作图及其新建的辅助点可一起撤销。

对象属性支持定义、可见性、固定、颜色、线宽、填充透明度、标签、轨迹跟踪和事件脚本。一次拖动使用一个撤销事务。

在画布或代数对象上右键打开菜单。画布上的重叠对象可以分别选取，也可以从菜单将对象交给当前绘图工具。右键空白处可切换坐标轴、网格，缩放或恢复标准视图。普通「点」工具会复用已有点。在路径或交会处点击会创建随原对象联动的点。

插入画布时保留可见的对象标签、文字对象与坐标轴刻度。可从工作区右下角「视图与网格选项 → 解析几何插件设置」调整字号。

| 快捷键 | 操作 |
| --- | --- |
| Ctrl+N / Ctrl+O / Ctrl+S | 新建、打开、保存 |
| Ctrl+Z / Ctrl+Y 或 Ctrl+Shift+Z | 撤销、重做 |
| Shift+F10 / 菜单键 | 打开上下文菜单 |
| Ctrl+G / Ctrl+Shift+G | 切换对象、标签的显示 |
| F2 / F3 / F4 / F5 | 编辑定义、将定义／值／名称送入输入栏 |
| Ctrl+E / Delete | 对象属性、删除选中对象及其依赖对象 |
| 方向键 | 在画布中移动选中的自由点或约束点 |
| Esc / Enter | 取消当前选点、完成已选足够顶点的构造 |

数值对象可配置滑动条上下限和步长，勾选“播放时驱动此参数”后使用顶部播放按钮。参数以八秒遍历一个范围的速度播放，计算繁忙时等待最新结果。点轨迹最多保留 2048 个位置。“指令”面板中的构造步骤滑动条可逐步显示对象。

## 已实现的指令

角度使用弧度，也可输入 `45°`。支持 Unicode 运算符、上下标平方和立方，以及 `2x` 一类隐式乘法。命令名不区分大小写，对象名区分大小写。

| 类别 | 指令及示例 |
| --- | --- |
| 点、线与向量 | `Point`、`PointOnObject`、`Midpoint`、`Center`、`Line`、`Segment`、`Ray`、`Polyline`、`Vector`、`UnitVector`、`Dot`、`Cross`、`PerpendicularVector` |
| 尺规构造 | `Parallel(A,l)`、`Perpendicular(A,l)`、`PerpendicularBisector(A,B)`、`AngleBisector(A,B,C)`、`Intersect`、`Tangent(A,c)`、`Polar(A,c)` |
| 圆与多边形 | `Circle(A,3)`、`Circle(A,B)`、`Circumcircle(A,B,C)`、`Radius(c)`、`Compass`、`Semicircle`、`Arc`、`Sector`、`CircumArc`、`CircumSector`、`Polygon`、`RegularPolygon`、`Centroid(p)` |
| 刚体与向量多边形 | `RigidPolygon({(0,0),(3,0),(1,2)},A,B)` 将给定顶点整体放置在锚点 A，并由 B 控制方向，保持原边长。`VectorPolygon(A,{u,v,w})` 由起点和边向量构造并自动闭合 |
| 区域剪裁 | `IntersectPath(p,q)`、`Union(p,q)`、`Difference(p,q)`。凹多边形可返回多个分离区域或线段 |
| 点集与网络 | `ConvexHull(L)`、`MinimumSpanningTree(L)`、`DelaunayTriangulation(L)`、`Voronoi(L)`、`TravelingSalesman(L)`、`ShortestDistance({s,t,u},A,B,true)` |
| 变换与度量 | `Translate`、`Rotate(g,pi/3,A)`、`Rotate(g,pi/3,A,axisVector)`、`Dilate`、`Reflect`、`Distance`、`Length`、`Area`、`Circumference`、`Perimeter`、`Slope`、`Angle`、`Relation` |
| 圆锥曲线 | `Ellipse(F1,F2,a)`、`Hyperbola(F1,F2,a)`、`Parabola(F,directrix)`、`Conic(A,B,C,D,E)`、`CommonTangents(c,d)`。焦点构造的曲线支持 `Focus`、`Directrix`、`Eccentricity`、`Asymptote`、`Vertex` |
| 函数与方程 | `f(x)=a*x^2`、`y=sin(x)`、`Function(x^2,x,-3,3)`、`If(x<0,-x,x^2)`、`x^3+y^3-3*a*x*y=0` |
| 参数与极坐标 | `Curve(4*cos(t),3*sin(t),t,0,2*pi)`、`Derivative(c,2)`、`CurveDerivative(c,n)`、`PolarCurve(3*cos(5*t),0,2*pi)`、极坐标网格 |
| 不等式 | `x>=0 && y>=0 && x+y<=5`，支持区域填充及边界轮廓 |
| 微积分图形 | `Root(f)`、`Root(f,1)`、`Root(f,0,2)`、`Derivative(f,2)`、`Extremum(f)`、`InflectionPoint(f)`、`Tangent`、`Normal(f,2)`、`Curvature(f,2)`、`OsculatingCircle(f,2)`、`Length(f,0,3)`、`Integral(f,0,pi)`、`IntegralBetween(f,g,0,3)` |
| 常微分方程 | `SlopeField(x-y)`、`SolveODE(x-y,0,1,6)`，数值解采用 RK4 |
| 复数 | `ComplexPoint((2+3*i)^2)`、`Complex(A)`，以及 CAS 的复数计算 |
| 三维基础 | 三维点、线、向量。`Plane(A,B,C)`、`Plane(A,normalVector)`、`ParallelPlane`、`PerpendicularPlane`、`Rotate(object,angle,axisLine)` |
| 立体与截线 | `Cube`、`Tetrahedron`、`Octahedron`、`Dodecahedron`、`Icosahedron`、`Sphere`、`Cylinder`、`Cone`、`Prism(polygon,height)`、`Pyramid(polygon,heightOrApex)`、`IntersectPath`、`Volume`、`SurfaceArea` |
| 空间曲线与曲面 | `Curve(x(t),y(t),z(t),t,min,max)`、`z=sin(x)*cos(y)`、`f(x,y)=sin(x*y)`、`Surface`、`x^2+y^2-z^2=4`、`Revolve(curve,axis,angle)` |
| 动态构造 | `Sequence((k,sin(k)),k,-8,8,0.5)`、`Zip(k^2,k,{1,2,3})`、`Iteration(f,3,2)`、`IterationList(f,3,2)`、`DataFunction({0,1,3},{0,2,2})`、`RootList({-1,0,2})`、`Locus(P,a,-3,3)`、`Envelope(l,a,1,3)`、`Net(solid,a)` |
| 列表与统计 | `Element(L,2,3)`、`Length(L)`、`Sum(L,3)`、`Sum(L,weights)`、`Mean(L,weights)`、`CellRange(A1,B5)` |
| 交互控件 | `Checkbox(true)`、`Button("下一步")`、`InputBox(a)`、`Dropdown({1,2,3},2)`。拖动控件边上的把手可重新布置位置，位置随构造保存 |

## CAS、证明与脚本

CAS 页面支持 `Simplify`、`Expand`、`Factor`、`Numeric`、`Solve`、`Substitute`、`Derivative`、`Integral`、`Limit`、`Determinant`、`Inverse`、`Transpose`、`Rank`、`Real`、`Imaginary`。例如 `Solve({x+y=5,x-y=1},{x,y})`、`Integral(x^2,x,0,3)`、`Inverse([[1,2],[3,4]])`。工作区中的函数和精确数值可被 CAS 引用。结果显示精确形式与可用的数值形式，可回送输入栏或复制 LaTeX。

向 CAS 输入 `CharacteristicPolynomial(M)` 或 `MinimalPolynomial(M)` 可求精确多项式，后者需要有理数矩阵。`Eigenvalues` 保留符号结果，`Eigenvectors`、`LUDecomposition`、`QRDecomposition`、`SVD` 使用数值分解。输入 `GroebnerLex({x^3-y-2,x^2+y+1},{x,y})` 可消去先排序的变量，也可用 `GroebnerLexDeg` 或 `GroebnerDegRevLex`。多项式消元限制为 10 个变量和 16 个约束。[矩阵命令](https://geogebra.github.io/docs/manual/en/commands/Vector_and_Matrix_Commands/) [Gröbner 基](https://geogebra.github.io/docs/manual/en/commands/GroebnerLex/)

`Prove` 与 `ProveDetails` 使用符号恒等式检查支持的平面构造。例如 `ProveDetails(AreCollinear(A,Midpoint(A,B),B))`。支持平行、垂直、共线、共点、共圆、点重合、线段全等和代数等式。支持空间点共面、共线、线段度量和由两点确定的空间直线关系。圆与直线、圆与圆的平面交点可按构造方程消去辅助变量。自由点以符号坐标处理，固定点保留常量。详情包含非退化条件。符号恒等式成立时返回真，找到满足约束的精确反例时返回假，其余情形显示“未证明”。`Relation` 检查当前坐标下的几何关系。

用 `DefineTool(DiameterCircle,{U,V},Circle(Midpoint(U,V),Distance(U,V)/2))` 保存自定义工具，随后输入 `c=DiameterCircle(A,B)`。工具定义随构造文件和画布元数据保存。

对象属性支持点击、更新、值改变、指针进入与离开、选中与取消选中、拖动开始与结束。可使用构造指令脚本，例如 `SetValue(a,a+1); SetVisible(g,true)`。脚本支持 `SetValue`、`SetCoords`、`SetVisible`、`SetFixed`、`ShowLabel`、`SetColor`、`SetControlPosition`、`SetEvent` 和普通构造指令。脚本整体成功后提交，失败时保持原状态。

事件以 `js:` 开头时使用本地 JavaScript 引擎。例如 `js: ggbApplet.setValue('a',ggbApplet.getValue('a')+1);`。提供 `evalCommand`、`getValue`、`getXcoord`、`getYcoord`、`getZcoord`、`setValue`、`setCoords`、`setVisible`。JavaScript 限制为 10000 条语句、32 层递归、8 MiB 分配量和 500 ms。事件按队列在后台计算，提交前检查构造版本，更新脚本引发的改动会跳过同轮更新回调。

输入 `SetEvent(*,OnAdd,"js: ggbApplet.setValue('a',ggbApplet.getValue('a')+1)")` 注册构造级事件，传入空脚本可解除注册。构造级也支持 `OnRemove`、`OnRename`、`OnClear`、`OnStoreUndo`、`OnViewChanged` 和对象属性中的事件类型。使用 `OnClient` 可接收这些事件，脚本可读取 `eventType`、`eventTarget`、`previousEventTarget` 和 `eventArgument`。撤销、重做、样式修改与导出分别触发 `OnUndo`、`OnRedo`、`OnUpdateStyle` 和 `OnExport`。

打开 `.ggb` 时运行 `ggbOnInit`。支持注册和解除构造级 `Add`、`Remove`、`Update`、`Click`、`Rename`、`Clear`、`StoreUndo`、`Client` 监听器，以及对象级 `ObjectUpdate`、`ObjectClick` 监听器。作图工具切换发送带 GeoGebra 工具编号的 `setMode` 事件，代数与工具面板也发送选中和开合事件。脚本可用 `setCoords` 布置原生控件。回调可使用全局函数名或独立的函数表达式。每次事件使用单独的 JavaScript 上下文，跨事件值可保存在数学构造的对象中。监听器随 `.icgeo` 保存。

## 保存、插入与导出

`.icgeo` 保存对象定义、依赖、自定义工具、事件和视图。也可打开 GeoGebra `.ggb`，导入常用构造、视图、样式、滑动条及对象事件。带名称的函数和组合函数随参数更新，复选框等对象可以通过可见性条件控制图形显示及导出。正多边形的边和生成顶点、棱柱的生成顶点，以及五种正多面体的顶点、面和棱会随原构造更新。内嵌自定义工具可以导入由本地命令构成的输入和输出。动态文本可跟随定位点和引用对象，单元格范围会随对应的代数对象更新。对象脚本通过本地脚本引擎执行。打开文件后会提示静态回退和需要手动迁移的内容。

在「文件 → 保存」中可选择 `.ggb`。中点、线段、圆、函数、多边形、点集和带角点的图片等可在 GeoGebra 中继续编辑。归档同时保存 Ink Canvas 构造快照，以恢复原生定义和工作区设置。GeoGebra 另存或改写 XML 后，Ink Canvas 读取更新的 XML。保存时会提示在 GeoGebra 中静态呈现或仅能在 Ink Canvas 中恢复的内容。[GeoGebra 文件格式](https://geogebra.github.io/docs/reference/en/File_Format/)

“实时预览到画布”可在打开时绑定的画布页面显示临时轮廓。插入使用现有主工具栏与形状选择路径，整个构造作为一组矢量轮廓提交，支持移动、缩放、旋转、克隆、层级、擦除和单步撤销。插入内容包含压缩构造定义。选中后重开数学工作区可以继续编辑。旧版单曲线对象可迁移，并按原对象框保留位置与尺寸。

构造定义随 `.icink`、白板存档与 Ink Canvas PDF 批注保存。页面切换会清除临时预览并禁用对旧页面的提交，可从菜单重新绑定当前画布。模块停用后已保存的轮廓仍可显示和选择。

可导出 SVG、PNG、矢量 PDF、PGF/TikZ、PSTricks 和 STL。选择“动态 GIF”可录制已启用动画的数值参数遍历一个周期。SVG、PNG 和 PDF 包含填充面，画布插入目前保存线条、点及区域边界。STL 输出三角网格，开放曲面需在打印前补成封闭实体。

## 当前覆盖范围与后续差距

GeoGebra 兼容由 Ink Canvas 本地引擎实现。内嵌工具可调用同一文件中可导入的其他工具，包含多输出工具。圆柱和圆锥的底、顶与侧面按构造重载导入，并继续由原输入驱动。公切线求解覆盖同一水平面上的非退化圆锥曲线，数值结果受输入精度约束。AR 的平台决策见项目既有约定。

符号引擎无法显式求出的表达式可能保留符号运算或返回未求解集合。轨迹、包络线、不等式填充、微分方程、隐式曲面和曲面交线使用有界数值采样。高频或极小结构可能超出当前采样分辨率，曲面交线使用三角网格近似。两圆交点要求共面。展开图使用面邻接生成展开树，复杂多面体展开后可能存在面重叠。

## 性能与验证

拖点的约束投影和文档更新按渲染帧合并。后台计算复用依赖图和未变化对象的完整采样，仅对受影响对象降低采样密度，松手后恢复完整采样。工作区支持最多 10000 个对象、64 个自定义工具，每个定义最多 4096 字符。单次计算预算为八秒。原生视图缓存 Win2D 路径，重绘时复用未变化的对象，指针命中优先使用已投影的点、路径与包围盒。

```powershell
$env:NUGET_PACKAGES='D:\dev-cache\nuget'
dotnet test tests/InkCanvas.Core.Tests/InkCanvas.Core.Tests.csproj -c Release -p:Platform=x64
.\tools\pack-extension.ps1 -Project src/InkCanvas.Modules.AnalyticGeometry/InkCanvas.Modules.AnalyticGeometry.csproj -Kind Module
.\InkCanvas.exe --geometrycheck=D:\Checks\Geometry
```

`IncludeAnalyticGeometryModule=false` 可构建不携带模块的主体。自动验证覆盖依赖重算、循环、精确计算、几何关系、凹多边形、三维截面、展开图、自定义工具、脚本事务与执行预算、文件恢复、画布元数据、原生键盘、CAS、旧版迁移、导出和窗口生命周期。红外屏接触噪声与端到端延迟还需在目标触摸设备上验收。

在「模块与插件」启用开发者选项，重启后安装解析几何 2.6.4 和手写公式数据标注器 1.1.0。白板工具栏「更多 → 手写数据标注」打开公式样本采集窗口。填写公式标注后选择「保存标注并继续」，矢量笔画会保存在当前存档目录的 MathInkLabeler 子目录。InkML 保留坐标、时间、压力、笔宽、倾斜、笔画属性和 MathML，expressions-train.jsonl 可作为训练清单。

采集窗口支持导出样本与训练清单 ZIP，以及将协作者的 ZIP 合并导入。文件内容相同的记录会跳过，样本 ID 冲突但笔画不同的记录会保留并重新分配 ID。

界面、构造与事件行为参考 GeoGebra 官方文档。依赖版本以项目文件和模块清单为准。[代数视图](https://geogebra.github.io/docs/manual/en/Algebra_View/) [三维视图](https://geogebra.github.io/docs/manual/en/3D_Graphics_View/) [命令索引](https://geogebra.github.io/docs/manual/en/Commands/) [预定义函数](https://geogebra.github.io/docs/manual/en/Predefined_Functions_and_Operators/) [事件监听器](https://geogebra.github.io/docs/reference/en/GeoGebra_Apps_API/#_event_listeners)

