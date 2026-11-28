using InkCanvas.Core.Ink;

namespace InkCanvas.Host.Contracts;

public interface IInteractionHintsHost
{
    bool SwitchToMouse(CanvasToolTarget target, IReadOnlyList<InkStroke> dots);
}
