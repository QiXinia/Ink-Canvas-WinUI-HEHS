using System.Numerics;
using InkCanvas.Platform.Windows;

namespace InkCanvas.Ink;

public sealed partial class InkController
{
    public readonly record struct LaserSample(Vector2 Position, bool StartsSegment);

    private const int LaserHoldMs = 900;
    private const int LaserFadeMs = 450;
    private readonly List<LaserSample> _laser = new(128);
    private uint? _laserPointer;
    private long? _laserReleasedAt;
    public event Action LaserChanged;
    public IReadOnlyList<LaserSample> LaserTrail => _laser;
    internal bool HasPendingLaserFade => _laserReleasedAt.HasValue;

    internal float GetLaserOpacity(long now)
    {
        if (_laserReleasedAt is not { } releasedAt) return 1;
        float progress = Math.Clamp((now - releasedAt - LaserHoldMs) / (float)LaserFadeMs, 0, 1);
        return 1 - progress * progress * (3 - 2 * progress);
    }

    private void BeginLaser(in OverlayPointer pointer)
    {
        if (_laserPointer.HasValue || pointer.Kind == OverlayPointerKind.Touch && (_palm.SuppressesTouch(pointer) || _palm.IsPalmContact(pointer))) return;
        var position = ToWorld(pointer);
        if (!float.IsFinite(position.X) || !float.IsFinite(position.Y)) return;
        if (GetLaserOpacity(Environment.TickCount64) <= 0) _laser.Clear();
        _laserReleasedAt = null;
        _laserPointer = pointer.Id;
        _laser.Add(new(position, StartsSegment: true));
        LaserChanged?.Invoke();
    }

    private void AppendLaser(in OverlayPointer pointer)
    {
        if (_laserPointer == pointer.Id && AddLaserSample(pointer))
            LaserChanged?.Invoke();
    }

    private bool AddLaserSample(in OverlayPointer pointer, float minDistanceSquared = 1.5f)
    {
        var position = ToWorld(pointer);
        if (!float.IsFinite(position.X) || !float.IsFinite(position.Y)) return false;
        if (Vector2.DistanceSquared(Vector2.Transform(_laser[^1].Position, ViewTransform),
            new(pointer.X, pointer.Y)) < minDistanceSquared) return false;
        _laser.Add(new(position, StartsSegment: false));
        return true;
    }

    private void EndLaser(in OverlayPointer pointer, bool canceled)
    {
        if (_laserPointer != pointer.Id) return;
        if (!canceled) AddLaserSample(pointer, minDistanceSquared: .01f);
        FinishLaserContact();
    }

    private void FinishLaserContact()
    {
        if (!_laserPointer.HasValue) return;
        _laserPointer = null;
        _laserReleasedAt = Environment.TickCount64;
        LaserChanged?.Invoke();
    }

    internal void AdvanceLaser()
    {
        if (_laserReleasedAt is not { } releasedAt) return;
        long elapsed = Environment.TickCount64 - releasedAt;
        if (elapsed < LaserHoldMs) return;
        if (elapsed >= LaserHoldMs + LaserFadeMs)
        {
            ClearLaser();
            return;
        }
        LaserChanged?.Invoke();
    }

    public void ClearLaser()
    {
        _laserPointer = null;
        _laserReleasedAt = null;
        if (_laser.Count == 0) return;
        _laser.Clear();
        LaserChanged?.Invoke();
    }
}
