using System.Diagnostics;

namespace InkCanvas.Ink.Rendering;

public static class InkRenderTelemetry
{
    public static event Action<InkController, double> Frame;

    public static long Begin() => Frame is null ? 0 : Stopwatch.GetTimestamp();

    public static void End(InkController controller, long start)
    {
        if (start != 0) Frame?.Invoke(controller, Stopwatch.GetElapsedTime(start).TotalMilliseconds);
    }
}
