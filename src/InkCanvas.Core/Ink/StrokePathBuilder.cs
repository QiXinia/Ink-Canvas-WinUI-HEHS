using System.Numerics;

namespace InkCanvas.Core.Ink;

/// <summary>Freehand stroke path builder modes modeled after Rnote's <c>PenPathMode</c>.</summary>
public enum StrokePathMode
{
    Simple = 0,
    Curved = 1,
    Modeled = 2,
}

internal readonly record struct RawStrokeSample(
    float X, float Y, float Pressure, float TimeMs, bool HasPressure, float TiltX, float TiltY);

/// <summary>
/// Causal freehand path builder implementing Rnote's Curved (Catmull-Rom cubic Bezier)
/// and Modeled (spring-damper physics) modes.
/// </summary>
internal sealed class StrokePathBuilder
{
    // Rnote MODELER_PARAMS: 120 Hz minimum output rate, bounded end-of-stroke convergence.
    private const float MaxStepSeconds = 1f / 120f;
    private const float StoppingDistance = 0.05f;
    private const int MaxEndIterations = 20;
    private const int MaxOutputsPerCall = 200;
    private const float SpringStiffness = 2200f;
    private const float SpringDamping = 94f; // ~critical damping: 2 * sqrt(2200 * 1) ≈ 93.8

    private readonly StrokePathMode _mode;
    private readonly List<RawStrokeSample> _buffer = new(8);
    private bool _initialized;

    // Modeled state
    private Vector2 _pos, _velocity, _target;
    private float _pressure, _tiltX, _tiltY, _timeMs;
    private float _targetPressure, _targetTiltX, _targetTiltY;
    private bool _hasPressure;

    public StrokePathBuilder(StrokePathMode mode) => _mode = mode;

    public void Add(RawStrokeSample sample, Action<RawStrokeSample> emit)
    {
        if (_mode == StrokePathMode.Curved) AddCurved(sample, emit);
        else if (_mode == StrokePathMode.Modeled) AddModeled(sample, emit);
        else emit(sample);
    }

    public void Flush(Action<RawStrokeSample> emit)
    {
        if (!_initialized) return;
        if (_mode == StrokePathMode.Curved) FlushCurved(emit);
        else if (_mode == StrokePathMode.Modeled) FlushModeled(emit);
        _buffer.Clear();
        _initialized = false;
    }

    private void AddCurved(RawStrokeSample sample, Action<RawStrokeSample> emit)
    {
        if (!_initialized)
        {
            _initialized = true;
            _buffer.Add(sample);
            emit(sample);
            return;
        }

        // Skip exact duplicate coordinates unless pen pressure changed meaningfully at stationary nib.
        var last = _buffer[^1];
        if (MathF.Abs(sample.X - last.X) < 1e-4f && MathF.Abs(sample.Y - last.Y) < 1e-4f
            && MathF.Abs(sample.Pressure - last.Pressure) < 0.03f)
            return;

        _buffer.Add(sample);
        if (_buffer.Count == 3)
        {
            // Ghost start point mirrored from p0 across p1 for the opening segment (p0 -> p1).
            var p0 = _buffer[0];
            var p1 = _buffer[1];
            var p2 = _buffer[2];
            var ghost = new Vector2(2f * p0.X - p1.X, 2f * p0.Y - p1.Y);
            EmitCatmullRomSegment(ghost, p0, p1, p2, emit);
        }
        else if (_buffer.Count >= 4)
        {
            EmitCatmullRomSegment(
                new Vector2(_buffer[0].X, _buffer[0].Y),
                _buffer[1],
                _buffer[2],
                _buffer[3],
                emit);
            _buffer.RemoveAt(0);
        }
    }

    private void FlushCurved(Action<RawStrokeSample> emit)
    {
        if (_buffer.Count == 2)
        {
            emit(_buffer[1]);
        }
        else if (_buffer.Count >= 3)
        {
            // Close the trailing segment (buffer[^2] -> buffer[^1]) using a mirrored ghost end point.
            var pPrev = _buffer[^3];
            var pStart = _buffer[^2];
            var pEnd = _buffer[^1];
            var ghost = new Vector2(2f * pEnd.X - pStart.X, 2f * pEnd.Y - pStart.Y);
            EmitCatmullRomSegment(
                new Vector2(pPrev.X, pPrev.Y),
                pStart,
                pEnd,
                new RawStrokeSample(ghost.X, ghost.Y, pEnd.Pressure, pEnd.TimeMs, pEnd.HasPressure, pEnd.TiltX, pEnd.TiltY),
                emit);
        }
    }

