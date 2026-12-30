using System.Diagnostics;
using Microsoft.UI.Dispatching;

namespace InkCanvas.Ink.Rendering;

/// <summary>Advances transient ink animations and input holds on the UI thread.</summary>
public sealed class DotAnimationClock : IDisposable
{
    private readonly InkController _controller;
    private readonly Action _render;
    private readonly DispatcherQueueTimer _timer;
    private long _lastTick;

    public DotAnimationClock(InkController controller, Action render)
    {
        _controller = controller;
        _render = render;
        _timer = DispatcherQueue.GetForCurrentThread().CreateTimer();
        _timer.Interval = TimeSpan.FromMilliseconds(8);
        _timer.Tick += (_, _) =>
        {
            long tick = Stopwatch.GetTimestamp();
            float elapsed = (float)Stopwatch.GetElapsedTime(_lastTick, tick).TotalMilliseconds;
            _lastTick = tick;
            _controller.AdvanceDotAnimations(elapsed);
            _controller.AdvanceMorphAnimations(elapsed);
            _controller.AdvanceShapeHold(elapsed);
            _controller.AdvanceLaser();
            _controller.AdvanceTouchReconnect();
        };
        _controller.DotAnimationChanged += OnChanged;
        _controller.MorphAnimationChanged += OnChanged;
        _controller.ShapeHoldChanged += UpdateTimer;
        _controller.LaserChanged += OnChanged;
        _controller.TouchLiftChanged += UpdateTimer;
    }

    private void OnChanged()
    {
        UpdateTimer();
        _render();
    }

    private void UpdateTimer()
    {
        if (_controller.DotAnimations.Count == 0 && _controller.MorphAnimations.Count == 0
            && !_controller.HasPendingShapeHold
            && !_controller.HasPendingLaserFade && !_controller.HasPendingTouchLift) _timer.Stop();
        else if (!_timer.IsRunning)
        {
            _lastTick = Stopwatch.GetTimestamp();
            _timer.Start();
        }
    }

    public void Dispose()
    {
        _timer.Stop();
        _controller.DotAnimationChanged -= OnChanged;
        _controller.MorphAnimationChanged -= OnChanged;
        _controller.ShapeHoldChanged -= UpdateTimer;
        _controller.LaserChanged -= OnChanged;
        _controller.TouchLiftChanged -= UpdateTimer;
        _controller.FlushTouchLift();
        _controller.FinishDotAnimations();
        _controller.FinishMorphAnimations();
        _controller.ClearLaser();
    }
}
