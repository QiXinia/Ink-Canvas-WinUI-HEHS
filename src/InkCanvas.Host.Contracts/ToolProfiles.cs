using InkCanvas.Core.Settings;

namespace InkCanvas.Host.Contracts;

public sealed record ToolProfile(CanvasSettings Canvas, GestureSettings Gesture, InkToShapeSettings Recognition);

public interface IToolProfilesHost
{
    ToolProfile Capture();
    bool Apply(ToolProfile profile);
}
