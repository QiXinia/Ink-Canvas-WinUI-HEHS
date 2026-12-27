using InkCanvas.Core.Ink;
using InkCanvas.Ink;
using InkCanvas.Platform.Windows;
using Windows.Devices.Haptics;
using Windows.Devices.Input;
using Windows.Foundation.Metadata;

namespace InkCanvas.Modules.Stylus;

internal sealed class PenHapticFeedback : IDisposable
{
    private readonly Dictionary<(InkController Controller, uint Id), SimpleHapticsController> _active = new();
    private readonly bool _available = ApiInformation.IsPropertyPresent("Windows.Devices.Input.PenDevice", "SimpleHapticsController");

    public bool IsAvailable => _available;
    public bool HasActiveFeedback => _active.Count > 0;

    public void OnPointer(InkPointerInput input, bool enabled)
    {
        var key = (input.Controller, input.Pointer.Id);
        if (input.Phase is InkPointerPhase.Up or InkPointerPhase.Canceled or InkPointerPhase.Exit)
        {
            if (_active.Remove(key, out var previous)) Stop(previous);
            return;
        }
        if (!OperatingSystem.IsWindowsVersionAtLeast(10, 0, 22000) || !_available || !enabled
            || input.Phase != InkPointerPhase.Down || input.Pointer.Kind != OverlayPointerKind.Pen) return;
        var controller = input.Controller;
        ushort waveform = controller.Tool switch
        {
            InkTool.Highlighter => KnownSimpleHapticsControllerWaveforms.MarkerContinuous,
            InkTool.Eraser => KnownSimpleHapticsControllerWaveforms.EraserContinuous,
            InkTool.Pen when controller.CurrentAttributes.EffectiveTaper is TaperKind.Calligraphy or TaperKind.InkWash
                => KnownSimpleHapticsControllerWaveforms.BrushContinuous,
            InkTool.Pen or InkTool.Shape => KnownSimpleHapticsControllerWaveforms.InkContinuous,
            _ => 0
        };
        if (waveform == 0) return;
        try
        {
            var haptics = (input.Pointer.PenDevice ?? PenDevice.GetFromPointerId(input.Pointer.Id))?.SimpleHapticsController;
            if (haptics is null) return;
            ushort defaultWaveform = KnownSimpleHapticsControllerWaveforms.InkContinuous;
            var supported = haptics.SupportedFeedback.FirstOrDefault(item => item.Waveform == waveform)
                ?? haptics.SupportedFeedback.FirstOrDefault(item => item.Waveform == defaultWaveform);
            if (supported is null) return;
            if (_active.Remove(key, out var previous)) Stop(previous);
            haptics.SendHapticFeedback(supported);
            _active.Add(key, haptics);
        }
        catch (Exception ex) when (ex is System.Runtime.InteropServices.COMException or NotSupportedException or ArgumentException) { }
    }

    public void Pulse(InkController controller, in OverlayPointer pointer, InkPenFeedback type)
    {
        if (!_available || !OperatingSystem.IsWindowsVersionAtLeast(10, 0, 22000)) return;
        try
        {
            var key = (controller, pointer.Id);
            var haptics = _active.GetValueOrDefault(key)
                ?? (pointer.PenDevice ?? PenDevice.GetFromPointerId(pointer.Id))?.SimpleHapticsController;
            if (haptics is null) return;
            ushort waveform = type == InkPenFeedback.Success ? KnownSimpleHapticsControllerWaveforms.Success
                : KnownSimpleHapticsControllerWaveforms.Click;
            var feedback = haptics.SupportedFeedback.FirstOrDefault(item => item.Waveform == waveform);
            if (feedback is null) return;
            if (type == InkPenFeedback.Success && _active.Remove(key)) Stop(haptics);
            haptics.SendHapticFeedback(feedback);
        }
        catch (Exception ex) when (ex is System.Runtime.InteropServices.COMException or NotSupportedException or ArgumentException) { }
    }

    public bool Owns(InkController controller) => _active.Keys.Any(key => ReferenceEquals(key.Controller, controller));

    public void Dispose()
    {
        foreach (var haptics in _active.Values) Stop(haptics);
        _active.Clear();
    }

    private static void Stop(SimpleHapticsController haptics)
    {
        try { haptics.StopFeedback(); }
        catch (Exception ex) when (ex is System.Runtime.InteropServices.COMException or NotSupportedException) { }
    }
}
