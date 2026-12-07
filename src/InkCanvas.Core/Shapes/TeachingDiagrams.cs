using System.Numerics;
using InkCanvas.Core.Localization;

namespace InkCanvas.Core.Shapes;

public enum TeachingDiagramSubject { Geometry, Statistics, Mechanics, Circuits, Optics, FieldsAndFluids, Functions, Chemistry, Biology, Engineering, MolecularStructure, ChemistryCharts }

public static partial class TeachingDiagrams
{
    internal enum FrameKind { Bounds, Square, Terminals }
    internal enum Motion { Both, Horizontal, Vertical }

    internal sealed record Handle(string Label, Vector2 Position, Motion Motion, int DataPoint = 0);
    internal sealed record Preset(ShapeKind Kind, TeachingDiagramSubject Subject, string Name, FrameKind Frame, Handle[] Handles);
    private static Handle H(string name, float x, float y, Motion motion = Motion.Both) => new(name, new(x, y), motion);

    private static readonly Preset[] Presets =
    [
        new(ShapeKind.AngleDiagram, TeachingDiagramSubject.Geometry, "角与弧标", FrameKind.Square, [H("活动射线", .73f, .25f)]),
        new(ShapeKind.UnitCircle, TeachingDiagramSubject.Geometry, "单位圆", FrameKind.Square, [H("圆周点", .76f, .24f)]),
        new(ShapeKind.VectorParallelogram, TeachingDiagramSubject.Geometry, "向量合成", FrameKind.Bounds,
            [H("向量一", .63f, .7f), H("向量二", .28f, .38f)]),
        new(ShapeKind.CoordinateGrid, TeachingDiagramSubject.Geometry, "直角坐标格", FrameKind.Square, [H("原点", .42f, .58f)]),
        new(ShapeKind.VennTwo, TeachingDiagramSubject.Geometry, "二集合图", FrameKind.Square, [H("集合间距", .65f, .5f, Motion.Horizontal)]),
        new(ShapeKind.VennThree, TeachingDiagramSubject.Geometry, "三集合图", FrameKind.Square, []),
        new(ShapeKind.FractionBar, TeachingDiagramSubject.Geometry, "分数条", FrameKind.Bounds,
            [H("等分份数", .51f, .30f, Motion.Horizontal), H("已取份数", .43f, .70f, Motion.Horizontal)]),
        new(ShapeKind.ProbabilityTree, TeachingDiagramSubject.Statistics, "概率树", FrameKind.Bounds,
            [H("第一层", .39f, .25f), H("第二层", .78f, .30f)]),
        new(ShapeKind.BarChart, TeachingDiagramSubject.Statistics, "条形图", FrameKind.Bounds, Samples()),
        new(ShapeKind.Histogram, TeachingDiagramSubject.Statistics, "直方图", FrameKind.Bounds, Samples()),
        new(ShapeKind.LineChart, TeachingDiagramSubject.Statistics, "折线图", FrameKind.Bounds, Samples()),
        new(ShapeKind.ScatterPlot, TeachingDiagramSubject.Statistics, "散点图", FrameKind.Bounds, Samples(free: true)),
        new(ShapeKind.BoxPlot, TeachingDiagramSubject.Statistics, "箱线图", FrameKind.Bounds,
            [H("最小值", .12f, .5f, Motion.Horizontal), H("下四分位数", .33f, .5f, Motion.Horizontal),
                H("中位数", .51f, .5f, Motion.Horizontal), H("上四分位数", .71f, .5f, Motion.Horizontal), H("最大值", .91f, .5f, Motion.Horizontal)]),
        new(ShapeKind.PieChart, TeachingDiagramSubject.Statistics, "扇形统计图", FrameKind.Square,
            [H("第一分界", .80f, .27f), H("第二分界", .32f, .18f), H("第三分界", .28f, .80f)]),
        new(ShapeKind.ForceDiagram, TeachingDiagramSubject.Mechanics, "受力分析", FrameKind.Bounds,
            [H("力一", .50f, .09f), H("力二", .89f, .50f), H("力三", .50f, .91f), H("力四", .09f, .50f)]),
        new(ShapeKind.InclinedPlane, TeachingDiagramSubject.Mechanics, "斜面", FrameKind.Bounds, [H("坡顶", .85f, .23f)]),
        new(ShapeKind.Pulley, TeachingDiagramSubject.Mechanics, "定滑轮", FrameKind.Bounds,
            [H("左端绳长", .32f, .77f, Motion.Vertical), H("右端绳长", .68f, .62f, Motion.Vertical)]),
        new(ShapeKind.Lever, TeachingDiagramSubject.Mechanics, "杠杆", FrameKind.Bounds, [H("支点", .45f, .5f, Motion.Horizontal)]),
        new(ShapeKind.Spring, TeachingDiagramSubject.Mechanics, "弹簧", FrameKind.Terminals, []),
        new(ShapeKind.Pendulum, TeachingDiagramSubject.Mechanics, "单摆", FrameKind.Square, [H("摆球", .70f, .79f)]),
        new(ShapeKind.Projectile, TeachingDiagramSubject.Mechanics, "抛体轨迹", FrameKind.Bounds,
            [H("轨迹顶点", .49f, .26f), H("落点", .93f, .86f, Motion.Horizontal)]),
        new(ShapeKind.Collision, TeachingDiagramSubject.Mechanics, "碰撞与速度", FrameKind.Bounds,
            [H("左物体", .28f, .60f, Motion.Horizontal), H("右物体", .73f, .60f, Motion.Horizontal)]),
        new(ShapeKind.CircularMotion, TeachingDiagramSubject.Mechanics, "圆周运动", FrameKind.Square, [H("质点", .76f, .25f)]),
        new(ShapeKind.Resistor, TeachingDiagramSubject.Circuits, "电阻", FrameKind.Terminals, []),
        new(ShapeKind.VariableResistor, TeachingDiagramSubject.Circuits, "可变电阻", FrameKind.Terminals, []),
        new(ShapeKind.CircuitCell, TeachingDiagramSubject.Circuits, "电池", FrameKind.Terminals, []),
        new(ShapeKind.CircuitBattery, TeachingDiagramSubject.Circuits, "电池组", FrameKind.Terminals, []),
        new(ShapeKind.CircuitSwitch, TeachingDiagramSubject.Circuits, "开关", FrameKind.Terminals, [H("开关触点", .67f, .25f, Motion.Vertical)]),
        new(ShapeKind.CircuitLamp, TeachingDiagramSubject.Circuits, "灯泡", FrameKind.Terminals, []),
        new(ShapeKind.Ammeter, TeachingDiagramSubject.Circuits, "电流表", FrameKind.Terminals, []),
        new(ShapeKind.Voltmeter, TeachingDiagramSubject.Circuits, "电压表", FrameKind.Terminals, []),
        new(ShapeKind.CircuitMotor, TeachingDiagramSubject.Circuits, "电动机", FrameKind.Terminals, []),
        new(ShapeKind.Capacitor, TeachingDiagramSubject.Circuits, "电容", FrameKind.Terminals, []),
        new(ShapeKind.Inductor, TeachingDiagramSubject.Circuits, "电感", FrameKind.Terminals, []),
        new(ShapeKind.Diode, TeachingDiagramSubject.Circuits, "二极管", FrameKind.Terminals, []),
        new(ShapeKind.CircuitGround, TeachingDiagramSubject.Circuits, "接地", FrameKind.Bounds, []),
        new(ShapeKind.SeriesCircuit, TeachingDiagramSubject.Circuits, "串联电路", FrameKind.Bounds, []),
        new(ShapeKind.ParallelCircuit, TeachingDiagramSubject.Circuits, "并联电路", FrameKind.Bounds, []),
        new(ShapeKind.ConvexLens, TeachingDiagramSubject.Optics, "凸透镜光路", FrameKind.Square,
            [H("入射光线", .17f, .29f, Motion.Vertical), H("焦距", .73f, .53f, Motion.Horizontal)]),
        new(ShapeKind.ConcaveLens, TeachingDiagramSubject.Optics, "凹透镜光路", FrameKind.Square,
            [H("入射光线", .17f, .29f, Motion.Vertical), H("焦距", .73f, .53f, Motion.Horizontal)]),
        new(ShapeKind.PlaneMirror, TeachingDiagramSubject.Optics, "平面镜反射", FrameKind.Square, [H("入射方向", .18f, .22f)]),
        new(ShapeKind.Refraction, TeachingDiagramSubject.Optics, "界面折射", FrameKind.Square,
            [H("入射方向", .19f, .18f), H("折射方向", .71f, .87f)]),
        new(ShapeKind.OpticalPrism, TeachingDiagramSubject.Optics, "三棱镜光路", FrameKind.Bounds, []),
        new(ShapeKind.SineWave, TeachingDiagramSubject.Optics, "行波", FrameKind.Bounds,
            [H("波长", .48f, .50f, Motion.Horizontal), H("振幅", .20f, .24f, Motion.Vertical)]),
        new(ShapeKind.StandingWave, TeachingDiagramSubject.Optics, "驻波", FrameKind.Bounds,
            [H("波腹数", .48f, .50f, Motion.Horizontal), H("振幅", .20f, .24f, Motion.Vertical)]),
        new(ShapeKind.WavePulse, TeachingDiagramSubject.Optics, "波脉冲", FrameKind.Bounds, [H("波峰", .46f, .23f)]),
        new(ShapeKind.WaveInterference, TeachingDiagramSubject.Optics, "双源波阵面", FrameKind.Square,
            [H("波源一", .37f, .5f, Motion.Horizontal), H("波源二", .63f, .5f, Motion.Horizontal)]),
        new(ShapeKind.BarMagnet, TeachingDiagramSubject.FieldsAndFluids, "条形磁铁", FrameKind.Bounds, []),
        new(ShapeKind.MagneticField, TeachingDiagramSubject.FieldsAndFluids, "磁感线", FrameKind.Bounds, []),
        new(ShapeKind.Buoyancy, TeachingDiagramSubject.FieldsAndFluids, "浮力示意", FrameKind.Bounds,
            [H("液面", .08f, .51f, Motion.Vertical), H("物体", .56f, .53f)]),
        new(ShapeKind.CommunicatingVessels, TeachingDiagramSubject.FieldsAndFluids, "连通器", FrameKind.Bounds,
            [H("相同液面高度", .29f, .46f, Motion.Vertical)]),
        new(ShapeKind.HydraulicPress, TeachingDiagramSubject.FieldsAndFluids, "液压装置", FrameKind.Bounds,
            [H("小活塞位置", .22f, .45f, Motion.Vertical), H("大活塞位置", .72f, .30f, Motion.Vertical)]),
        new(ShapeKind.FieldBetweenPlates, TeachingDiagramSubject.FieldsAndFluids, "平行板电场", FrameKind.Bounds,
            [H("板间距", .49f, .30f, Motion.Vertical)]),
        new(ShapeKind.ParabolaGraph, TeachingDiagramSubject.Functions, "二次函数", FrameKind.Bounds, []),
        new(ShapeKind.ExponentialGraph, TeachingDiagramSubject.Functions, "指数函数", FrameKind.Bounds, []),
        new(ShapeKind.LogarithmGraph, TeachingDiagramSubject.Functions, "对数函数", FrameKind.Bounds, []),
        new(ShapeKind.AbsoluteGraph, TeachingDiagramSubject.Functions, "绝对值函数", FrameKind.Bounds, []),
        new(ShapeKind.TangentGraph, TeachingDiagramSubject.Functions, "正切函数", FrameKind.Bounds, []),
        new(ShapeKind.CylinderSection, TeachingDiagramSubject.Functions, "圆柱截面", FrameKind.Bounds, []),
        new(ShapeKind.Beaker, TeachingDiagramSubject.Chemistry, "烧杯", FrameKind.Bounds, []),
        new(ShapeKind.TestTube, TeachingDiagramSubject.Chemistry, "试管", FrameKind.Bounds, []),
        new(ShapeKind.ErlenmeyerFlask, TeachingDiagramSubject.Chemistry, "锥形瓶", FrameKind.Bounds, []),
        new(ShapeKind.GraduatedCylinder, TeachingDiagramSubject.Chemistry, "量筒", FrameKind.Bounds, []),
        new(ShapeKind.Funnel, TeachingDiagramSubject.Chemistry, "漏斗", FrameKind.Bounds, []),
        new(ShapeKind.WaterMolecule, TeachingDiagramSubject.MolecularStructure, "水分子", FrameKind.Bounds, []),
        new(ShapeKind.CrystalLattice, TeachingDiagramSubject.MolecularStructure, "晶格", FrameKind.Bounds, []),
        new(ShapeKind.HeatingCurve, TeachingDiagramSubject.ChemistryCharts, "物态变化曲线", FrameKind.Bounds, []),
        new(ShapeKind.PlantCell, TeachingDiagramSubject.Biology, "植物细胞", FrameKind.Bounds, []),
        new(ShapeKind.AnimalCell, TeachingDiagramSubject.Biology, "动物细胞", FrameKind.Bounds, []),
        new(ShapeKind.Chromosome, TeachingDiagramSubject.Biology, "染色体", FrameKind.Bounds, []),
        new(ShapeKind.LeafSection, TeachingDiagramSubject.Biology, "叶片结构", FrameKind.Bounds, []),
        new(ShapeKind.FoodChain, TeachingDiagramSubject.Biology, "食物链", FrameKind.Bounds, []),
        new(ShapeKind.CellCycle, TeachingDiagramSubject.Biology, "细胞周期", FrameKind.Bounds, []),
        new(ShapeKind.LogicAnd, TeachingDiagramSubject.Engineering, "与门", FrameKind.Terminals, []),
        new(ShapeKind.LogicOr, TeachingDiagramSubject.Engineering, "或门", FrameKind.Terminals, []),
        new(ShapeKind.LogicNot, TeachingDiagramSubject.Engineering, "非门", FrameKind.Terminals, []),
        new(ShapeKind.OpAmp, TeachingDiagramSubject.Engineering, "运算放大器", FrameKind.Terminals, []),
        new(ShapeKind.FlowProcess, TeachingDiagramSubject.Engineering, "流程节点", FrameKind.Bounds, []),
        new(ShapeKind.FlowDecision, TeachingDiagramSubject.Engineering, "判断节点", FrameKind.Bounds, []),
        new(ShapeKind.CantileverBeam, TeachingDiagramSubject.Engineering, "悬臂梁", FrameKind.Bounds, []),
        new(ShapeKind.StressStrain, TeachingDiagramSubject.Engineering, "应力应变曲线", FrameKind.Bounds, []),
        new(ShapeKind.WatchGlass, TeachingDiagramSubject.Chemistry, "表面皿", FrameKind.Bounds, []),
        new(ShapeKind.EvaporatingDish, TeachingDiagramSubject.Chemistry, "蒸发皿", FrameKind.Bounds, []),
        new(ShapeKind.Crucible, TeachingDiagramSubject.Chemistry, "坩埚", FrameKind.Bounds, []),
        new(ShapeKind.GlassRod, TeachingDiagramSubject.Chemistry, "玻璃棒", FrameKind.Bounds, []),
        new(ShapeKind.ReagentBottle, TeachingDiagramSubject.Chemistry, "试剂瓶", FrameKind.Bounds, []),
        new(ShapeKind.PetriDish, TeachingDiagramSubject.Chemistry, "培养皿", FrameKind.Bounds, []),
        new(ShapeKind.MortarPestle, TeachingDiagramSubject.Chemistry, "研钵与研杵", FrameKind.Bounds, []),
        new(ShapeKind.Dropper, TeachingDiagramSubject.Chemistry, "胶头滴管", FrameKind.Bounds, []),
        new(ShapeKind.VolumetricFlask, TeachingDiagramSubject.Chemistry, "容量瓶", FrameKind.Bounds, []),
        new(ShapeKind.Pipette, TeachingDiagramSubject.Chemistry, "移液管", FrameKind.Bounds, []),
        new(ShapeKind.Burette, TeachingDiagramSubject.Chemistry, "滴定管", FrameKind.Bounds, []),
        new(ShapeKind.RoundBottomFlask, TeachingDiagramSubject.Chemistry, "圆底烧瓶", FrameKind.Bounds, []),
        new(ShapeKind.LinearMolecule, TeachingDiagramSubject.MolecularStructure, "直线形分子", FrameKind.Square, []),
        new(ShapeKind.TrigonalPlanar, TeachingDiagramSubject.MolecularStructure, "平面三角形分子", FrameKind.Square, []),
        new(ShapeKind.TetrahedralMolecule, TeachingDiagramSubject.MolecularStructure, "正四面体分子", FrameKind.Square, []),
        new(ShapeKind.TrigonalPyramid, TeachingDiagramSubject.MolecularStructure, "三角锥形分子", FrameKind.Square, []),
        new(ShapeKind.OctahedralMolecule, TeachingDiagramSubject.MolecularStructure, "八面体构型", FrameKind.Square, []),
        new(ShapeKind.BenzeneRing, TeachingDiagramSubject.MolecularStructure, "苯环", FrameKind.Square, []),
        new(ShapeKind.CyclohexaneRing, TeachingDiagramSubject.MolecularStructure, "环己烷骨架", FrameKind.Square, []),
        new(ShapeKind.CubicUnitCell, TeachingDiagramSubject.MolecularStructure, "立方晶胞", FrameKind.Square, []),
        new(ShapeKind.ExothermicEnergy, TeachingDiagramSubject.ChemistryCharts, "放热反应能量图", FrameKind.Bounds, []),
        new(ShapeKind.EndothermicEnergy, TeachingDiagramSubject.ChemistryCharts, "吸热反应能量图", FrameKind.Bounds, []),
        new(ShapeKind.ConcentrationTime, TeachingDiagramSubject.ChemistryCharts, "浓度时间曲线", FrameKind.Bounds, []),
        new(ShapeKind.SolubilityCurve, TeachingDiagramSubject.ChemistryCharts, "溶解度曲线", FrameKind.Bounds, []),
        new(ShapeKind.TitrationCurve, TeachingDiagramSubject.ChemistryCharts, "滴定曲线", FrameKind.Bounds, []),
    ];
    private static readonly Dictionary<ShapeKind, Preset> Lookup = Presets.ToDictionary(preset => preset.Kind);