    private static void EmitCatmullRomSegment(
        Vector2 p0, RawStrokeSample s1, RawStrokeSample s2, RawStrokeSample s3,
        Action<RawStrokeSample> emit)
    {
        var p1 = new Vector2(s1.X, s1.Y);
        var p2 = new Vector2(s2.X, s2.Y);
        var p3 = new Vector2(s3.X, s3.Y);

        var chord = Vector2.Distance(p1, p2);
        if (chord < 1e-4f || !float.IsFinite(chord))
        {
            emit(s2);
            return;
        }

        // Centripetal Catmull-Rom (alpha = 0.5) converted to cubic Bezier control points
        // to avoid cusps and overshooting on sharp turns with uneven sample spacing.
        float d01 = MathF.Sqrt(MathF.Max(1e-4f, Vector2.Distance(p0, p1)));
        float d12 = MathF.Sqrt(MathF.Max(1e-4f, chord));
        float d23 = MathF.Sqrt(MathF.Max(1e-4f, Vector2.Distance(p2, p3)));

        var t1 = (p2 - p1) / d12 - (p2 - p0) / (d01 + d12) + (p1 - p0) / d01;
        var t2 = (p2 - p1) / d12 - (p3 - p1) / (d12 + d23) + (p3 - p2) / d23;
        float scale = d12 / 3f;
        var cp1 = p1 + t1 * scale;
        var cp2 = p2 - t2 * scale;

        // Guard against overshooting loops on sharp turns / sparse events.
        float maxHandle = chord * 0.65f;
        var h1 = cp1 - p1;
        if (h1.LengthSquared() > maxHandle * maxHandle)
            cp1 = p1 + Vector2.Normalize(h1) * maxHandle;
        var h2 = cp2 - p2;
        if (h2.LengthSquared() > maxHandle * maxHandle)
            cp2 = p2 + Vector2.Normalize(h2) * maxHandle;

        float curvature = Vector2.Distance(cp1, Vector2.Lerp(p1, p2, 1f / 3f))
            + Vector2.Distance(cp2, Vector2.Lerp(p1, p2, 2f / 3f));
        int steps = Math.Clamp((int)MathF.Ceiling((chord + curvature * 0.5f) / 3f), 1, 10);

        for (int i = 1; i <= steps; i++)
        {
            float t = i / (float)steps;
            var pos = EvalCubic(p1, cp1, cp2, p2, t);
            float pressure = s1.Pressure + (s2.Pressure - s1.Pressure) * t;
            float time = s1.TimeMs + (s2.TimeMs - s1.TimeMs) * t;
            float tiltX = s1.TiltX + (s2.TiltX - s1.TiltX) * t;
            float tiltY = s1.TiltY + (s2.TiltY - s1.TiltY) * t;
            emit(new RawStrokeSample(pos.X, pos.Y, pressure, time, s1.HasPressure || s2.HasPressure, tiltX, tiltY));
        }
    }

    private static Vector2 EvalCubic(Vector2 p0, Vector2 p1, Vector2 p2, Vector2 p3, float t)
    {
        float u = 1f - t;
        float uu = u * u;
        float tt = t * t;
        return uu * u * p0 + 3f * uu * t * p1 + 3f * u * tt * p2 + tt * t * p3;
    }

