using InkCanvas.Core.Ink;
using InkCanvas.Host.Contracts;

namespace InkCanvas.Modules.AnalyticGeometry;

public sealed class MathInkHandwritingPadProvider : IMathInkHandwritingPadProvider
{
    public IMathInkHandwritingPad Create() => new MathInkHandwritingPad(new HandwritingInput());

    private sealed class MathInkHandwritingPad(HandwritingInput input) : IMathInkHandwritingPad
    {
        public Microsoft.UI.Xaml.FrameworkElement View => input;
        public IReadOnlyList<InkStroke> Strokes => input.Controller.Document.Strokes
            .Where(stroke => stroke.Points.Count > 0).ToArray();
        public string RecognitionSuggestion => input.LastRecognition?.Expression;

        public void SetPickerOwner(Func<nint> owner) => input.PickerOwner = owner;
        public void Clear() => input.ClearAll();
        public void Dispose() => input.Dispose();
    }
}
