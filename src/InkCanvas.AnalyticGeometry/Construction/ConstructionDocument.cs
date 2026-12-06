using System.Diagnostics;
using InkCanvas.Core.Localization;
using System.Text.Json;
using System.Text.RegularExpressions;
using InkCanvas.AnalyticGeometry.Algebra;

namespace InkCanvas.AnalyticGeometry.Construction;

/// <summary>Persistent definitions and undo transactions. Evaluations operate on immutable snapshots.</summary>
public sealed partial class ConstructionDocument
{
    private readonly Stack<ConstructionSnapshot> _undo = new(), _redo = new();
    private ConstructionSnapshot _gesture;
    public ConstructionSnapshot State { get; private set; } = new();
    public int Revision { get; private set; }
    public int EvaluationRevision { get; private set; }
    public bool IsGestureActive => _gesture is not null;
    public bool CanUndo => _undo.Count > 0;
    public bool CanRedo => _redo.Count > 0;
    public event Action Changed;
    public event Action EvaluationChanged;
    public event Action ObjectsChanged;
    public event Action ViewChanged;
    public event Action UndoPointStored;
    public event Action<string> HistoryRestored;

    public string Execute(string input) => Execute(input, null);

    public string Execute(string input, Func<ConstructionObject, ConstructionObject> styleNewObject)
    {
        var objects = State.Objects.ToList();
        var tools = State.Tools.ToList();
        string last = "";
        foreach (var source in input.Replace("\r", "").Split('\n').SelectMany(line => MathSyntax.Split(line, ';')).Where(line => !string.IsNullOrWhiteSpace(line)))
        {
            string text = source.Trim();
            if (MathSyntax.Call(text, out var toolCommand, out var toolArguments) && toolCommand.Equals("DefineTool", StringComparison.OrdinalIgnoreCase))
            {
                if (toolArguments.Length != 3) throw new FormatException("格式为 DefineTool(名称,{输入名,...},构造表达式)。");
                string name = toolArguments[0].Trim();
                var inputs = MathSyntax.Split(toolArguments[1].Trim().Trim('{', '}'));
                var tool = new ConstructionTool(name, inputs, toolArguments[2]);
                tools.RemoveAll(item => item.Name == name); tools.Add(tool);
                continue;
            }
            bool isCommand = MathSyntax.Call(text, out var command, out var arguments);
            if (isCommand && command.Equals("Delete", StringComparison.OrdinalIgnoreCase))
            {
                objects.RemoveAll(item => arguments.Contains(item.Label));
                continue;
            }
            if (isCommand && command.ToLowerInvariant() is ("fillcells" or "fillrow" or "fillcolumn"))
            {
                var current = State with { Objects = objects, Tools = tools };
                var updates = SpreadsheetFill.Create(current, command.ToLowerInvariant(), arguments);
                objects = EditSpreadsheetCells(objects, updates);
                last = "";
                continue;
            }
            if (isCommand && command.Equals("SetVisibleInView", StringComparison.OrdinalIgnoreCase))
            {
                if (arguments.Length != 3 || !int.TryParse(arguments[1], out int viewNumber)
                    || viewNumber is not (-1 or 1 or 2) || !bool.TryParse(arguments[2], out bool visible))
                    throw new FormatException("格式为 SetVisibleInView(对象,1 或 2 或 -1,true 或 false)。");
                int target = objects.FindIndex(item => item.Label == arguments[0]);
                if (target < 0) throw new FormatException("未找到对象 · " + arguments[0]);
                objects[target] = ObjectVisibilityInView(objects[target], viewNumber, visible);
                last = "";
                continue;
            }
            if (command.Equals("Rename", StringComparison.OrdinalIgnoreCase))
            {
                if (arguments.Length != 2 || !MathSyntax.Identifier(arguments[1]) || arguments[1].Length > 40
                    || objects.Any(item => item.Label == arguments[1]))
                    throw new FormatException("Rename 需要已有对象和未被使用的新名称。");
                string oldName = arguments[0], newName = arguments[1];
                var renamed = objects.FirstOrDefault(item => item.Label == oldName)
                    ?? throw new FormatException("未找到对象 · " + oldName);
                bool callable = MathSyntax.Call(renamed.Definition, out var renamedCommand, out var renamedArguments)
                    && (renamedCommand.Equals("Function", StringComparison.OrdinalIgnoreCase)
                        || renamedCommand.Equals("CasValue", StringComparison.OrdinalIgnoreCase) && renamedArguments.Length == 2);
                string pattern = @"""(?:\\.|[^""\\])*""|(?<![\p{L}\d_])" + Regex.Escape(oldName)
                    + @"(?![\p{L}\d_])" + (callable ? "" : @"(?!\s*[\(\[])");
                objects = objects.Select(item => item with
                {
                    Label = item.Label == oldName ? newName : item.Label,
                    Definition = Regex.Replace(item.Definition, pattern, match => match.Value == oldName ? newName : match.Value),
                    VisibilityCondition = Regex.Replace(item.VisibilityCondition, pattern, match => match.Value == oldName ? newName : match.Value),
                }).ToList();
                last = newName;
                continue;
            }
            string label = "", definition = text;
            var function = Regex.Match(text, @"^([\p{L}_][\p{L}\d_]*)\s*\(([xyztuv](?:\s*,\s*[xyztuv])?)\)\s*:?=(.+)$");
            var assignment = Regex.Match(text, @"^([\p{L}_][\p{L}\d_]*)\s*:?=(?!=)(.+)$");
            if (function.Success)
            {
                label = function.Groups[1].Value;
                definition = function.Groups[2].Value.Contains(',')
                    ? $"Surface({function.Groups[3].Value})" : $"Function({function.Groups[3].Value},{function.Groups[2].Value})";
            }
            else if (assignment.Success && assignment.Groups[1].Value is not ("x" or "y" or "z"))
            { label = assignment.Groups[1].Value; definition = assignment.Groups[2].Value; }
            if (label.Length == 0) label = NextLabel(objects, text.TrimStart().StartsWith('(') ? "P" : "g");
            if (!MathSyntax.Identifier(label) || label.Length > 40 || definition.Length > 4096) throw new FormatException("名称或定义过长。");
            int index = objects.FindIndex(item => item.Label == label);
            if (index >= 0) objects[index] = objects[index] with { Definition = definition.Trim() };
            else
            {
                var created = new ConstructionObject { Label = label, Definition = definition.Trim(), Color = Colors[objects.Count % Colors.Length] };
                objects.Add(styleNewObject?.Invoke(created) ?? created);
            }
            last = label;
        }
        if (objects.Count > 10_000) throw new InvalidOperationException("单个工作区最多 10000 个对象。");
        var listeners = State.AppletListeners;
        if (listeners.Any(listener => listener.ObjectId is not null))
        {
            var liveIds = objects.Select(item => item.Id).ToHashSet();
            listeners = listeners.Where(listener => listener.ObjectId is not Guid id || liveIds.Contains(id)).ToList();
        }
        Commit(State with { Objects = objects, Tools = tools, AppletListeners = listeners });
        return last;
    }

    private static readonly uint[] Colors = { 0xFF2269DE, 0xFFBA3847, 0xFF15936F, 0xFF8E4CBD, 0xFFCE7918, 0xFF287E99 };

    private static ConstructionObject ObjectVisibilityInView(ConstructionObject item, int view, bool visible) => view switch
    {
        1 => item with { HideInPrimaryGraphics = !visible },
        2 => item with { ShowInSecondaryGraphics = visible },
        -1 => item with { HideInSpatialGraphics = !visible },
        _ => item,
    };
    public static string NextLabel(IEnumerable<ConstructionObject> objects, string prefix)
    {
        var names = objects.Select(item => item.Label).ToHashSet();
        for (int index = 1; ; index++) if (!names.Contains(prefix + index)) return prefix + index;
    }

    public static string NextPointLabel(IEnumerable<ConstructionObject> objects)
    {
        var names = objects.Select(item => item.Label).ToHashSet(StringComparer.Ordinal);
        for (int suffix = 0; ; suffix++)
        for (char letter = 'A'; letter <= 'Z'; letter++)
        {
            string label = suffix == 0 ? letter.ToString() : $"{letter}_{suffix}";
            if (!names.Contains(label)) return label;
        }
    }

    public void DeleteWithDependents(string label)
    {
        var labels = ConstructionKernel.DependentObjects(State, label);
        if (labels.Count > 0) Execute("Delete(" + string.Join(',', labels) + ")");
    }

    public void MoveConstructionStep(string label, int destination)
    {
        var objects = State.Objects.ToList();
        int current = objects.FindIndex(item => item.Label == label);
        if (current < 0 || destination < 0 || destination >= objects.Count) throw new FormatException("构造步骤序号无效。");
        if (current == destination) return;
        var positions = objects.Select((item, index) => (item.Label, index)).ToDictionary(pair => pair.Label, pair => pair.index, StringComparer.Ordinal);
        var labels = positions.Keys.ToHashSet(StringComparer.Ordinal);
        var moving = objects[current];
        if (destination < current)
        {
            if (ConstructionKernel.GetReferences(State, moving, labels).Any(name => positions[name] >= destination && positions[name] < current))
                throw new InvalidOperationException("构造步骤必须位于其依赖对象之后。");
        }
        else
        {
            for (int index = current + 1; index <= destination; index++)
                if (ConstructionKernel.GetReferences(State, objects[index], labels).Contains(label, StringComparer.Ordinal))
                    throw new InvalidOperationException("构造步骤必须位于引用它的对象之前。");
        }
        objects.RemoveAt(current);
        objects.Insert(destination, moving);
        Commit(State with { Objects = objects });
    }

    public void SetSpreadsheetCells(IReadOnlyDictionary<SpreadsheetCell, string> updates,
        IReadOnlyDictionary<SpreadsheetCell, SpreadsheetCellStyle> styles = null)
    {
        var objects = updates.Count == 0 ? State.Objects : EditSpreadsheetCells(State.Objects, updates);
        var formatted = State.SpreadsheetStyles;
        if (styles is { Count: > 0 })
        {
            formatted = new Dictionary<string, SpreadsheetCellStyle>(formatted, StringComparer.Ordinal);
            foreach (var (cell, style) in styles)
            {
                if (style.IsDefault) formatted.Remove(cell.Label);
                else formatted[cell.Label] = style;
            }
        }
        if (objects.SequenceEqual(State.Objects)) objects = State.Objects;
        if (ReferenceEquals(objects, State.Objects) && ReferenceEquals(formatted, State.SpreadsheetStyles)) return;
        var listeners = State.AppletListeners;
        if (!ReferenceEquals(objects, State.Objects) && listeners.Any(listener => listener.ObjectId is not null))
        {
            var ids = objects.Select(item => item.Id).ToHashSet();
            listeners = listeners.Where(listener => listener.ObjectId is not Guid id || ids.Contains(id)).ToList();
        }
        Commit(State with { Objects = objects, AppletListeners = listeners, SpreadsheetStyles = formatted });
    }

    public void ExtendSpreadsheetFill(SpreadsheetCell first, SpreadsheetCell last, SpreadsheetCell destination)
    {
        if (first.Column < 1 || first.Row < 1 || last.Column < first.Column || last.Row < first.Row
            || last.Column > SpreadsheetCell.MaximumColumn || last.Row > SpreadsheetCell.MaximumRow
            || destination.Column < 1 || destination.Row < 1
            || destination.Column > SpreadsheetCell.MaximumColumn || destination.Row > SpreadsheetCell.MaximumRow)
            throw new FormatException("填充范围超出限制。");
        int width = last.Column - first.Column + 1, height = last.Row - first.Row + 1;
        int left = Math.Min(first.Column, destination.Column), top = Math.Min(first.Row, destination.Row);
        int right = Math.Max(last.Column, destination.Column), bottom = Math.Max(last.Row, destination.Row);
        if ((long)(right - left + 1) * (bottom - top + 1) > 10_000)
            throw new FormatException("一次最多处理 10000 个单元格。");
        var sourceDefinitions = State.Objects.ToDictionary(item => item.Label, item => item.Definition, StringComparer.Ordinal);
        var updates = new Dictionary<SpreadsheetCell, string>();
        var styles = new Dictionary<SpreadsheetCell, SpreadsheetCellStyle>();
        for (int row = top; row <= bottom; row++)
        for (int column = left; column <= right; column++)
        {
            if (column >= first.Column && column <= last.Column && row >= first.Row && row <= last.Row) continue;
            var source = new SpreadsheetCell(first.Column + Wrap(column - first.Column, width), first.Row + Wrap(row - first.Row, height));
            string definition = sourceDefinitions.GetValueOrDefault(source.Label, "");
            var target = new SpreadsheetCell(column, row);
            updates.Add(target, SpreadsheetCell.ShiftReferences(definition, column - source.Column, row - source.Row));
            var style = State.SpreadsheetStyles.GetValueOrDefault(source.Label);
            if (style != State.SpreadsheetStyles.GetValueOrDefault(target.Label)) styles.Add(target, style);
        }
        SetSpreadsheetCells(updates, styles);

        static int Wrap(int index, int length) => (index % length + length) % length;
    }

    private static List<ConstructionObject> EditSpreadsheetCells(IReadOnlyList<ConstructionObject> previous,
        IReadOnlyDictionary<SpreadsheetCell, string> updates)
    {
        var changes = new Dictionary<string, string>(updates.Count, StringComparer.Ordinal);
        foreach (var (cell, content) in updates)
        {
            if (cell.Row is < 1 or > SpreadsheetCell.MaximumRow) throw new FormatException("单元格行号超出范围。");
            string definition = content?.Trim() ?? "";
            if (definition.StartsWith('=')) definition = definition[1..].TrimStart();
            if (definition.Length > 4096 || definition.Contains('\r') || definition.Contains('\n'))
                throw new FormatException("单元格定义须为单行，且不超过 4096 个字符。");
            changes.Add(cell.Label, definition);
        }
        var objects = new List<ConstructionObject>(previous.Count + changes.Count);
        foreach (var item in previous)
        {
            if (!changes.Remove(item.Label, out string definition)) { objects.Add(item); continue; }
            if (definition == item.Definition) { objects.Add(item); continue; }
            if (item.Fixed) throw new InvalidOperationException(Loc.T("modules.geometry.coreLabels.cellPinned") + item.Label);
            if (definition.Length > 0) objects.Add(item with { Definition = definition });
        }
        foreach (var (label, definition) in changes)
            if (definition.Length > 0) objects.Add(new ConstructionObject
            {
                Label = label, Definition = definition, Visible = false, ShowLabel = false,
                Color = Colors[objects.Count % Colors.Length],
            });
        return objects;
    }
    public void Update(string label, Func<ConstructionObject, ConstructionObject> update)
    {
        int index = State.Objects.FindIndex(item => item.Label == label);
        if (index < 0) throw new FormatException("未找到对象 · " + label);
        var previous = State.Objects[index];
        var updated = update(previous);
        if (previous == updated) return;
        var objects = State.Objects.ToList();
        objects[index] = updated;
        Commit(State with { Objects = objects });
    }
    public void SetView(ConstructionSnapshot view)
        => Commit(view with
        {
            Objects = State.Objects, Tools = State.Tools, EventScripts = State.EventScripts,
            AppletScript = State.AppletScript, AppletListeners = State.AppletListeners, CasRows = State.CasRows,
            SpreadsheetStyles = State.SpreadsheetStyles,
        });
    public void BeginGesture() => _gesture ??= State;
    public void EndGesture()
    {
        if (_gesture is null) return;
        bool changed = !ReferenceEquals(State, _gesture);
        if (changed) { _undo.Push(_gesture); _redo.Clear(); }
        _gesture = null;
        if (changed) UndoPointStored?.Invoke();
    }
    private void Commit(ConstructionSnapshot state)
    {
        if (ReferenceEquals(state.CasRows, State.CasRows) && !ReferenceEquals(state.Objects, State.Objects))
            state = SynchronizeCasRows(state);
        Validate(state);
        bool storeUndo = _gesture is null;
        if (storeUndo) { _undo.Push(State); _redo.Clear(); }
        var previous = State;
        bool evaluationChanged = DefinitionsChanged(previous, state);
        bool objectsChanged = !ReferenceEquals(previous.Objects, state.Objects) && !evaluationChanged;
        bool viewChanged = ViewStateChanged(previous, state);
        State = state;
        Revision++;
        if (evaluationChanged) EvaluationRevision++;
        Changed?.Invoke();
        if (evaluationChanged) EvaluationChanged?.Invoke();
        else if (objectsChanged) ObjectsChanged?.Invoke();
        if (viewChanged && !evaluationChanged) ViewChanged?.Invoke();
        if (storeUndo) UndoPointStored?.Invoke();
    }
    public void Undo()
    {
        EndGesture();
        if (!_undo.TryPop(out var state)) return;
        _redo.Push(State);
        CommitRestoredState(state);
        HistoryRestored?.Invoke("OnUndo");
    }
    public void Redo()
    {
        if (!_redo.TryPop(out var state)) return;
        _undo.Push(State);
        CommitRestoredState(state);
        HistoryRestored?.Invoke("OnRedo");
    }
    private void CommitRestoredState(ConstructionSnapshot state)
    {
        var previous = State;
        bool evaluationChanged = DefinitionsChanged(previous, state);
        bool objectsChanged = !ReferenceEquals(previous.Objects, state.Objects) && !evaluationChanged;
        bool viewChanged = ViewStateChanged(previous, state);
        State = state;
        Revision++;
        if (evaluationChanged) EvaluationRevision++;
        Changed?.Invoke();
        if (evaluationChanged) EvaluationChanged?.Invoke();
        else if (objectsChanged) ObjectsChanged?.Invoke();
        if (viewChanged && !evaluationChanged) ViewChanged?.Invoke();
    }
    private static bool DefinitionsChanged(ConstructionSnapshot first, ConstructionSnapshot second)
    {
        if (first.Objects.Count != second.Objects.Count || first.Tools.Count != second.Tools.Count) return true;
        if (!ReferenceEquals(first.Objects, second.Objects))
            for (int index = 0; index < first.Objects.Count; index++)
            {
                var before = first.Objects[index]; var after = second.Objects[index];
                if (ReferenceEquals(before, after)) continue;
                if (before.Label != after.Label || before.Definition != after.Definition || before.Fixed != after.Fixed
                    || before.VisibilityCondition != after.VisibilityCondition) return true;
            }
        if (ReferenceEquals(first.Tools, second.Tools)) return false;
        var tools = first.Tools.ToDictionary(item => item.Name, StringComparer.Ordinal);
        return second.Tools.Any(item => !tools.TryGetValue(item.Name, out var previous)
            || !previous.Inputs.SequenceEqual(item.Inputs, StringComparer.Ordinal)
            || !string.Equals(previous.Definition, item.Definition, StringComparison.Ordinal));
    }
    private static bool ViewStateChanged(ConstructionSnapshot first, ConstructionSnapshot second)
        => first.XMin != second.XMin || first.XMax != second.XMax || first.YMin != second.YMin || first.YMax != second.YMax
            || first.Yaw != second.Yaw || first.Pitch != second.Pitch || first.ThreeDimensional != second.ThreeDimensional
            || first.WorkPlane != second.WorkPlane || first.WorkPlaneOffset != second.WorkPlaneOffset
            || first.Perspective != second.Perspective || first.Oblique != second.Oblique || first.Anaglyph != second.Anaglyph
            || first.AnaglyphBlue != second.AnaglyphBlue
            || first.PolarGrid != second.PolarGrid || first.Axes != second.Axes || first.Grid != second.Grid
            || first.PointCapture != second.PointCapture || first.SecondaryGraphics != second.SecondaryGraphics
            || first.SpatialGraphics != second.SpatialGraphics || first.GraphicsLayout != second.GraphicsLayout
            || first.SidebarOnRight != second.SidebarOnRight || first.SidebarWidth != second.SidebarWidth
            || first.DockedAnalysisPanel != second.DockedAnalysisPanel || first.DockedAnalysisHeight != second.DockedAnalysisHeight;
    public void Load(ConstructionSnapshot state)
    {
        Validate(state); Commit(state);
    }
    public void ApplyEventResult(ConstructionSnapshot state)
    {
        Validate(state);
        CommitRestoredState(state);
    }

    public static void Validate(ConstructionSnapshot state)
    {
        if (state.FormatVersion != 2 || state.Objects is null || state.Objects.Count > 10_000) throw new FormatException("不支持的构造文件版本或对象过多。");
        if (state.CasRows is null || state.CasRows.Count > CasWorksheet.MaximumRows
            || state.CasRows.Any(row => row?.Input is not { Length: <= 4096 }))
            throw new FormatException("CAS 工作表行过多或输入无效。");
        if (state.SpreadsheetStyles is null || state.SpreadsheetStyles.Count > 10_000
            || state.SpreadsheetStyles.Any(pair => !SpreadsheetCell.TryParse(pair.Key, out _)
                || !Enum.IsDefined(pair.Value.Alignment)))
            throw new FormatException("单元格格式无效或超过 10000 个。");
        long imageBytes = 0;
        foreach (var image in state.Objects.Select(item => item?.Image).OfType<ConstructionImage>())
        {
            if (image.Data is not { Length: > 0 } || image.Width < 1 || image.Height < 1
                || (long)image.Width * image.Height > ConstructionImage.MaximumPixels || image.MediaType is not ("image/png" or "image/jpeg"))
                throw new FormatException("图片数据无效。");
            if (image.Crop is { } crop && (!double.IsFinite(crop.X + crop.Y + crop.Width + crop.Height) || crop.X < 0 || crop.Y < 0
                || crop.Width <= 0 || crop.Height <= 0 || crop.X + crop.Width > 1.0000001 || crop.Y + crop.Height > 1.0000001))
                throw new FormatException("图片裁剪范围无效。");
            if (image.ScreenX.HasValue != image.ScreenY.HasValue || image.ScreenX is double screenX && !double.IsFinite(screenX + image.ScreenY.Value))
                throw new FormatException("图片屏幕位置无效。");
            imageBytes += image.Data.Length;
            if (imageBytes > ConstructionImage.MaximumBytes) throw new FormatException("构造图片总大小超过 4 MiB。");
        }
        if (!ValidEventScripts(state.EventScripts)) throw new FormatException("构造事件配置无效。");
        if (!ValidAppletScripts(state)) throw new FormatException("Applet 事件配置无效。");
        if (state.Tools is null || state.Tools.Count > 64 || state.Tools.Any(tool => !MathSyntax.Identifier(tool.Name)
            || tool.Inputs is null || tool.Inputs.Length is < 1 or > 16 || tool.Inputs.Any(input => !MathSyntax.Identifier(input))
            || tool.Inputs.Distinct().Count() != tool.Inputs.Length || tool.Definition is null || tool.Definition.Length > 4096))
            throw new FormatException("自定义工具定义无效。");
        if (state.Objects.Any(item => item is null || !MathSyntax.Identifier(item.Label ?? "") || item.Label.Length > 40
                || item.Definition is null || item.Definition.Length > 4096 || item.VisibilityCondition is null || item.VisibilityCondition.Length > 4096)
            || state.Objects.Select(item => item.Label).Distinct().Count() != state.Objects.Count) throw new FormatException("对象定义或名称无效。");
        if (!double.IsFinite(state.XMin + state.XMax + state.YMin + state.YMax + state.Yaw + state.Pitch)
            || state.XMax - state.XMin < 1e-7 || state.YMax - state.YMin < 1e-7) throw new FormatException("视图坐标无效。");
        if (state.SecondaryGraphics is { } viewport && (!double.IsFinite(viewport.XMin + viewport.XMax + viewport.YMin + viewport.YMax)
            || viewport.XMax - viewport.XMin < 1e-7 || viewport.YMax - viewport.YMin < 1e-7 || !Enum.IsDefined(viewport.PointCapture)))
            throw new FormatException("第二图形视图坐标无效。");
        if (state.SpatialGraphics is { } spatial && (spatial.Bounds is not { } bounds
            || !double.IsFinite(bounds.XMin + bounds.XMax + bounds.YMin + bounds.YMax + spatial.Yaw + spatial.Pitch + spatial.WorkPlaneOffset)
            || bounds.XMax - bounds.XMin < 1e-7 || bounds.YMax - bounds.YMin < 1e-7
            || !Enum.IsDefined(bounds.PointCapture) || !Enum.IsDefined(spatial.WorkPlane) || Math.Abs(spatial.WorkPlaneOffset) > 1e6))
            throw new FormatException("独立三维视图坐标无效。");
        if (!Enum.IsDefined(state.WorkPlane) || !Enum.IsDefined(state.PointCapture) || !Enum.IsDefined(state.GraphicsLayout)
            || !double.IsFinite(state.WorkPlaneOffset) || Math.Abs(state.WorkPlaneOffset) > 1e6)
            throw new FormatException("工作平面无效。");
        if (!double.IsFinite(state.SidebarWidth) || state.SidebarWidth != 0 && state.SidebarWidth is < 180 or > 1000)
            throw new FormatException("工作区侧栏宽度无效。");
        if (!Enum.IsDefined(state.DockedAnalysisPanel) || !double.IsFinite(state.DockedAnalysisHeight)
            || state.DockedAnalysisHeight != 0 && state.DockedAnalysisHeight is < 136 or > 640)
            throw new FormatException("停靠的分析面板布局无效。");
        if (state.Objects.Any(item => !double.IsFinite(item.LineWidth + item.PointSize + item.Opacity + item.SliderMin + item.SliderMax + item.SliderStep + item.ControlX + item.ControlY)
            || item.LineWidth is < .1 or > 30 || item.Opacity is < 0 or > 1 || item.SliderMax <= item.SliderMin || item.SliderStep <= 0
            || item.PointSize is < 0 or > 24 || item.Caption is { Length: > 1024 } || !Enum.IsDefined(item.LabelMode)
            || !Enum.IsDefined(item.PointStyle) || !Enum.IsDefined(item.LineStyle)
            || item.ControlX is < 0 or > 100_000 || item.ControlY is < 0 or > 100_000
            || item.OnClick is null || item.OnUpdate is null || item.OnChange is null || item.OnMouseOver is null || item.OnMouseOut is null
            || item.OnSelect is null || item.OnDeselect is null || item.OnDragStart is null || item.OnDragEnd is null
            || item.OnClick.Length > 4096 || item.OnUpdate.Length > 4096 || item.OnChange.Length > 4096
            || item.OnMouseOver.Length > 4096 || item.OnMouseOut.Length > 4096 || item.OnSelect.Length > 4096
            || item.OnDeselect.Length > 4096 || item.OnDragStart.Length > 4096 || item.OnDragEnd.Length > 4096))
            throw new FormatException("对象样式、控件位置或事件脚本无效。");
    }
    public static bool IsFreePoint(ConstructionObject item)
    {
        string text = item.Definition.Trim();
        if (!text.StartsWith('(') || !text.EndsWith(')')) return false;
        try
        {
            var coordinates = MathSyntax.Split(text[1..^1]);
            return coordinates.Length is 2 or 3 && coordinates.All(value =>
                double.TryParse(value, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out _)
                || ComputerAlgebra.Parse(value).Vars.Count == 0);
        }
        catch (Exception) { return false; }
    }
    public static string AttachedPath(ConstructionObject item, GeometryValue value)
    {
        if (!value.Defined || value.Kind != GeometryKind.Point || value.AttachmentTarget is null)
            return null;
        if (MathSyntax.Call(item.Definition, out string command, out var arguments)
            && (command.Equals("Point", StringComparison.OrdinalIgnoreCase)
                || command.Equals("PointOnObject", StringComparison.OrdinalIgnoreCase)
                || command.Equals("PointIn", StringComparison.OrdinalIgnoreCase))
            && arguments.Length > 0)
            return arguments[0].Trim();
        return null;
    }

    public static bool IsRegionPoint(ConstructionObject item)
        => MathSyntax.Call(item.Definition, out string command, out _) && command.Equals("PointIn", StringComparison.OrdinalIgnoreCase);

    public static string DynamicPointDriver(ConstructionObject item)
        => MathSyntax.Call(item.Definition, out string command, out var args) && command.Equals("DynamicCoordinates", StringComparison.OrdinalIgnoreCase)
            && args.Length is 3 or 4 && MathSyntax.Identifier(args[0]) ? args[0] : null;

    public bool MovePoint(ConstructionEvaluation evaluation, string label, GeoVector position)
    {
        var item = State.Objects.FirstOrDefault(obj => obj.Label == label);
        if (!position.Finite || item is null || item.Fixed
            || evaluation.Values.GetValueOrDefault(label) is not { Kind: GeometryKind.Point, Defined: true } value) return false;
        if (DynamicPointDriver(item) is { } driver)
        {
            item = State.Objects.FirstOrDefault(obj => obj.Label == driver);
            if (item is null || item.Fixed || evaluation.Values.GetValueOrDefault(driver)
                is not { Kind: GeometryKind.Point, Defined: true } driverValue) return false;
            label = driver;
            value = driverValue;
        }
        string path = AttachedPath(item, value);
        string definition;
        if (path is null)
        {
            if (!IsFreePoint(item)) return false;
            bool spatial = MathSyntax.Split(item.Definition.Trim()[1..^1]).Length == 3 || position.Z != 0;
            definition = $"({ComputerAlgebra.Number(position.X)},{ComputerAlgebra.Number(position.Y)}"
                + (spatial ? $",{ComputerAlgebra.Number(position.Z)})" : ")");
        }
        else if (IsRegionPoint(item))
        {
            if (!GeometryPath.TryGetRegionDefinition(path, value.AttachmentTarget, position, out definition)) return false;
        }
        else
        {
            if (!GeometryPath.TryGetParameter(value.AttachmentTarget, position, out double parameter)) return false;
            definition = $"PointOnObject({path},{ComputerAlgebra.Number(parameter)})";
        }
        Update(label, current => current with { Definition = definition });
        return true;
    }
    public static bool IsAttachablePath(GeometryValue value)
        => value.Kind is GeometryKind.Line or GeometryKind.Ray or GeometryKind.Segment or GeometryKind.Circle
            or GeometryKind.Function or GeometryKind.Curve or GeometryKind.Conic or GeometryKind.Polygon or GeometryKind.Region;

    public void AttachPoint(ConstructionEvaluation evaluation, string label, string target, bool inside)
    {
        var item = State.Objects.FirstOrDefault(candidate => candidate.Label == label);
        if (item is null || item.Fixed || !IsFreePoint(item) || !evaluation.Values.TryGetValue(label, out var point)
            || !point.Defined || point.Kind != GeometryKind.Point)
            throw new FormatException("请选择可移动的自由点。");
        if (!evaluation.Values.TryGetValue(target, out var constraint) || !constraint.Defined)
            throw new FormatException("未找到附着对象。");
        if (ConstructionKernel.DependsOn(State, target, label))
            throw new FormatException("此对象依赖当前点，无法建立附着。");

        string definition;
        if (inside)
        {
            if (!GeometryPath.TryGetRegionDefinition(target, constraint, point.Origin, out definition))
                throw new FormatException("请选择圆、椭圆、多边形或平面。");
        }
        else
        {
            if (!IsAttachablePath(constraint) || !GeometryPath.TryGetParameter(constraint, point.Origin, out double parameter))
                throw new FormatException("无法计算该点在对象路径上的位置。");
            definition = $"PointOnObject({target},{ComputerAlgebra.Number(parameter)})";
        }
        Update(label, current => current with { Definition = definition });
    }

    public void DetachPoint(ConstructionEvaluation evaluation, string label)
    {
        var item = State.Objects.FirstOrDefault(candidate => candidate.Label == label);
        if (item is null || item.Fixed || !evaluation.Values.TryGetValue(label, out var point) || AttachedPath(item, point) is null)
            throw new FormatException("请选择可移动的附着点。");

        var position = point.Origin;
        string coordinates = ComputerAlgebra.Number(position.X) + "," + ComputerAlgebra.Number(position.Y);
        if (position.Z != 0) coordinates += "," + ComputerAlgebra.Number(position.Z);
        Update(label, current => current with { Definition = $"({coordinates})" });
    }
    public static async Task SaveAsync(string path, ConstructionSnapshot state, CancellationToken token = default)
    {
        string temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try { await File.WriteAllTextAsync(temporary, JsonSerializer.Serialize(state), token); File.Move(temporary, path, true); }
        finally { if (File.Exists(temporary)) File.Delete(temporary); }
    }
    public static async Task<ConstructionSnapshot> OpenAsync(string path, CancellationToken token = default)
    {
        if (new FileInfo(path).Length > 8 * 1024 * 1024) throw new FormatException("构造文件超过 8 MiB。");
        var state = JsonSerializer.Deserialize<ConstructionSnapshot>(await File.ReadAllTextAsync(path, token)) ?? throw new FormatException("构造文件为空。");
        Validate(state);
        ValidateImageContents(state);
        return state;
    }

    internal static void ValidateImageContents(ConstructionSnapshot state)
    {
        foreach (var image in state.Objects.Select(item => item.Image).OfType<ConstructionImage>())
        {
            var actual = ConstructionImage.Read(image.Data);
            if (actual.Width != image.Width || actual.Height != image.Height || actual.MediaType != image.MediaType)
                throw new FormatException("图片元数据与内嵌文件不一致。");
        }
    }
}

public sealed class ConstructionKernel
{
    internal static IEnumerable<string> GetReferences(ConstructionSnapshot snapshot, ConstructionObject item, IEnumerable<string> names)
    {
        var labels = names as IReadOnlySet<string> ?? names.ToHashSet(StringComparer.Ordinal);
        string definition = SpreadsheetReferences.Expand(ConstructionDocument.ExpandTool(item.Definition, snapshot), labels);
        return GetReferences(snapshot, item.Label, definition, labels);
    }

    private static IEnumerable<string> GetReferences(ConstructionSnapshot snapshot, string label, string definition, IReadOnlySet<string> labels)
    {
        return Regex.Matches(DependencyText(definition), @"[\p{L}_][\p{L}\d_]*")
            .Select(match => match.Value).Concat(SpreadsheetReferences.LookupDependencies(definition, snapshot, label))
            .Where(labels.Contains).Distinct(StringComparer.Ordinal);
    }

    internal static IReadOnlySet<string> DependentObjects(ConstructionSnapshot snapshot, string label)
    {
        var names = snapshot.Objects.Select(item => item.Label).ToHashSet(StringComparer.Ordinal);
        var removed = new HashSet<string>(StringComparer.Ordinal);
        if (!names.Contains(label)) return removed;
        var dependents = new Dictionary<string, List<string>>(StringComparer.Ordinal);
        foreach (var item in snapshot.Objects)
        {
            foreach (string reference in GetReferences(snapshot, item, names))
            {
                if (!dependents.TryGetValue(reference, out var targets)) dependents[reference] = targets = new();
                targets.Add(item.Label);
            }
        }
        var pending = new Queue<string>();
        pending.Enqueue(label);
        while (pending.TryDequeue(out var current))
            if (removed.Add(current) && dependents.TryGetValue(current, out var targets))
                foreach (var target in targets) pending.Enqueue(target);
        return removed;
    }

    public static GeometryValue EvaluateExpression(ConstructionSnapshot snapshot, ConstructionEvaluation evaluation, string expression,
        CancellationToken token = default)
        => new GeometryEvaluator(snapshot, evaluation.Values, token).Evaluate(ConstructionDocument.ExpandTool(expression, snapshot));

    public static double[] FunctionValues(ConstructionSnapshot snapshot, ConstructionEvaluation evaluation, string label,
        IReadOnlyList<double> arguments, CancellationToken token = default)
    {
        if (!evaluation.Values.TryGetValue(label, out var value)) throw new FormatException("未找到函数 · " + label);
        var function = new GeometryEvaluator(snapshot, evaluation.Values, token).CompileFunction(value);
        var result = new double[arguments.Count];
        for (int index = 0; index < result.Length; index++)
        {
            token.ThrowIfCancellationRequested();
            try { result[index] = function(arguments[index]); }
            catch (ArithmeticException) { result[index] = double.NaN; }
        }
        return result;
    }

    public static IEnumerable<double> FunctionTableArguments(double first, double last, double step)
        => GeometryEvaluator.TableArguments(first, last, step);

    public static FunctionSample[] InspectFunction(ConstructionSnapshot snapshot, ConstructionEvaluation evaluation, string label,
        IReadOnlyList<double> arguments, CancellationToken token = default)
    {
        AngouriMath.MathS.Multithreading.SetLocalCancellationToken(token);
        return new GeometryEvaluator(snapshot, evaluation.Values, token).InspectFunction(evaluation.Values[label], arguments);
    }

    public static FunctionInterval InspectFunctionInterval(ConstructionSnapshot snapshot, ConstructionEvaluation evaluation, string label,
        double minimum, double maximum, CancellationToken token = default)
    {
        AngouriMath.MathS.Multithreading.SetLocalCancellationToken(token);
        return new GeometryEvaluator(snapshot, evaluation.Values, token).InspectInterval(evaluation.Values[label], minimum, maximum);
    }

    public static bool DependsOn(ConstructionSnapshot snapshot, string label, string target)
    {
        var definitions = snapshot.Objects.ToDictionary(item => item.Label, StringComparer.Ordinal);
        var names = definitions.Keys.ToHashSet(StringComparer.Ordinal);
        var pending = new Stack<string>();
        var visited = new HashSet<string>(StringComparer.Ordinal);
        pending.Push(label);
        while (pending.TryPop(out string current))
        {
            if (current == target) return true;
            if (!visited.Add(current) || !definitions.TryGetValue(current, out var definition)) continue;
            foreach (string dependency in GetReferences(snapshot, definition, names)) pending.Push(dependency);
        }
        return false;
    }

    private static string DependencyText(string definition)
    {
        definition = Regex.Replace(definition, "\"(?:\\\\.|[^\"\\\\])*\"", "\"\"");
        if (!MathSyntax.Call(definition, out var command, out var arguments)) return definition;
        var args = arguments.ToArray();
        void Bind(int variableIndex, int expressions)
        {
            if (variableIndex >= args.Length) return;
            string variable = args[variableIndex].Trim();
            if (!MathSyntax.Identifier(variable)) return;
            for (int i = 0; i < Math.Min(expressions, args.Length); i++)
                args[i] = Regex.Replace(args[i], @"\b" + Regex.Escape(variable) + @"\b(?!\s*\()", "0");
            args[variableIndex] = "";
        }
        switch (command.ToLowerInvariant())
        {
            case "function": case "casvalue": Bind(1,1); break;
            case "lineequation": case "conicequation" when args.Length > 0: args[0] = Regex.Replace(args[0], @"\b[xy]\b", "0"); break;
            case "derivative": case "diff": Bind(1,1); break;
            case "limit" or "limitabove" or "limitbelow" when args.Length == 3: Bind(1,1); break;
            case "taylorpolynomial" when args.Length == 4: Bind(1,1); break;
            case "implicitderivative" when args.Length == 3: Bind(1,1); Bind(2,1); break;
            case "polynomial" or "coefficients" or "degree" when args.Length == 2: Bind(1,1); break;
            case "integral": case "integrate":
                if (args.Length == 2 || args.Length == 4 && args[3] is not ("true" or "false")) Bind(1,1);
                break;
            case "curve": Bind(args.Length >= 6 ? 3 : 2,args.Length >= 6 ? 3 : 2); break;
            case "surface" when args.Length >= 9: Bind(3,3); Bind(6,3); break;
            case "surface" when args.Length > 0: args[0] = Regex.Replace(args[0], @"\b[xy]\b", "0"); break;
            case "surfacefunction" when args.Length == 3:
                Bind(1,1); Bind(2,1); break;
            case "sequence" when args.Length >= 4: Bind(1,1); break;
            case "iteration" or "iterationlist" when args.Length >= 4:
                for (int index = 1; index < args.Length - 2; index++) Bind(index, 1);
                break;
            case "trianglecurve" when args.Length == 4:
                args[3] = Regex.Replace(args[3], @"\b[A-Cxy]\b", "0");
                break;
            case "countif" or "keepif" when args.Length == 3: Bind(1, 1); break;
            case "product" when args.Length == 4: Bind(1,1); break;
            case "zip": for (int i = 1; i < args.Length; i += 2) Bind(i,1); break;
        }
        return "(" + string.Join(',', args) + ")";
    }
    public static string ResolveExpression(ConstructionSnapshot state, ConstructionEvaluation evaluation, string expression,
        CancellationToken token = default, string boundVariable = "")
    {
        AngouriMath.MathS.Multithreading.SetLocalCancellationToken(token);
        return new GeometryEvaluator(state, evaluation.Values, token).ExpandAlgebra(expression, boundVariable);
    }
    private sealed record Plan(string SourceDefinition, string Definition, string[] Dependencies, bool ViewDependent, bool SamplingDependent,
        bool UsesCellLookup);
    private sealed record Cache(Plan Plan, (double XMin, double XMax, double YMin, double YMax)? ViewBounds,
        bool Interactive, bool Fixed, GeometryValue[] Dependencies, GeometryValue Value);
    private Dictionary<string, Plan> _plans = new(StringComparer.Ordinal);
    private Dictionary<string, Cache> _cache = new(StringComparer.Ordinal);
    private string _toolSignature;
    private List<string> _order;
    private HashSet<string> _cyclic;

    public static bool HasViewDependentObjects(ConstructionSnapshot snapshot)
        => snapshot.Objects.Any(item => UsesView(ConstructionDocument.ExpandTool(item.Definition, snapshot)));

    public ConstructionEvaluation Evaluate(ConstructionSnapshot snapshot, CancellationToken token = default, bool interactive = false)
    {
        AngouriMath.MathS.Multithreading.SetLocalCancellationToken(token);
        ConstructionDocument.Validate(snapshot);
        var watch = Stopwatch.StartNew();
        var definitions = snapshot.Objects.ToDictionary(item => item.Label);
        var names = definitions.Keys.ToHashSet(StringComparer.Ordinal);
        var toolSignature = string.Join("\n", snapshot.Tools.Select(tool =>
            tool.Name + "|" + string.Join(",", tool.Inputs) + "|" + tool.Definition));
        bool toolsChanged = !string.Equals(toolSignature, _toolSignature, StringComparison.Ordinal);
        bool labelsChanged = definitions.Count != _plans.Count || definitions.Keys.Any(label => !_plans.ContainsKey(label));
        bool graphChanged = labelsChanged;
        var plans = new Dictionary<string, Plan>(definitions.Count, StringComparer.Ordinal);
        foreach (var item in snapshot.Objects)
        {
            token.ThrowIfCancellationRequested();
            _plans.TryGetValue(item.Label, out var cachedPlan);
            if (!toolsChanged && !labelsChanged && cachedPlan is { UsesCellLookup: false }
                && string.Equals(cachedPlan.SourceDefinition, item.Definition, StringComparison.Ordinal))
            {
                plans.Add(item.Label, cachedPlan);
                continue;
            }

            string definition = SpreadsheetReferences.Expand(ConstructionDocument.ExpandTool(item.Definition, snapshot), definitions.Keys);
            var dependencies = GetReferences(snapshot, item.Label, definition, names).ToArray();
            graphChanged |= cachedPlan is null || !dependencies.SequenceEqual(cachedPlan.Dependencies, StringComparer.Ordinal);
            plans.Add(item.Label, new(item.Definition, definition, dependencies, UsesView(definition), UsesSampling(definition),
                SpreadsheetReferences.UsesCellLookup(definition)));
        }

        var order = graphChanged || _order is null ? TopologicalOrder(snapshot.Objects, plans, token) : _order;
        var values = new Dictionary<string, GeometryValue>(definitions.Count, StringComparer.Ordinal);
        var nextCache = new Dictionary<string, Cache>(definitions.Count, StringComparer.Ordinal);
        var cyclic = graphChanged || _cyclic is null ? FindCycles(order, plans) : _cyclic;
        var viewBounds = (snapshot.XMin, snapshot.XMax, snapshot.YMin, snapshot.YMax);
        int evaluated = 0;
        var evaluator = new GeometryEvaluator(snapshot, values, token, interactive ? 128 : 512);
        foreach (string label in order)
        {
            token.ThrowIfCancellationRequested();
            if (watch.Elapsed > TimeSpan.FromSeconds(8))
                throw new OperationCanceledException("构造计算超时，请减小采样范围。", token);
            var plan = plans[label];
            (double, double, double, double)? relevantView = plan.ViewDependent ? viewBounds : null;
            bool coarse = interactive && plan.SamplingDependent;
            GeometryValue[] dependencyValues;
            GeometryValue value;
            if (cyclic.Contains(label))
            {
                dependencyValues = Array.Empty<GeometryValue>();
                value = new() { Kind = GeometryKind.Text, Error = "构造依赖存在循环 · " + label, Display = "未定义" };
            }
            else if (_cache.TryGetValue(label, out var cached)
                && (ReferenceEquals(cached.Plan, plan) || (cached.Plan.Definition == plan.Definition
                    && cached.Plan.Dependencies.SequenceEqual(plan.Dependencies, StringComparer.Ordinal)))
                && cached.Fixed == definitions[label].Fixed
                && cached.ViewBounds == relevantView
                && (!cached.Interactive || coarse)
                && SameReferences(cached.Dependencies, plan.Dependencies, values))
            {
                values[label] = cached.Value;
                nextCache[label] = cached;
                continue;
            }
            else
            {
                dependencyValues = plan.Dependencies.Select(name => values[name]).ToArray();
                var invalid = dependencyValues.FirstOrDefault(dependency => !dependency.Defined);
                if (invalid is not null && !plan.UsesCellLookup
                    && !Regex.IsMatch(plan.Definition, @"\bIsDefined\s*[\[(]", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant))
                    value = new() { Kind = GeometryKind.Text, Error = "依赖对象未定义 · " + invalid.Error, Display = "未定义" };
                else
                {
                    try { value = evaluator.Evaluate(plan.Definition); }
                    catch (Exception ex) when (ex is not OperationCanceledException)
                    { value = new() { Kind = GeometryKind.Text, Error = ex.GetBaseException().Message, Display = "未定义" }; }
                    evaluated++;
                }
            }
            values[label] = value;
            nextCache[label] = new(plan, relevantView, coarse, definitions[label].Fixed, dependencyValues, value);
        }
        Dictionary<string, bool> visibility = null;
        HashSet<string> hidden = null;
        foreach (var item in snapshot.Objects)
        {
            if (item.VisibilityCondition.Length == 0) continue;
            token.ThrowIfCancellationRequested();
            visibility ??= new(StringComparer.Ordinal);
            if (!visibility.TryGetValue(item.VisibilityCondition, out bool visible))
            {
                try { visible = evaluator.Condition(item.VisibilityCondition); }
                catch (Exception ex) when (ex is not OperationCanceledException) { visible = false; }
                visibility.Add(item.VisibilityCondition, visible);
            }
            if (!visible) (hidden ??= new(StringComparer.Ordinal)).Add(item.Label);
        }

        _cache = nextCache;
        _plans = plans;
        _toolSignature = toolSignature;
        _order = order;
        _cyclic = cyclic;
        return new(values, evaluated, watch.Elapsed) { ConditionallyHidden = hidden };
    }

    private static bool SameReferences(
        IReadOnlyList<GeometryValue> cached, IReadOnlyList<string> dependencies, IReadOnlyDictionary<string, GeometryValue> values)
    {
        if (cached.Count != dependencies.Count) return false;
        for (int index = 0; index < dependencies.Count; index++)
            if (!ReferenceEquals(cached[index], values[dependencies[index]])) return false;
        return true;
    }

    private static bool UsesView(string definition)
    {
        if (MathSyntax.Call(definition, out string command, out _))
            return command.ToLowerInvariant() is "function" or "slopefield" or "root" or "extremum"
                or "inflectionpoint" or "surface" or "surfacefunction" or "conic" or "conicequation" or "sum" or "locus" or "locusequation" or "fitpoly"
                or "infinitecylinder" or "infinitecone" or "cone" or "fitexp" or "fitgrowth" or "fitlog" or "fitpow"
                or "axisstepx" or "axisstepy" or "polynomial" or "completesquare" or "taylorpolynomial" or "voronoi" or "casvalue" or "trianglecurve" or "datafunction";
        return definition.IndexOfAny(['=', '<', '>']) >= 0
            || Regex.IsMatch(definition, @"(?<![\p{L}\d_])[xy](?![\p{L}\d_])");
    }

    private static bool UsesSampling(string definition)
    {
        if (MathSyntax.Call(definition, out string command, out _))
            return command.ToLowerInvariant() is "function" or "curve" or "polarcurve" or "slopefield" or "surface" or "surfacefunction"
                or "solveode" or "locus" or "locusequation" or "envelope" or "revolve" or "sphere" or "cylinder" or "cone" or "infinitecylinder" or "infinitecone" or "side"
                or "conic" or "conicequation" or "ellipse" or "hyperbola" or "parabola" or "sum" or "fitpoly" or "fitexp" or "fitgrowth" or "fitlog" or "fitpow"
                or "length" or "root" or "extremum" or "inflectionpoint" or "constructionoutput" or "intersect" or "intersectpath"
                or "spline" or "uppersum" or "lowersum" or "casvalue" or "trianglecurve" or "datafunction"
                or "integral" or "integrate" or "integralarea" or "integralbetween" or "derivative" or "diff" or "curvederivative" or "parametricderivative";
        return definition.IndexOfAny(['=', '<', '>']) >= 0
            || Regex.IsMatch(definition, @"(?<![\p{L}\d_])[xy](?![\p{L}\d_])");
    }

    private static List<string> TopologicalOrder(
        IReadOnlyList<ConstructionObject> objects, IReadOnlyDictionary<string, Plan> plans, CancellationToken token)
    {
        var state = new Dictionary<string, byte>(objects.Count, StringComparer.Ordinal);
        var order = new List<string>(objects.Count);
        foreach (var item in objects)
        {
            if (state.ContainsKey(item.Label)) continue;
            var stack = new List<(string Label, int NextDependency)> { (item.Label, 0) };
            state[item.Label] = 1;
            while (stack.Count > 0)
            {
                token.ThrowIfCancellationRequested();
                int last = stack.Count - 1;
                var frame = stack[last];
                var dependencies = plans[frame.Label].Dependencies;
                if (frame.NextDependency < dependencies.Length)
                {
                    string dependency = dependencies[frame.NextDependency];
                    stack[last] = (frame.Label, frame.NextDependency + 1);
                    if (!state.TryGetValue(dependency, out byte dependencyState))
                    {
                        state[dependency] = 1;
                        stack.Add((dependency, 0));
                    }
                    else if (dependencyState == 1)
                    {
                        // Keep the cycle in the dependency graph so each member can surface an error.
                    }
                    continue;
                }
                state[frame.Label] = 2;
                order.Add(frame.Label);
                stack.RemoveAt(last);
            }
        }
        return order;
    }

    private static HashSet<string> FindCycles(IReadOnlyList<string> order, IReadOnlyDictionary<string, Plan> plans)
    {
        var state = new Dictionary<string, byte>(order.Count, StringComparer.Ordinal);
        var cycles = new HashSet<string>(StringComparer.Ordinal);
        foreach (string root in order)
        {
            if (state.ContainsKey(root)) continue;
            var stack = new List<(string Label, int NextDependency)> { (root, 0) };
            state[root] = 1;
            while (stack.Count > 0)
            {
                int last = stack.Count - 1;
                var frame = stack[last];
                var dependencies = plans[frame.Label].Dependencies;
                if (frame.NextDependency < dependencies.Length)
                {
                    string dependency = dependencies[frame.NextDependency];
                    stack[last] = (frame.Label, frame.NextDependency + 1);
                    if (!state.TryGetValue(dependency, out byte dependencyState))
                    {
                        state[dependency] = 1;
                        stack.Add((dependency, 0));
                    }
                    else if (dependencyState == 1)
                    {
                        int cycleStart = stack.FindIndex(entry => entry.Label == dependency);
                        for (int index = Math.Max(0, cycleStart); index < stack.Count; index++)
                            cycles.Add(stack[index].Label);
                    }
                    continue;
                }
                state[frame.Label] = 2;
                stack.RemoveAt(last);
            }
        }
        return cycles;
    }
}
