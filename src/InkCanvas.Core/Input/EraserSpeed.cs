using System.Numerics;

namespace InkCanvas.Core.Input;

public struct EraserSpeed
{
    private Vector2 _last;
    private uint _time;
    private float _speed;

    public EraserSpeed(Vector2 position, uint time)
    {
        _last = position;
        _time = time;
    }

    public float Update(Vector2 position, uint time, float baseRadius, float renderedRadius, float viewScale)
    {
        uint elapsed = unchecked(time - _time);
        if (elapsed == 0) return renderedRadius;
        float speed = Vector2.Distance(_last, position) * 1000 / elapsed;
        _last = position;
        _time = time;
        if (!float.IsFinite(speed)) return renderedRadius;
        float blend = 1 - MathF.Exp(-Math.Min(100, elapsed) / 52f);
        _speed += (Math.Min(speed, 5000) - _speed) * blend;
        float ramp = Math.Clamp(MathF.Log2(MathF.Max(1, _speed / 85)) / 3.8f, 0, 1);
        float target = baseRadius * (.75f + 1.05f * ramp);
        target = Math.Clamp(target, Math.Min(baseRadius, 8 / viewScale), Math.Max(baseRadius, 80 / viewScale));
        float duration = target > renderedRadius ? 38 : 96;
        return renderedRadius + (target - renderedRadius) * (1 - MathF.Exp(-Math.Min(100, elapsed) / duration));
    }
}
