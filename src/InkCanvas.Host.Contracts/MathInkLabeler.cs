namespace InkCanvas.Host.Contracts;

using InkCanvas.Core.Ink;
using Microsoft.UI.Xaml;

public interface IMathInkLabelerService
{
    void Open();
}

public interface IMathInkLabelerFactory
{
    IMathInkLabelerService Create(ICanvasToolsHost host, out IDisposable lifetime);
}

public interface IMathInkHandwritingPadProvider
{
    IMathInkHandwritingPad Create();
}

public interface IMathInkHandwritingPad : IDisposable
{
    FrameworkElement View { get; }
    IReadOnlyList<InkStroke> Strokes { get; }
    string RecognitionSuggestion { get; }
    void SetPickerOwner(Func<nint> owner);
    void Clear();
}
