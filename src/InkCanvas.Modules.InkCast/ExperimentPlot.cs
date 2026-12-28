using System.Globalization;
using System.Numerics;
using Microsoft.Graphics.Canvas;
using Microsoft.Graphics.Canvas.Text;
using Windows.Foundation;
using Windows.UI;

namespace InkCanvas.Modules.InkCast;

internal static class ExperimentPlot
{
    private static readonly Color[] LightLines = [Color.FromArgb(255, 0, 94, 177), Color.FromArgb(255, 171, 53, 41),
        Color.FromArgb(255, 0, 116, 92), Color.FromArgb(255, 115, 66, 142), Color.FromArgb(255, 133, 89, 0),
        Color.FromArgb(255, 100, 70, 43)];
    private static readonly Color[] DarkLines = [Color.FromArgb(255, 101, 183, 255), Color.FromArgb(255, 255, 151, 135),
        Color.FromArgb(255, 83, 206, 170), Color.FromArgb(255, 209, 169, 247), Color.FromArgb(255, 245, 197, 90),
        Color.FromArgb(255, 216, 184, 152)];

    internal static float MinimumHeight(int channels) => 78 + 92 * Math.Max(1, channels);

    internal static Rect Bounds(float width, float height, bool includeTitle = false)
    {
        float left = width < 480 ? 73 : 98;
        float top = includeTitle ? 56 : 8;
        return new(left, top, Math.Max(0, width - left - 18), Math.Max(0, height - top - 61));
    }

    internal static void Draw(CanvasDrawingSession canvas, ExperimentPlotModel model, float width, float height, bool dark, bool includeTitle)
    {
        if (model.Frame is not { } frame || model.Visible.IsEmpty) return;
        var bounds = Bounds(width, height, includeTitle);
        if (bounds.Width < 20 || bounds.Height < frame.Channels.Length * 45) return;
        float left = (float)bounds.Left, right = (float)bounds.Right;
        Color foreground = dark ? Microsoft.UI.Colors.WhiteSmoke : Microsoft.UI.Colors.Black;
        Color grid = dark ? Color.FromArgb(255, 89, 93, 103) : Color.FromArgb(255, 205, 213, 227);
        Color surface = dark ? Color.FromArgb(255, 34, 38, 47) : Color.FromArgb(255, 245, 247, 251);
        Color marker = dark ? Color.FromArgb(255, 213, 222, 237) : Color.FromArgb(255, 62, 74, 95);
        var colors = dark ? DarkLines : LightLines;
        using var label = new CanvasTextFormat
        {
            FontSize = 13, WordWrapping = CanvasWordWrapping.NoWrap,
            TrimmingGranularity = CanvasTextTrimmingGranularity.Character,
        };
        if (includeTitle)
        {
            using var heading = new CanvasTextFormat
            {
                FontSize = 24, WordWrapping = CanvasWordWrapping.NoWrap,
                TrimmingGranularity = CanvasTextTrimmingGranularity.Character,
            };
            canvas.DrawText(frame.Title, 16, 14, width - 32, 36, foreground, heading);
        }

        int ticks = bounds.Width >= 650 ? 4 : 2;
        float laneHeight = (float)bounds.Height / frame.Channels.Length;
        for (int channelIndex = 0; channelIndex < frame.Channels.Length; channelIndex++)
        {
            var channel = frame.Channels[channelIndex];
            var color = colors[channelIndex];
            var vertical = model.ChannelRange(channelIndex);
            float laneTop = (float)bounds.Top + channelIndex * laneHeight;
            float yTop = laneTop + 24, yBottom = laneTop + laneHeight - 7;
            canvas.FillRectangle(left, yTop, right - left, yBottom - yTop, surface);
            canvas.FillRectangle(left, laneTop + 7, 10, 9, color);
            label.HorizontalAlignment = CanvasHorizontalAlignment.Left;
            canvas.DrawText(ExperimentTable.AxisName(channel.Name, channel.Unit), left + 16, laneTop + 2,
                right - left - 16, 21, color, label);

            label.HorizontalAlignment = CanvasHorizontalAlignment.Right;
            canvas.DrawText(FormatTick(vertical.Max, vertical.Span), 2, yTop - 6, left - 9, 20, foreground, label);
            canvas.DrawText(FormatTick(vertical.Min, vertical.Span), 2, yBottom - 13, left - 9, 20, foreground, label);
            canvas.DrawLine(left, yTop, right, yTop, grid);
            canvas.DrawLine(left, (yTop + yBottom) * .5f, right, (yTop + yBottom) * .5f, grid);
            canvas.DrawLine(left, yBottom, right, yBottom, grid);
            for (int tick = 0; tick <= ticks; tick++)
            {
                float x = left + (right - left) * tick / ticks;
                canvas.DrawLine(x, yTop, x, yBottom, grid);
            }

            float X(int index) => left + (float)model.Range.Fraction(frame.X[index]) * (right - left);
            Vector2 Position(int index) => new(X(index), yBottom - (float)vertical.Fraction(channel.Values[index]) * (yBottom - yTop));
            if (model.Selected >= 0) canvas.DrawLine(X(model.Selected), yTop, X(model.Selected), yBottom, marker, 1.5f);
            int previous = -1;
            var plotted = model.PlotPoints(channelIndex, Math.Clamp((int)bounds.Width, 256, 1200));
            foreach (int index in plotted)
            {
                var point = Position(index);
                if (previous >= 0 && model.AreContiguous(previous, index)) canvas.DrawLine(Position(previous), point, color, 2);
                previous = index;
            }
            float radius = plotted.Length <= 64 ? 3 : 1.5f;
            foreach (int index in plotted) canvas.FillCircle(Position(index), radius, color);
            if (model.Selected >= 0)
            {
                var point = Position(model.Selected);
                canvas.FillCircle(point, 6, surface);
                canvas.DrawCircle(point, 5.5f, color, 2.5f);
            }
        }

        float xLabelY = (float)bounds.Bottom + 3;
        for (int tick = 0; tick <= ticks; tick++)
        {
            double fraction = (double)tick / ticks;
            float x = left + (float)(bounds.Width * fraction);
            float labelWidth = (float)bounds.Width / ticks;
            label.HorizontalAlignment = tick == 0 ? CanvasHorizontalAlignment.Left : tick == ticks
                ? CanvasHorizontalAlignment.Right : CanvasHorizontalAlignment.Center;
            float labelX = tick == 0 ? x : tick == ticks ? x - labelWidth : x - labelWidth * .5f;
            canvas.DrawText(FormatTick(model.Range.At(fraction), model.Range.Span / ticks), labelX,
                xLabelY, labelWidth, 20, foreground, label);
        }
        label.HorizontalAlignment = CanvasHorizontalAlignment.Center;
        canvas.DrawText(ExperimentTable.AxisName(frame.XName, frame.XUnit), left, xLabelY + 25,
            right - left, 22, foreground, label);
    }

    private static string FormatTick(double value, double interval)
    {
        if (interval <= 0) return value.ToString("R", CultureInfo.CurrentCulture);
        int digits = value == 0 ? 6 : Math.Clamp((int)Math.Floor(Math.Log10(Math.Abs(value)))
            - (int)Math.Floor(Math.Log10(interval)) + 2, 6, 17);
        return value.ToString($"G{digits}", CultureInfo.CurrentCulture);
    }
}
