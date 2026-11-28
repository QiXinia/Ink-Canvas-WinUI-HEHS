using System.Globalization;
using System.Numerics;
using System.Runtime.CompilerServices;
using InkCanvas.AnalyticGeometry.Algebra;
using InkCanvas.AnalyticGeometry.Construction;
using InkCanvas.Core.Ink;
using InkCanvas.Core.Selection;
using InkCanvas.Ink;

namespace InkCanvas.Modules.AnalyticGeometry;

internal sealed class InlineConstructionEditing(GeometryDisplaySettings display) : IInlineShapeProvider
{
    private sealed record Cached(ShapeSource Source, SelectionFrame Frame, IInlineShapeEditor Editor);
    private readonly ConditionalWeakTable<InkStroke, Cached> _editors = new();

    public IInlineShapeEditor TryCreate(InkStroke stroke)
    {
        var source = stroke.ShapeSource;
        if (source?.Provider != ConstructionShapes.Provider) return null;
        var frame = stroke.ObjectFrame;
        if (_editors.TryGetValue(stroke, out var cached) && cached.Source == source && cached.Frame == frame)
            return cached.Editor;
        IInlineShapeEditor result = null;
        try
        {
            var state = ConstructionExport.Decode(source.Definition);
            var transform = Matrix3x2.CreateScale((float)(frame.Bounds.Width / ConstructionExport.Width),
                (float)(frame.Bounds.Height / ConstructionExport.Height)) * frame.Transform;
            if (state.Objects.Count <= 96 && Matrix3x2.Invert(transform, out var inverse))
            {
                var editor = new Editor(state, source.GroupId, transform, inverse, display);
                if (editor.Handles.Count > 0) result = editor;
            }
        }
        catch (Exception ex) when (ex is FormatException or IOException or InvalidOperationException or OperationCanceledException or ArgumentException) { }
        _editors.Remove(stroke);
        _editors.Add(stroke, new(source, frame, result));
        return result;
    }

    private sealed class Editor : IInlineShapeEditor
    {
        private readonly ConstructionSnapshot _state;
        private readonly Guid _group;
        private readonly Matrix3x2 _placement, _inverse;
        private readonly GeometryDisplaySettings _display;
        private readonly ConstructionKernel _kernel = new();
        private readonly ConstructionTextOutlines _outlines = new();
        private readonly object _computeGate = new();
        private readonly GeometryProjection _projection;
        private readonly (int Index, double Z, float? SliderY)[] _controls;
        private readonly InlineShapeHandle[] _handles;
        private readonly InlineShapeHandle[] _originalHandles;
        private bool _computedOnce;
        private const float SliderLeft = 28, SliderRight = 300;

        public Editor(ConstructionSnapshot state, Guid group, Matrix3x2 placement, Matrix3x2 inverse,
            GeometryDisplaySettings display)
        {
            _state = state; _group = group; _placement = placement; _inverse = inverse; _display = display;
            _projection = new(state, ConstructionExport.Width, ConstructionExport.Height);
            var controls = new List<(int, double, float?)>();
            var handles = new List<InlineShapeHandle>();
            int sliders = 0;
            for (int i = 0; i < state.Objects.Count && handles.Count < 40; i++)
            {
                var item = state.Objects[i];
                if (item.Fixed) continue;
                if (item.Visible && TryReadPoint(item.Definition, out var point))
                {
                    var local = _projection.Project(point);
                    if (!float.IsFinite(local.X + local.Y) || local.X < 0 || local.Y < 0
                        || local.X > ConstructionExport.Width || local.Y > ConstructionExport.Height) continue;
                    controls.Add((i, point.Z, null));
                    handles.Add(new(Vector2.Transform(local, placement), item.Label));
                }
                else if (item.ShowSlider && sliders < 5 && TryReadNumber(item.Definition, out double number))
                {
                    float y = (float)ConstructionExport.Height + 38 + sliders++ * 40;
                    controls.Add((i, 0, y));
                    handles.Add(Slider(item, number, y));
                }
            }
            _controls = controls.ToArray();
            _handles = handles.ToArray();
            _originalHandles = (InlineShapeHandle[])_handles.Clone();
        }