    private void AddModeled(RawStrokeSample sample, Action<RawStrokeSample> emit)
    {
        var inputPos = new Vector2(sample.X, sample.Y);
        if (!_initialized)
        {
            ResetModeled(sample, inputPos);
            emit(sample);
            return;
        }

        float dtMs = sample.TimeMs - _timeMs;
        if (!float.IsFinite(dtMs) || dtMs < 0f) return;
        if (dtMs == 0f && Vector2.DistanceSquared(inputPos, _target) < 1e-4f) return;

        // Restart cleanly on huge time jumps or runaway coordinates.
        float dtSec = dtMs / 1000f;
        if (dtSec > 0.5f)
        {
            ResetModeled(sample, inputPos);
            emit(sample);
            return;
        }

        int steps = dtSec <= 0f ? 1 : (int)MathF.Ceiling(dtSec / MaxStepSeconds);
        if (steps > MaxOutputsPerCall)
        {
            ResetModeled(sample, inputPos);
            emit(sample);
            return;
        }

        var prevTarget = _target;
        var prevTime = _timeMs;
        var prevTargetPressure = _targetPressure;
        var prevTargetTiltX = _targetTiltX;
        var prevTargetTiltY = _targetTiltY;
        float subDt = dtSec > 0f ? dtSec / steps : MaxStepSeconds;
        float attrAlpha = 1f - MathF.Exp(-subDt / 0.014f);

        for (int i = 1; i <= steps; i++)
        {
            float frac = i / (float)steps;
            _target = Vector2.Lerp(prevTarget, inputPos, frac);
            _timeMs = prevTime + (sample.TimeMs - prevTime) * frac;
            StepSpring(subDt);

            float targetPressure = prevTargetPressure + (sample.Pressure - prevTargetPressure) * frac;
            float targetTiltX = prevTargetTiltX + (sample.TiltX - prevTargetTiltX) * frac;
            float targetTiltY = prevTargetTiltY + (sample.TiltY - prevTargetTiltY) * frac;
            _pressure += attrAlpha * (targetPressure - _pressure);
            _tiltX += attrAlpha * (targetTiltX - _tiltX);
            _tiltY += attrAlpha * (targetTiltY - _tiltY);
            _hasPressure |= sample.HasPressure;

            emit(new RawStrokeSample(_pos.X, _pos.Y, _pressure, _timeMs, _hasPressure, _tiltX, _tiltY));
        }

        _target = inputPos;
        _targetPressure = sample.Pressure;
        _targetTiltX = sample.TiltX;
        _targetTiltY = sample.TiltY;
    }

    private void FlushModeled(Action<RawStrokeSample> emit)
    {
        float attrAlpha = 1f - MathF.Exp(-MaxStepSeconds / 0.014f);
        for (int i = 0; i < MaxEndIterations; i++)
        {
            if (Vector2.Distance(_pos, _target) <= StoppingDistance) break;
            _timeMs += MaxStepSeconds * 1000f;
            StepSpring(MaxStepSeconds);
            _pressure += attrAlpha * (_targetPressure - _pressure);
            _tiltX += attrAlpha * (_targetTiltX - _tiltX);
            _tiltY += attrAlpha * (_targetTiltY - _tiltY);
            emit(new RawStrokeSample(_pos.X, _pos.Y, _pressure, _timeMs, _hasPressure, _tiltX, _tiltY));
        }

        if (Vector2.DistanceSquared(_pos, _target) > 1e-4f
            || MathF.Abs(_pressure - _targetPressure) > 1e-3f
            || MathF.Abs(_tiltX - _targetTiltX) > 1e-2f
            || MathF.Abs(_tiltY - _targetTiltY) > 1e-2f)
        {
            _pos = _target;
            _pressure = _targetPressure;
            _tiltX = _targetTiltX;
            _tiltY = _targetTiltY;
            emit(new RawStrokeSample(_pos.X, _pos.Y, _pressure, _timeMs, _hasPressure, _tiltX, _tiltY));
        }
    }

    private void ResetModeled(RawStrokeSample sample, Vector2 pos)
    {
        _initialized = true;
        _pos = _target = pos;
        _velocity = Vector2.Zero;
        _pressure = _targetPressure = sample.Pressure;
        _tiltX = _targetTiltX = sample.TiltX;
        _tiltY = _targetTiltY = sample.TiltY;
        _timeMs = sample.TimeMs;
        _hasPressure = sample.HasPressure;
    }

    private void StepSpring(float dt)
    {
        // Semi-implicit Euler integration for unconditional stability at 120+ Hz.
        var accel = SpringStiffness * (_target - _pos) - SpringDamping * _velocity;
        _velocity += accel * dt;
        _pos += _velocity * dt;
    }
}
