using Microsoft.UI.Input;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Windows.System;

namespace InkCanvas.Controls.Controls;

/// <summary>A range control with one full-width hit target for both its track and thumb.</summary>
public sealed class TouchScrollBar : RangeBase
{
    public const double LaneSize = 44;
    public static readonly DependencyProperty ViewportSizeProperty = DependencyProperty.Register(
        nameof(ViewportSize), typeof(double), typeof(TouchScrollBar), new PropertyMetadata(0d));
    public static readonly DependencyProperty OrientationProperty = DependencyProperty.Register(
        nameof(Orientation), typeof(Orientation), typeof(TouchScrollBar), new PropertyMetadata(Orientation.Vertical));
    private const double Inset = 4;
    private Border _track, _thumb;
    private readonly TranslateTransform _thumbOffset = new();
    private Pointer _pointer;
    private double _grabOffset;
    private bool _pointerOver;
    public double ViewportSize { get => (double)GetValue(ViewportSizeProperty); set => SetValue(ViewportSizeProperty, value); }
    public Orientation Orientation { get => (Orientation)GetValue(OrientationProperty); set => SetValue(OrientationProperty, value); }

    public bool IsAdjusting => _pointer is not null;
    public Func<bool> CanAdjust { get; set; }
    public event Action AdjustmentStarted;
    public event Action AdjustmentCompleted;

    public TouchScrollBar()
    {
        DefaultStyleKey = typeof(TouchScrollBar);
        SizeChanged += (_, _) => UpdateThumb();
        ValueChanged += (_, _) => MoveThumb();
        RegisterPropertyChangedCallback(MaximumProperty, (_, _) => UpdateThumb());
        RegisterPropertyChangedCallback(MinimumProperty, (_, _) => UpdateThumb());
        RegisterPropertyChangedCallback(ViewportSizeProperty, (_, _) => UpdateThumb());
        RegisterPropertyChangedCallback(OrientationProperty, (_, _) => UpdateThumb());
        RegisterPropertyChangedCallback(FlowDirectionProperty, (_, _) => MoveThumb());
        IsEnabledChanged += (_, _) =>
        {
            if (!IsEnabled) CancelAdjustment();
            UpdateThumb();
        };
        Unloaded += (_, _) => CancelAdjustment();
    }

    private bool IsVertical => Orientation == Orientation.Vertical;
    private double TrackLength => Math.Max(0, (IsVertical ? ActualHeight : ActualWidth) - 2 * Inset);
    private double ThumbLength => Math.Min(TrackLength,
        Math.Max(LaneSize, TrackLength * ViewportSize / Math.Max(1, ViewportSize + Maximum - Minimum)));
    private bool IsReversed => !IsVertical && FlowDirection == FlowDirection.RightToLeft;

    protected override void OnApplyTemplate()
    {
        base.OnApplyTemplate();
        _track = GetTemplateChild("TouchTrack") as Border;
        _thumb = GetTemplateChild("TouchThumb") as Border;
        if (_thumb is not null) _thumb.RenderTransform = _thumbOffset;
        UpdateThumb();
    }

    protected override AutomationPeer OnCreateAutomationPeer() => new ScrollBarPeer(this);

    private sealed class ScrollBarPeer(TouchScrollBar bar) : RangeBaseAutomationPeer(bar)
    {
        protected override string GetClassNameCore() => nameof(TouchScrollBar);
        protected override AutomationControlType GetAutomationControlTypeCore() => AutomationControlType.ScrollBar;
        protected override AutomationOrientation GetOrientationCore() =>
            bar.IsVertical ? AutomationOrientation.Vertical : AutomationOrientation.Horizontal;
    }

    private double ThumbStart(double travel)
    {
        double fraction = Maximum > Minimum ? Normalize(Value) : 0;
        return Inset + travel * fraction;
    }

    private double Normalize(double value)
    {
        double fraction = (value - Minimum) / (Maximum - Minimum);
        return IsReversed ? 1 - fraction : fraction;
    }

