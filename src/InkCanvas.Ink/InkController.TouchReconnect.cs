using System.Numerics;
using InkCanvas.Core.Input;
using InkCanvas.Platform.Windows;

namespace InkCanvas.Ink;

public sealed partial class InkController
{
    private const uint ReconnectMilliseconds = 100;
    private (OverlayPointer Pointer, long Deadline, bool Palm)? _pendingTouchLift;
    public bool ReconnectTouchEnabled { get; set; }
    public bool HasPendingTouchLift => _pendingTouchLift.HasValue;
    public event Action TouchLiftChanged;

    private bool DeferTouchLift(in OverlayPointer pointer)
    {
        if (!ReconnectTouchEnabled || pointer.Kind != OverlayPointerKind.Touch || Tool is not (InkTool.Pen or InkTool.Highlighter)
            || _pendingTouchLift.HasValue || Playback is not null) return false;
        bool palm = _erasing && _gestureEraseSurface == pointer.InputSurface && _eraserPointerId == pointer.Id;
        if (palm && _otherPalms.Count > 0) return false;
        if (!palm && (_erasing || _touches.Count != 1 || _heldShapes.ContainsKey(pointer.Id) || !TryRecentDirection(pointer.Id, out _, out _)))
            return false;
        _pendingTouchLift = (pointer, Environment.TickCount64 + ReconnectMilliseconds, palm);
        _touches.Remove(pointer.Id);
        _palm.OnUp(pointer);
        _palmProbeStart.Remove(pointer.Id);
        TouchLiftChanged?.Invoke();
        return true;
    }

    private bool ContinueTouch(in OverlayPointer pointer)
    {
        if (_pendingTouchLift is not { } pending) return false;
        var previous = pending.Pointer;
        uint gap = unchecked(pointer.TimeMs - previous.TimeMs);
        if (pointer.Kind != OverlayPointerKind.Touch || pointer.InputSurface != previous.InputSurface
            || gap > ReconnectMilliseconds || Environment.TickCount64 >= pending.Deadline
            || !AcceptReconnect(pointer, previous, gap, pending.Palm))
        {
            FlushTouchLift();
            return false;
        }
        _pendingTouchLift = null;
        if (pending.Palm)
        {
            _palm.OnDown(pointer);
            _eraserPointerId = pointer.Id;
            _palmProbeStart[pointer.Id] = pointer.TimeMs;
        }
        else if (_live.Remove(previous.Id, out var stroke))
        {
            _live[pointer.Id] = stroke;
            if (_strokeStartTimes.Remove(previous.Id, out uint time)) _strokeStartTimes[pointer.Id] = time;
            _lineEndpoints.Remove(previous.Id);
            RemoveShapeHold(previous.Id);
            _touches[pointer.Id] = pointer;
        }
        TouchLiftChanged?.Invoke();
        OnPointerMoveCore(pointer);
        return true;
    }

    private bool AcceptReconnect(in OverlayPointer pointer, in OverlayPointer previous, uint gap, bool palm)
    {
        var movement = new Vector2(pointer.X - previous.X, pointer.Y - previous.Y);
        float distance = movement.Length();
        if (!float.IsFinite(distance)) return false;
        if (palm)
            return distance <= 36 && _palm.ClassifyPalm(pointer).Intent is TouchIntent.EraseByPoint or TouchIntent.EraseByStroke;
        if (_palm.SuppressesTouch(pointer) || EffectivePalmMode != PalmTouchMode.Off && _palm.IsPalmContact(pointer)
            || !TryRecentDirection(previous.Id, out var direction, out float speed)) return false;
        if (distance <= 4) return true;
        float expected = speed * Math.Max(12, gap);
        return distance <= Math.Clamp(expected * 2.5f, 8, 44)
            && distance >= expected * .25f && Vector2.Dot(direction, movement) >= .82f * distance;
    }

    private bool TryRecentDirection(uint id, out Vector2 direction, out float speed)
    {
        direction = default;
        speed = 0;
        if (!_live.TryGetValue(id, out var stroke) || stroke.Count < 3) return false;
        var last = stroke.Points[^1];
        var first = stroke.Points[^3];
        float elapsed = last.TimeMs - first.TimeMs;
        if (elapsed is <= 0 or > 80) return false;
        var delta = Vector2.TransformNormal(last.Position - first.Position, ViewTransform);
        float distance = delta.Length();
        if (distance < 4 || !float.IsFinite(distance)) return false;
        direction = delta / distance;
        speed = distance / elapsed;
        return true;
    }

    public void AdvanceTouchReconnect()
    {
        if (_pendingTouchLift is { Deadline: var deadline } && Environment.TickCount64 >= deadline) FlushTouchLift();
    }

    public void FlushTouchLift()
    {
        if (_pendingTouchLift is not { Pointer: var pointer }) return;
        _pendingTouchLift = null;
        OnPointerUpCore(pointer, canceled: false);
        TouchLiftChanged?.Invoke();
    }
}
