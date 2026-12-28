using InkCanvas.Core.Presentation;

namespace InkCanvas.Modules.InkCast;

internal readonly record struct ExperimentAxis(double Min, double Max)
{
    internal double Span => Max - Min;
    internal bool Contains(double value) => value >= Min && value <= Max;
    internal double At(double fraction) => Min + fraction * Span;
    internal double Fraction(double value) => (value - Min) / Span;

    internal static ExperimentAxis From(double min, double max)
    {
        if (max > min) return new(min, max);
        double padding = Math.Max(.01, (Math.BitIncrement(min) - min) * 16);
        return new(min - padding, max + padding);
    }
}

internal sealed class ExperimentPlotModel
{
    private double _minimumSpan;
    private int[] _visible = [];

    internal ExperimentFrame Frame { get; private set; }
    internal ExperimentAxis Range { get; private set; }
    internal ExperimentAxis FullRange { get; private set; }
    internal int Selected { get; private set; } = -1;
    internal ReadOnlySpan<int> Visible => _visible;
    internal bool CanZoomIn => Frame is not null && Range.Span > _minimumSpan * 1.001;
    internal bool IsZoomed => Frame is not null && Range != FullRange;

    internal void Show(ExperimentFrame frame)
    {
        Frame = frame;
        double min = frame.X.Min(), max = frame.X.Max();
        FullRange = ExperimentAxis.From(min, max);
        double precision = Math.Max(Math.BitIncrement(max) - max, min - Math.BitDecrement(min));
        _minimumSpan = min == max ? FullRange.Span : Math.Min(FullRange.Span, Math.Max(FullRange.Span / 1024, precision * 16));
        Selected = -1;
        Restore();
    }

    internal void Clear()
    {
        Frame = null;
        FullRange = Range = default;
        _minimumSpan = 0;
        _visible = [];
        Selected = -1;
    }

    internal void Restore()
    {
        if (Frame is null) return;
        Range = FullRange;
        UpdateVisible();
    }

    internal bool Zoom(bool inward)
    {
        if (inward ? !CanZoomIn : !IsZoomed) return false;
        double width = Math.Clamp(Range.Span * (inward ? .5 : 2), _minimumSpan, FullRange.Span);
        if (width >= FullRange.Span)
        {
            Restore();
            return true;
        }

        int anchor = Selected >= 0 ? Selected : Nearest(Range.At(.5));
        double x = Frame.X[anchor];
        double min = Math.Clamp(x - width * .5, FullRange.Min, FullRange.Max - width);
        Range = new(Math.Min(min, x), Math.Max(Math.Min(FullRange.Max, min + width), x));
        UpdateVisible();
        return true;
    }

    internal bool SelectAt(double fraction) => _visible.Length != 0 && double.IsFinite(fraction)
        && Select(Nearest(Range.At(Math.Clamp(fraction, 0, 1))));

    internal bool Step(int direction)
    {
        if (_visible.Length == 0) return false;
        int current = Array.IndexOf(_visible, Selected);
        if (current < 0) return Select(direction < 0 ? _visible[^1] : _visible[0]);
        return Select(_visible[Math.Clamp(current + direction, 0, _visible.Length - 1)]);
    }

    internal bool SelectEdge(bool last) => _visible.Length != 0 && Select(last ? _visible[^1] : _visible[0]);

    internal bool ClearSelection() => Select(-1);

    internal ExperimentAxis ChannelRange(int channel)
    {
        double[] values = Frame.Channels[channel].Values;
        double min = values[_visible[0]], max = min;
        foreach (int index in _visible.AsSpan(1))
        {
            min = Math.Min(min, values[index]);
            max = Math.Max(max, values[index]);
        }
        return ExperimentAxis.From(min, max);
    }

    internal int[] PlotPoints(int channel, int budget)
    {
        if (_visible.Length <= budget) return _visible;
        // Retain both extrema and both ends of each bucket in acquisition order.
        // Source arrays remain available for sample inspection, statistics, and CSV.
        int buckets = Math.Max(1, budget / 4);
        int bucketSize = (_visible.Length + buckets - 1) / buckets;
        var result = new List<int>(budget);
        double[] values = Frame.Channels[channel].Values;
        Span<int> candidates = stackalloc int[4];
        for (int begin = 0; begin < _visible.Length; begin += bucketSize)
        {
            int end = Math.Min(begin + bucketSize, _visible.Length);
            int min = _visible[begin], max = min;
            for (int i = begin + 1; i < end; i++)
            {
                int index = _visible[i];
                if (values[index] < values[min]) min = index;
                if (values[index] > values[max]) max = index;
            }
            candidates[0] = _visible[begin];
            candidates[1] = min;
            candidates[2] = max;
            candidates[3] = _visible[end - 1];
            candidates.Sort();
            foreach (int candidate in candidates)
                if (result.Count == 0 || result[^1] != candidate) result.Add(candidate);
        }
        return result.ToArray();
    }

    internal bool AreContiguous(int left, int right) => right == left + 1
        || Array.BinarySearch(_visible, right) - Array.BinarySearch(_visible, left) == right - left;

    private bool Select(int index)
    {
        if (Selected == index) return false;
        Selected = index;
        return true;
    }

    private int Nearest(double value)
    {
        int nearest = _visible[0];
        double distance = Math.Abs(Frame.X[nearest] - value);
        foreach (int index in _visible.AsSpan(1))
        {
            double next = Math.Abs(Frame.X[index] - value);
            if (next >= distance) continue;
            nearest = index;
            distance = next;
        }
        return nearest;
    }

    private void UpdateVisible()
    {
        _visible = Enumerable.Range(0, Frame.X.Length).Where(index => Range.Contains(Frame.X[index])).ToArray();
        if (Selected >= 0 && !Range.Contains(Frame.X[Selected])) Selected = -1;
    }
}