        private static bool TryReadPoint(string definition, out GeoVector point)
        {
            point = default;
            var text = definition.AsSpan().Trim();
            if (text.Length < 5 || text[0] != '(' || text[^1] != ')') return false;
            text = text[1..^1];
            Span<Range> components = stackalloc Range[4];
            int count = text.Split(components, ',');
            double z = 0;
            if (count is < 2 or > 3 || !TryReadNumber(text[components[0]], out double x) ||
                !TryReadNumber(text[components[1]], out double y) ||
                count == 3 && !TryReadNumber(text[components[2]], out z)) return false;
            point = new(x, y, z);
            return true;
        }

        private static bool TryReadNumber(ReadOnlySpan<char> text, out double value) =>
            double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out value) && double.IsFinite(value);

        public IReadOnlyList<InlineShapeHandle> Handles => _handles;
        public void ResetPreview() => _originalHandles.CopyTo(_handles, 0);
        public void ShowHandle(int handleIndex, InlineShapeHandle handle) => _handles[handleIndex] = handle;

        public Task<InlineShapeUpdate> MoveAsync(int handleIndex, Vector2 position, bool preview, CancellationToken token)
        {
            var typography = _display.Typography;
            return Task.Run(() =>
            {
                lock (_computeGate)
                {
                    if (token.IsCancellationRequested) return null;
                    return Move(handleIndex, position, preview, typography, token);
                }
            }, token);
        }

        private InlineShapeUpdate Move(int handleIndex, Vector2 position, bool preview, ConstructionTypography typography,
            CancellationToken token)
        {
            try
            {
                var control = _controls[handleIndex];
                var item = _state.Objects[control.Index];
                Vector2 local = Vector2.Transform(position, _inverse);
                string definition;
                double newValue = 0;
                Vector2 newPoint = default;
                if (control.SliderY is not null)
                {
                    double ratio = Math.Clamp((local.X - SliderLeft) / (SliderRight - SliderLeft), 0, 1);
                    double value = item.SliderMin + ratio * (item.SliderMax - item.SliderMin);
                    newValue = Math.Clamp(item.SliderMin + Math.Round((value - item.SliderMin) / item.SliderStep)
                        * item.SliderStep, item.SliderMin, item.SliderMax);
                    definition = ComputerAlgebra.Number(newValue);
                }
                else
                {
                    newPoint = new(Math.Clamp(local.X, 0, (float)ConstructionExport.Width),
                        Math.Clamp(local.Y, 0, (float)ConstructionExport.Height));
                    var point = _projection.Unproject(newPoint, control.Z);
                    definition = _state.ThreeDimensional
                        ? $"({ComputerAlgebra.Number(point.X)},{ComputerAlgebra.Number(point.Y)},{ComputerAlgebra.Number(point.Z)})"
                        : $"({ComputerAlgebra.Number(point.X)},{ComputerAlgebra.Number(point.Y)})";
                }
                var snapshot = _state with { Objects = new(_state.Objects) };
                snapshot.Objects[control.Index] = item with { Definition = definition };
                using var deadline = CancellationTokenSource.CreateLinkedTokenSource(token);
                deadline.CancelAfter(TimeSpan.FromMilliseconds(preview ? _computedOnce ? 65 : 320 : 440));
                var evaluation = _kernel.Evaluate(snapshot, deadline.Token, interactive: preview);
                deadline.Token.ThrowIfCancellationRequested();
                var strokes = ConstructionShapes.Create(snapshot, evaluation, _placement, typography, _outlines, _group,
                    encodeDefinition: !preview, token: deadline.Token);
                _computedOnce = true;
                return strokes.Count == 0 ? null : new(strokes, control.SliderY is float y ? Slider(item, newValue, y)
                    : new(Vector2.Transform(newPoint, _placement), item.Label));
            }
            catch (Exception ex) when (ex is FormatException or ArgumentException or InvalidOperationException
                or OperationCanceledException or System.Runtime.InteropServices.COMException) { return null; }
        }

        private InlineShapeHandle Slider(ConstructionObject item, double number, float y)
        {
            float x = SliderLeft + (SliderRight - SliderLeft) * (float)Math.Clamp(
                (number - item.SliderMin) / (item.SliderMax - item.SliderMin), 0, 1);
            return new(Vector2.Transform(new(x, y), _placement), $"{item.Label} = {number:G4}",
                Vector2.Transform(new(SliderLeft, y), _placement), Vector2.Transform(new(SliderRight, y), _placement));
        }
    }
}