    public static IReadOnlyList<ShapeKind> Kinds { get; } = Array.AsReadOnly(Presets.Select(preset => preset.Kind).ToArray());
    public static bool Contains(ShapeKind kind) => Lookup.ContainsKey(kind);
    public static bool HasTerminals(ShapeKind kind) => Lookup.TryGetValue(kind, out var preset) && preset.Frame == FrameKind.Terminals;
    public static TeachingDiagramSubject Subject(ShapeKind kind) => Lookup[kind].Subject;
    /// <summary>Localized menu label; resolved on access so the catalog can be built before startup.</summary>
    public static string Name(ShapeKind kind) => Localize(NameKey(kind), Lookup[kind].Name);
    /// <summary>Stable catalog key for the diagram label, derived from the enum name.</summary>
    public static string NameKey(ShapeKind kind)
    {
        string name = kind.ToString();
        return "controls.teachingDiagram." + char.ToLowerInvariant(name[0]) + name[1..];
    }
    private static string Localize(string key, string fallback)
    {
        string text = Loc.T(key);
        return string.Equals(text, key, StringComparison.Ordinal) ? fallback : text;
    }
    private static string Localize(string key, string fallback, int argument)
    {
        string text = Loc.T(key, argument);
        return string.Equals(text, key, StringComparison.Ordinal) ? fallback : text;
    }
    internal static Preset Get(ShapeKind kind) => Lookup[kind];
    public static string ControlLabel(ShapeKind kind, int index)
    {
        if (index is 0 or 1 && HasTerminals(kind))
            return index == 0
                ? Localize("controls.teachingDiagram.measurement.startTerminal", "起始端子")
                : Localize("controls.teachingDiagram.measurement.endTerminal", "结束端子");
        if (!Lookup.TryGetValue(kind, out var preset) || (uint)(index - 2) >= (uint)preset.Handles.Length) return "";
        Handle handle = preset.Handles[index - 2];
        return handle.DataPoint > 0
            ? Localize("controls.teachingDiagram.measurement.dataPoint", $"数据点 {handle.DataPoint}", handle.DataPoint)
            : ControlPointLabel(handle.Label);
    }

    /// <summary>
    /// Per-handle names stay descriptive Chinese for Chinese locales; the rest of the UI uses
    /// the generic measurement label so no Chinese leaks into other languages. Per-handle keys
    /// can replace this fallback when the catalog gains them.
    /// </summary>
    private static string ControlPointLabel(string fallback) =>
        Loc.CurrentTag.StartsWith("zh", StringComparison.OrdinalIgnoreCase)
            ? fallback
            : Localize("controls.teachingDiagram.measurement.controlPoint", fallback);

    private static Handle[] Samples(bool free = false)
    {
        float[] y = [.66f, .43f, .55f, .26f, .35f];
        return y.Select((height, i) => new Handle("", new(.22f + i * .15f, height),
            free ? Motion.Both : Motion.Vertical, DataPoint: i + 1)).ToArray();
    }
}
