using System.Numerics;
using InkCanvas.AnalyticGeometry.Construction;
using Microsoft.Graphics.Canvas;
using Microsoft.UI.Xaml.Input;

namespace InkCanvas.Modules.AnalyticGeometry;

public sealed partial class ConstructionView
{
    private FunctionSample[] _probeSamples = [];
    private bool _probeProjections, _probeTangent, _probeCircle;
    private uint? _probePointer;
    private double _probeOffset;
    internal event Action<double> ProbeMoved;

    internal void SetFunctionProbe(FunctionSample[] samples, bool projections, bool tangent, bool circle)
    {
        _probeSamples = samples;
        _probeProjections = projections;
        _probeTangent = tangent;
        _probeCircle = circle;
        if (samples.Length == 0 && _probePointer.HasValue)
        {
            EndProbeDrag();
            ReleasePointerCaptures();
        }
        InvalidateOverlay();
    }

    private bool StartProbeDrag(PointerRoutedEventArgs args)
    {
        if (ConstructionToolActive || _state.ThreeDimensional || _probeSamples.Length == 0) return false;
        var sample = _probeSamples[_probeSamples.Length / 2];
        var center = Project(new(sample.X, sample.Y));
        if (!Valid(center) || Vector2.DistanceSquared(center, _pressed) > _pointHitRadius * _pointHitRadius) return false;
        _probeOffset = sample.X - _projection.Unproject(_pressed).X;
        CapturePointer(args.Pointer);
        _probePointer = args.Pointer.PointerId;
        ManipulationMode = ManipulationModes.None;
        args.Handled = true;
        return true;
    }

    private void MoveProbe(Vector2 pixel)
    {
        if (_projection is not null && !_state.ThreeDimensional)
            ProbeMoved?.Invoke(_projection.Unproject(pixel).X + _probeOffset);
    }

    private void EndProbeDrag()
    {
        if (!_probePointer.HasValue) return;
        _probePointer = null;
        ManipulationMode = ManipulationModes.TranslateX | ManipulationModes.TranslateY | ManipulationModes.Scale;
    }

    private void DrawFunctionProbe(CanvasDrawingSession draw)
    {
        if (_state.ThreeDimensional || _probeSamples.Length == 0) return;
        var sample = _probeSamples[_probeSamples.Length / 2];
        var center = Project(new(sample.X, sample.Y));
        var color = Microsoft.UI.Colors.IndianRed;
        if (Valid(center))
        {
            if (_probeProjections)
            {
                LineTo(center, Project(new(sample.X, 0)));
                LineTo(center, Project(new(0, sample.Y)));
            }
            if (_probeTangent && double.IsFinite(sample.Slope))
            {
                double scale = Math.Max(1, Math.Abs(sample.Slope));
                var direction = Vector2.Normalize(new Vector2((float)(1 / scale), (float)(-sample.Slope / scale)));
                float extent = (float)Math.Max(ActualWidth, ActualHeight) * 2;
                LineTo(center - direction * extent, center + direction * extent);
            }
            if (_probeCircle && double.IsFinite(sample.Curvature) && Math.Abs(sample.Curvature) > 1e-12)
            {
                var normal = new GeoVector(-sample.Slope, 1) / Math.Sqrt(1 + sample.Slope * sample.Slope);
                var circle = new GeoVector(sample.X, sample.Y) + normal / sample.Curvature;
                var origin = Project(circle);
                float radius = Vector2.Distance(origin, center);
                if (Valid(origin) && float.IsFinite(radius) && radius is > 0 and < 100000)
                    draw.DrawCircle(origin, radius, color, 1.5f);
            }
        }
        for (int index = 0; index < _probeSamples.Length; index++)
        {
            var item = _probeSamples[index];
            var point = Project(new(item.X, item.Y));
            if (!Valid(point)) continue;
            bool current = index == _probeSamples.Length / 2;
            draw.FillCircle(point, current ? 6.5f : 3.5f, current ? color : Microsoft.UI.Colors.CornflowerBlue);
        }

        void LineTo(Vector2 from, Vector2 to)
        {
            if (Valid(from) && Valid(to)) draw.DrawLine(from, to, color, 1.5f);
        }
    }
}
