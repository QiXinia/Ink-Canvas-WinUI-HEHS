using System.Text.Json;
using InkCanvas.AnalyticGeometry.Algebra;
using Jint;

namespace InkCanvas.AnalyticGeometry.Construction;

public sealed partial class ConstructionDocument
{
    private void RunJavaScript(string source, string eventName, string target, string previousTarget, bool initializeApplet = false, string argument = null)
    {
        var transaction = new ConstructionDocument(); transaction.Load(State);
        var scriptTimeout = TimeSpan.FromMilliseconds(500);
        using var cancellation = new CancellationTokenSource();
        using var engine = new Engine(options => options.MaxStatements(10000).LimitMemory(8 * 1024 * 1024)
            .LimitRecursion(32).TimeoutInterval(scriptTimeout).CancellationToken(cancellation.Token)
            .RetainFunctionSourceText(true));
        var kernel = new ConstructionKernel();
        ConstructionEvaluation evaluation = null;
        int revision = -1;
        GeometryValue FindValue(string label)
        {
            if (revision != transaction.Revision)
            { evaluation = kernel.Evaluate(transaction.State, cancellation.Token); revision = transaction.Revision; }
            return evaluation.Values.GetValueOrDefault(label);
        }
        GeometryValue Read(string label) => FindValue(label) is { Defined: true } value ? value
            : throw new FormatException("脚本对象不存在或未定义 · " + label);
        bool replayingApplet = !initializeApplet;
        ConstructionObject FindObject(string label) => transaction.State.Objects.FirstOrDefault(item => item.Label == label);
        void ChangeObject(string label, Func<ConstructionObject, ConstructionObject> change)
        {
            if (!replayingApplet && FindObject(label) is not null) transaction.Update(label, change);
        }
        string ObjectType(string label)
        {
            var value = FindValue(label);
            return value?.ControlKind is { Length: > 0 } control ? control.ToLowerInvariant()
                : value?.Kind switch
                {
                    GeometryKind.Scalar => "numeric",
                    GeometryKind.Complex => "point",
                    GeometryKind.Conic => "conic",
                    GeometryKind.Solid when value.Expression is "sphere" or "cone" or "cylinder" => "quadric",
                    GeometryKind.Solid => "polyhedron",
                    GeometryKind.Curve => "curvecartesian",
                    { } kind => kind.ToString().ToLowerInvariant(),
                    _ => "",
                };
        }
        engine.SetValue("evalCommand", new Func<string, bool>(command =>
        {
            if (!replayingApplet) transaction.Execute(command);
            return true;
        }));
        engine.SetValue("evalCommandGetLabels", new Func<string, string>(command =>
        {
            if (replayingApplet) return "";
            var previous = transaction.State.Objects.Select(item => item.Id).ToHashSet();
            transaction.Execute(command);
            return string.Join(',', transaction.State.Objects.Where(item => !previous.Contains(item.Id)).Select(item => item.Label));
        }));
        engine.SetValue("exists", new Func<string, bool>(label => FindObject(label) is not null));
        engine.SetValue("isDefined", new Func<string, bool>(label => FindValue(label) is { Defined: true }));
        engine.SetValue("isIndependent", new Func<string, bool>(label => FindObject(label) is { } item
            && !ConstructionKernel.GetReferences(transaction.State, item, transaction.State.Objects.Select(obj => obj.Label)).Any()));
        engine.SetValue("getObjectType", new Func<string, string>(ObjectType));
        engine.SetValue("getObjectNumber", new Func<int>(() => transaction.State.Objects.Count));
        engine.SetValue("getObjectName", new Func<int, string>(index =>
            index >= 0 && index < transaction.State.Objects.Count ? transaction.State.Objects[index].Label : ""));
        engine.SetValue("objectNames", new Func<string, string>(type => JsonSerializer.Serialize(transaction.State.Objects
            .Where(item => type.Length == 0 || ObjectType(item.Label).Equals(type, StringComparison.OrdinalIgnoreCase))
            .Select(item => item.Label))));
        engine.SetValue("getValue", new Func<string, double>(label => NumericValue(FindValue(label))));
        engine.SetValue("getValueString", new Func<string, string>(label => FindValue(label)?.Display ?? ""));
        engine.SetValue("getDefinitionString", new Func<string, string>(label => FindObject(label)?.Definition ?? ""));
        engine.SetValue("getXcoord", new Func<string, double>(label => FindValue(label) is { Defined: true } value ? value.Origin.X : double.NaN));
        engine.SetValue("getYcoord", new Func<string, double>(label => FindValue(label) is { Defined: true } value ? value.Origin.Y : double.NaN));
        engine.SetValue("getZcoord", new Func<string, double>(label => FindValue(label) is { Defined: true } value ? value.Origin.Z : double.NaN));
        engine.SetValue("getListValue", new Func<string, int, double>((label, index) =>
            FindValue(label) is { Kind: GeometryKind.List, Defined: true } value && index > 0 && index <= value.Items.Count
                ? NumericValue(value.Items[index - 1]) : double.NaN));
        engine.SetValue("deleteObject", new Action<string>(label => { if (!replayingApplet) transaction.DeleteWithDependents(label); }));
        engine.SetValue("renameObject", new Func<string, string, bool>((oldLabel, newLabel) =>
        {
            if (!MathSyntax.Identifier(oldLabel) || !MathSyntax.Identifier(newLabel) || newLabel.Length > 40
                || FindObject(oldLabel) is null || FindObject(newLabel) is not null) return false;
            if (!replayingApplet) transaction.Execute($"Rename({oldLabel},{newLabel})");
            return true;
        }));
        engine.SetValue("setValue", new Action<string, double>((label, number) =>
        {
            if (replayingApplet) return;
            transaction.Update(label, item => item with
            {
                Definition = NumericDefinition(item, ComputerAlgebra.Number(number)),
            });
        }));
        engine.SetValue("setCoords", new Action<string, double, double, double?>((label, x, y, z) =>
        {
            if (replayingApplet) return;
            if (!double.IsFinite(x) || !double.IsFinite(y) || z is double depthValue && !double.IsFinite(depthValue))
                throw new FormatException("对象坐标必须为有限实数。");
            var value = Read(label);
            if (value.ControlKind.Length > 0 || value.Kind == GeometryKind.Scalar
                && transaction.State.Objects.Any(item => item.Label == label && item.ShowSlider))
            {
                transaction.Update(label, item => item with { ControlPositionSet = true, ControlX = x, ControlY = y });
                return;
            }
            string coordinates = ComputerAlgebra.Number(x) + "," + ComputerAlgebra.Number(y);
            if (z is double depth) coordinates += "," + ComputerAlgebra.Number(depth);
            transaction.Update(label, item => item with
            {
                Definition = value.Kind == GeometryKind.Vector ? "Vector((" + coordinates + "))" : "(" + coordinates + ")",
            });
        }));
        engine.SetValue("setVisible", new Action<string, bool>((label, visible) =>
        {
            ChangeObject(label, item => item with { Visible = visible });
        }));
        engine.SetValue("getVisible", new Func<string, int, bool>((label, view) =>
        {
            if (FindObject(label) is not { } item) return false;
            if (FindValue(label) is not { Defined: true } || !evaluation.IsVisible(item)) return false;
            return view switch
            {
                1 => !item.HideInPrimaryGraphics, 2 => item.ShowInSecondaryGraphics, -1 => !item.HideInSpatialGraphics,
                _ => false,
            };
        }));
        engine.SetValue("setVisibleInView", new Action<string, int, bool>((label, view, visible) =>
            ChangeObject(label, item => ObjectVisibilityInView(item, view, visible))));
        engine.SetValue("getLabelVisible", new Func<string, bool>(label => FindObject(label)?.ShowLabel == true));
        engine.SetValue("setLabelVisible", new Action<string, bool>((label, visible) =>
            ChangeObject(label, item => item with { ShowLabel = visible })));
        engine.SetValue("setFixed", new Action<string, bool>((label, fixedPosition) =>
            ChangeObject(label, item => item with { Fixed = fixedPosition })));
        engine.SetValue("getColor", new Func<string, string>(label => FindObject(label) is { } item ? $"#{item.Color & 0xFFFFFF:X6}" : ""));
        engine.SetValue("setColor", new Action<string, int, int, int>((label, r, g, b) =>
        {
            uint color = 0xFF000000 | (uint)(Math.Clamp(r, 0, 255) << 16 | Math.Clamp(g, 0, 255) << 8 | Math.Clamp(b, 0, 255));
            ChangeObject(label, item => item with { Color = color });
        }));
        engine.SetValue("getLineThickness", new Func<string, double>(label => FindObject(label)?.LineWidth ?? 0));
        engine.SetValue("setLineThickness", new Action<string, int>((label, width) =>
            ChangeObject(label, item => item with { LineWidth = Math.Clamp(width, 1, 13) })));
        engine.SetValue("getLineStyle", new Func<string, int>(label => (int)(FindObject(label)?.LineStyle ?? GeometryLineStyle.Solid)));
        engine.SetValue("setLineStyle", new Action<string, int>((label, style) =>
            ChangeObject(label, item => item with { LineStyle = Enum.IsDefined((GeometryLineStyle)style) ? (GeometryLineStyle)style : GeometryLineStyle.Solid })));
        engine.SetValue("getPointStyle", new Func<string, int>(label => (int)(FindObject(label)?.PointStyle ?? GeometryPointStyle.Dot)));
        engine.SetValue("setPointStyle", new Action<string, int>((label, style) =>
            ChangeObject(label, item => item with { PointStyle = Enum.IsDefined((GeometryPointStyle)style) ? (GeometryPointStyle)style : GeometryPointStyle.Dot })));
        engine.SetValue("getPointSize", new Func<string, double>(label => FindObject(label) is { } item ? GeometryObjectStyle.Radius(item) : 0));
        engine.SetValue("setPointSize", new Action<string, int>((label, size) =>
            ChangeObject(label, item => item with { PointSize = Math.Clamp(size, 1, 24) })));
        engine.SetValue("getLabelStyle", new Func<string, int>(label => (int)(FindObject(label)?.LabelMode ?? GeometryLabelMode.Name)));
        engine.SetValue("setLabelStyle", new Action<string, int>((label, style) =>
            ChangeObject(label, item => item with { LabelMode = Enum.IsDefined((GeometryLabelMode)style) ? (GeometryLabelMode)style : GeometryLabelMode.Name })));
        engine.SetValue("getCaption", new Func<string, string>(label => FindObject(label) is { } item ? item.Caption ?? item.Label : ""));
        engine.SetValue("setCaption", new Action<string, string>((label, caption) =>
            ChangeObject(label, item => item with { Caption = caption })));
        engine.SetValue("getFilling", new Func<string, double>(label => FindObject(label)?.Opacity ?? 0));
        engine.SetValue("setFilling", new Action<string, double>((label, opacity) =>
        {
            if (double.IsFinite(opacity)) ChangeObject(label, item => item with { Opacity = Math.Clamp(opacity, 0, 1) });
        }));
        engine.SetValue("getGridVisible", new Func<int, bool>(view =>
            view == 2 ? transaction.State.SecondaryGraphics?.Grid == true : transaction.State.Grid));
        engine.SetValue("setGrid", new Action<int, bool>((view, visible) =>
        {
            if (replayingApplet || view is not (1 or 2)) return;
            var state = transaction.State;
            transaction.SetView(view == 2
                ? state with { SecondaryGraphics = (state.SecondaryGraphics ?? new(Open: false)) with { Grid = visible } }
                : state with { Grid = visible });
        }));
        engine.SetValue("setCoordSystem", new Action<double, double, double, double>((minX, maxX, minY, maxY) =>
        {
            if (!replayingApplet) transaction.SetView(transaction.State with { XMin = minX, XMax = maxX, YMin = minY, YMax = maxY });
        }));
        engine.SetValue("eventType", eventName);
        engine.SetValue("eventTarget", target);
        engine.SetValue("previousEventTarget", previousTarget);
        engine.SetValue("eventArgument", argument ?? previousTarget);
        engine.SetValue("setEvent", new Action<string, string, string>((label, name, script) =>
        {
            if (!replayingApplet) transaction.RegisterEvent(label, name, script);
        }));
        engine.SetValue("changeAppletListener", new Action<string, string, string, bool>((name, label, callback, register) =>
        {
            if (!replayingApplet) transaction.ChangeAppletListener(name, label, callback, register);
        }));
        engine.Execute("""
            const ggbApplet = (() => {
                const api = {evalCommand,evalCommandGetLabels,exists,isDefined,isIndependent,getObjectType,getObjectNumber,getObjectName,
                    getValue,getValueString,getDefinitionString,getCommandString:getDefinitionString,getListValue,getXcoord,getYcoord,getZcoord,
                    setValue,setCoords,deleteObject,renameObject,setVisible,setVisibleInView,getLabelVisible,setLabelVisible,setFixed,
                    getColor,setColor,getLineThickness,setLineThickness,getLineStyle,setLineStyle,getPointStyle,setPointStyle,
                    getPointSize,setPointSize,getLabelStyle,setLabelStyle,getCaption,setCaption,getFilling,setFilling,setCoordSystem,setEvent};
                api.getAllObjectNames = (type = "") => JSON.parse(objectNames(type));
                const readVisible = getVisible, readGrid = getGridVisible;
                api.getVisible = (label, view = 1) => readVisible(label, view);
                api.getGridVisible = (view = 1) => readGrid(view);
                api.setGridVisible = (view, visible) => {
                    if (visible !== undefined) setGrid(view, visible);
                    else { setGrid(1, view); setGrid(2, view); }
                };
                const callbackSource = callback => {
                    if (typeof callback === "string") return callback;
                    if (callback.name && globalThis[callback.name] === callback) return callback.name;
                    const source = Function.prototype.toString.call(callback);
                    if (source.includes("[native code]")) throw new TypeError("Expected a JavaScript listener");
                    return source;
                };
                for (const event of ["Add","Remove","Update","Click","Rename","Clear","StoreUndo","Client"]) {
                    api["register" + event + "Listener"] = callback => changeAppletListener("On" + event, null, callbackSource(callback), true);
                    api["unregister" + event + "Listener"] = callback => changeAppletListener("On" + event, null, callbackSource(callback), false);
                }
                for (const event of ["Update","Click"]) {
                    api["registerObject" + event + "Listener"] = (label, callback) => changeAppletListener("On" + event, label, callbackSource(callback), true);
                    api["unregisterObject" + event + "Listener"] = label => changeAppletListener("On" + event, label, "", false);
                }
                return Object.freeze(api);
            })();
            """);
        // Host registration and its fixed bootstrap can trigger the first JIT on
        // this machine. Start one shared document budget immediately before the
        // applet, including its event callback and all geometry evaluations.
        cancellation.CancelAfter(scriptTimeout);
        if (transaction.State.AppletScript.Length != 0) engine.Execute(transaction.State.AppletScript);
        replayingApplet = false;
        engine.Execute(source);
        cancellation.Token.ThrowIfCancellationRequested();
        if (!ReferenceEquals(State, transaction.State)) Commit(transaction.State);

        static double NumericValue(GeometryValue value) => value is { Defined: true, Kind: GeometryKind.Scalar or GeometryKind.Boolean }
            or { Defined: true, Kind: GeometryKind.Region or GeometryKind.Solid } && double.IsFinite(value.Number)
            ? value.Number : double.NaN;
    }
}
