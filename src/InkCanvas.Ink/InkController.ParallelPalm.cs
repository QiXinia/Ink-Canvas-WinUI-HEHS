using System.Numerics;
using InkCanvas.Core.Input;
using InkCanvas.Platform.Windows;

namespace InkCanvas.Ink;

public sealed partial class InkController
{
    private readonly Dictionary<uint, ParallelPalmContact> _otherPalms = new();
    private readonly record struct ParallelPalmContact(OverlayPointer Pointer, Vector2 Position, float Radius, bool Partial);

    private void StartAdditionalPalm(in OverlayPointer pointer, TouchDecision decision)
    {
        if (_otherPalms.Count >= 7) { _suppressedTouches.Add(pointer.Id); return; }
        var world = ToWorld(pointer);
        var palm = new ParallelPalmContact(pointer, world, GestureEraserRadius(decision), decision.Intent == TouchIntent.EraseByPoint);
        _otherPalms[pointer.Id] = palm;
        SuppressNearbyPalmContacts();
        using (Document.DeferNotifications())
        {
            RemovePalmDots(pointer);
            EraseParallel(palm, world);
        }
    }

    private bool MoveAdditionalPalm(in OverlayPointer pointer, bool finish = false, bool canceled = false)
    {
        if (!_otherPalms.TryGetValue(pointer.Id, out var palm)) return false;
        var world = ToWorld(pointer);
        if (!canceled && world != palm.Position)
        {
            if (palm.Partial && _palm.FilterContactNoise) palm = palm with { Radius = _palm.RefineEraserRadius(pointer, palm.Radius) };
            EraseParallel(palm, world);
        }
        if (finish)
        {
            _otherPalms.Remove(pointer.Id);
            _palm.OnUp(pointer);
        }
        else _otherPalms[pointer.Id] = palm with { Pointer = pointer, Position = world };
        return true;
    }

    private void EraseParallel(ParallelPalmContact palm, Vector2 end)
    {
        if (palm.Partial) EraseAreaSweep(palm.Position, end, palm.Radius);
        else EraseStrokeSweep(palm.Position, end, palm.Radius);
    }

    private bool PromoteNextPalm()
    {
        if (!_parallelPalmErase || _otherPalms.Count == 0) return false;
        var next = _otherPalms.First();
        _otherPalms.Remove(next.Key);
        _eraserPointerId = next.Key;
        _gestureEraseSurface = next.Value.Pointer.InputSurface;
        _gestureEraserRadius = next.Value.Radius;
        _lastEraserPoint = next.Value.Position;
        _partialEraseGesture = next.Value.Partial;
        UpdateEraserPreview(next.Value.Pointer);
        return true;
    }

    private void SuppressNearbyPalmContacts()
    {
        var nearby = _touches.Values.Where(touch => InPalmExclusion(touch)).ToArray();
        foreach (var touch in nearby)
        {
            _suppressedTouches.Add(touch.Id);
            DiscardCompetingInk(touch.Id);
        }
    }
}