    private void UpdateThumb()
    {
        if (_thumb is null || _track is null) return;
        bool vertical = IsVertical;
        double length = ThumbLength;
        double thick = IsAdjusting || _pointerOver ? 13 : 9;
        _thumb.Width = vertical ? thick : length;
        _thumb.Height = vertical ? length : thick;
        _thumb.HorizontalAlignment = vertical ? HorizontalAlignment.Center : HorizontalAlignment.Left;
        _thumb.VerticalAlignment = vertical ? VerticalAlignment.Top : VerticalAlignment.Center;
        _thumb.Opacity = IsEnabled ? (IsAdjusting || _pointerOver ? 1 : .82) : 0;
        _track.Width = vertical ? 4 : double.NaN;
        _track.Height = vertical ? double.NaN : 4;
        _track.Margin = vertical ? new Thickness(0, Inset, 0, Inset) : new Thickness(Inset, 0, Inset, 0);
        _track.HorizontalAlignment = vertical ? HorizontalAlignment.Center : HorizontalAlignment.Stretch;
        _track.VerticalAlignment = vertical ? VerticalAlignment.Stretch : VerticalAlignment.Center;
        _track.Opacity = IsEnabled ? .27 : .11;

        MoveThumb();
    }

    private void MoveThumb()
    {
        double start = ThumbStart(Math.Max(0, TrackLength - ThumbLength));
        _thumbOffset.X = IsVertical ? 0 : start;
        _thumbOffset.Y = IsVertical ? start : 0;
    }

    protected override void OnPointerPressed(PointerRoutedEventArgs args)
    {
        var point = args.GetCurrentPoint(this);
        if (!IsEnabled || Maximum <= Minimum || IsAdjusting || CanAdjust?.Invoke() == false ||
            point.PointerDeviceType == PointerDeviceType.Mouse && !point.Properties.IsLeftButtonPressed ||
            !CapturePointer(args.Pointer)) return;
        AdjustmentStarted?.Invoke();
        _pointer = args.Pointer;
        double coordinate = IsVertical ? point.Position.Y : point.Position.X;
        double length = ThumbLength;
        double start = ThumbStart(Math.Max(0, TrackLength - length));
        _grabOffset = coordinate >= start && coordinate <= start + length ? coordinate - start : length / 2;
        UpdateThumb();
        Adjust(coordinate);
        args.Handled = true;
    }

    protected override void OnPointerMoved(PointerRoutedEventArgs args)
    {
        if (_pointer?.PointerId != args.Pointer.PointerId) return;
        var position = args.GetCurrentPoint(this).Position;
        Adjust(IsVertical ? position.Y : position.X);
        args.Handled = true;
    }

    protected override void OnPointerReleased(PointerRoutedEventArgs args)
    {
        if (_pointer?.PointerId != args.Pointer.PointerId) return;
        var position = args.GetCurrentPoint(this).Position;
        Adjust(IsVertical ? position.Y : position.X);
        CancelAdjustment();
        args.Handled = true;
    }

    protected override void OnPointerCanceled(PointerRoutedEventArgs args)
    {
        if (_pointer?.PointerId == args.Pointer.PointerId) CancelAdjustment();
    }

    protected override void OnPointerCaptureLost(PointerRoutedEventArgs args)
    {
        if (_pointer?.PointerId == args.Pointer.PointerId) CancelAdjustment();
    }

    protected override void OnPointerEntered(PointerRoutedEventArgs args) { _pointerOver = true; UpdateThumb(); }
    protected override void OnPointerExited(PointerRoutedEventArgs args) { _pointerOver = false; UpdateThumb(); }

    protected override void OnKeyDown(KeyRoutedEventArgs args)
    {
        double? next = args.Key switch
        {
            VirtualKey.Up when IsVertical => Value - SmallChange,
            VirtualKey.Down when IsVertical => Value + SmallChange,
            VirtualKey.Left when !IsVertical => Value + (IsReversed ? SmallChange : -SmallChange),
            VirtualKey.Right when !IsVertical => Value + (IsReversed ? -SmallChange : SmallChange),
            VirtualKey.PageUp => Value - LargeChange,
            VirtualKey.PageDown => Value + LargeChange,
            VirtualKey.Home => Minimum,
            VirtualKey.End => Maximum,
            _ => null
        };
        if (next is not double value || CanAdjust?.Invoke() == false) { base.OnKeyDown(args); return; }
        Value = Math.Clamp(value, Minimum, Maximum);
        args.Handled = true;
    }

    public void CancelAdjustment()
    {
        if (_pointer is not { } pointer) return;
        _pointer = null;
        ReleasePointerCapture(pointer);
        UpdateThumb();
        AdjustmentCompleted?.Invoke();
    }

    private void Adjust(double coordinate)
    {
        double travel = TrackLength - ThumbLength;
        if (travel <= 0) return;
        double fraction = Math.Clamp((coordinate - Inset - _grabOffset) / travel, 0, 1);
        if (IsReversed) fraction = 1 - fraction;
        Value = Minimum + fraction * (Maximum - Minimum);
    }
}
