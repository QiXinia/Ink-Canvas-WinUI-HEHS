using System.Numerics;
using InkCanvas.Core.Ink;
using InkCanvas.Platform.Windows;

namespace InkCanvas.Ink;

public sealed partial class InkController
{
    public readonly record struct LaserSample(Vector2 Position, long Time, bool StartsSegment);

    private const int LaserHoldMs = 420;
    private const int LaserFadeMs = 520;
    private readonly List<LaserSample> _laser = new(128);
    private uint? _laserPointer;
    public event Action LaserChanged;
    public IReadOnlyList<LaserSample> LaserTrail => _laser;

    public static float LaserOpacity(LaserSample sample, long now)
    {
        float progress = Math.Clamp((now - sample.Time - LaserHoldMs) / (float)LaserFadeMs, 0, 1);
        return (1 - progress) * (1 - progress);
    }

    private void BeginLaser(in OverlayPointer pointer)
    {
        if (_laserPointer.HasValue || pointer.Kind == OverlayPointerKind.Touch && (_palm.SuppressesTouch(pointer) || _palm.IsPalmContact(pointer))) return;
        _laserPointer = pointer.Id;
        AppendLaser(pointer, startsSegment: true);
    }

    private void AppendLaser(in OverlayPointer pointer, bool startsSegment = false)
    {
        if (_laserPointer != pointer.Id) return;
        var position = ToWorld(pointer);
        if (!float.IsFinite(position.X) || !float.IsFinite(position.Y)) return;
        long now = Environment.TickCount64;
        if (_laser.Count > 0 && now - _laser[^1].Time > 180) startsSegment = true;
        if (!startsSegment && _laser.Count > 0
            && Vector2.DistanceSquared(Vector2.Transform(_laser[^1].Position, ViewTransform), new(pointer.X, pointer.Y)) < 1.5f) return;
        if (_laser.Count == 128) _laser.RemoveAt(0);
        _laser.Add(new(position, now, startsSegment));
        LaserChanged?.Invoke();
    }

    public void AdvanceLaser()
    {
        if (_laser.Count == 0) return;
        long now = Environment.TickCount64;
        int expired = 0;
        while (expired < _laser.Count && now - _laser[expired].Time >= LaserHoldMs + LaserFadeMs) expired++;
        if (expired > 0) _laser.RemoveRange(0, expired);
        LaserChanged?.Invoke();
    }

    public void ClearLaser()
    {
        _laserPointer = null;
        if (_laser.Count == 0) return;
        _laser.Clear();
        LaserChanged?.Invoke();
    }
}
