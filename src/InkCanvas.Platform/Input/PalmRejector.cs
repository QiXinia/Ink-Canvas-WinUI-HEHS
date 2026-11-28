using InkCanvas.Core.Input;
using InkCanvas.Core.Settings;
using InkCanvas.Platform.Windows;

namespace InkCanvas.Platform.Input;

/// <summary>
/// Decides whether a touch contact is a palm/back-of-hand rather than a fingertip,
/// using the contact rectangle the digitizer reports.
/// <para>
/// Deliberately has <b>no visual side effect</b>. The WPF original dimmed the whole ink
/// layer to <c>Opacity = 0.1</c> while a palm was detected and restored it afterwards,
/// which produced a visible flash across all existing ink. Rejection here only affects
/// how input is routed.
/// </para>
/// </summary>
public sealed class PalmRejector
{
    /// <summary>Contact diameter (px) above which a touch is treated as a palm.</summary>
    public float PalmContactThreshold { get; set; } = 30f;

    /// <summary>A pen in range suppresses touch drawing entirely (hardware palm rejection).</summary>
    public bool PenHasPriority { get; set; } = true;

    private readonly Dictionary<uint, long> _activePens = new();
    private readonly HashSet<uint> _palms = new();
    private readonly Dictionary<uint, TouchIntent> _pendingPalms = new();
    private readonly Dictionary<uint, RadiusSamples> _radiusSamples = new();
    public bool FilterContactNoise { get; set; }

    private record struct RadiusSamples(float Older, float Previous)
    {
        public float Push(float value)
        {
            float middle = Math.Clamp(value, Math.Min(Older, Previous), Math.Max(Older, Previous));
            Older = Previous;
            Previous = value;
            return middle;
        }
    }

    public bool IsPenActive => _activePens.Count > 0;
    public bool SuppressesTouch(in OverlayPointer p)
        => p.Kind == OverlayPointerKind.Touch && PenHasPriority && _activePens.Values.Contains(p.InputSurface);

    public IReadOnlyCollection<uint> ActivePalms => _palms;

    public TouchDecision OnDown(in OverlayPointer p, bool isDrawingShape = false)
    {
        if (p.Kind == OverlayPointerKind.Pen) _activePens[p.Id] = p.InputSurface;
        _pendingPalms.Remove(p.Id);
        return RegisterPalm(p.Id, ClassifyPalm(p, isDrawingShape));
    }

    public void OnUp(in OverlayPointer p)
    {
        _activePens.Remove(p.Id);
        _palms.Remove(p.Id);
        _pendingPalms.Remove(p.Id);
        _radiusSamples.Remove(p.Id);
    }

    public TouchDecision OnMove(in OverlayPointer p, bool isDrawingShape = false)
    {
        if (p.Kind != OverlayPointerKind.Touch) return new(TouchIntent.Draw, 0);
        var decision = ClassifyPalm(p, isDrawingShape);
        if (FilterContactNoise && !_palms.Contains(p.Id))
        {
            bool matching = _pendingPalms.Remove(p.Id, out var previous) && previous == decision.Intent;
            if (decision.Intent is TouchIntent.EraseByPoint or TouchIntent.EraseByStroke && !matching)
            {
                _pendingPalms[p.Id] = decision.Intent;
                return new(TouchIntent.Draw, 0);
            }
        }
        return RegisterPalm(p.Id, decision);
    }

    private TouchDecision RegisterPalm(uint id, TouchDecision decision)
    {
        if (decision.Intent is TouchIntent.EraseByPoint or TouchIntent.EraseByStroke) _palms.Add(id);
        return decision;
    }

    public float RefineEraserRadius(in OverlayPointer pointer, float radius)
    {
        var decision = ClassifyPalm(pointer);
        if (decision.Intent != TouchIntent.EraseByPoint || decision.EraserDiameter <= 0) return radius;
        float sample = (float)decision.EraserDiameter * .5f;
        var samples = _radiusSamples.GetValueOrDefault(pointer.Id, new(radius, radius));
        float target = samples.Push(sample);
        _radiusSamples[pointer.Id] = samples;
        return Math.Abs(target - radius) <= Math.Max(.75f, radius * .04f)
            ? radius : radius + Math.Clamp((target - radius) * .4f, -radius * .25f, radius * .25f);
    }

    public bool IsPalmContact(in OverlayPointer p)
        => ClassifyPalm(p).Intent is TouchIntent.EraseByPoint or TouchIntent.EraseByStroke;

    /// <summary>
    /// Advanced settings driving the 1:1 special-screen classification. When null, the simple
    /// <see cref="PalmContactThreshold"/> behaviour above is used instead.
    /// </summary>
    public AdvancedSettings Advanced { get; set; }
    private static readonly AdvancedSettings DefaultAdvanced = new();

    /// <summary>Original <c>Settings.Startup.IsEnableNibMode</c>.</summary>
    public bool NibMode { get; set; }

    public bool ForceEraser { get; set; }

    public bool ForcePointEraser { get; set; } = true;

    /// <summary>Slideshow running, no ink yet, and finger slide control enabled.</summary>
    public bool PptGestureEligible { get; set; }

    /// <summary>
    /// Touch classification including QuadIR measurement and per-display calibration.
    /// </summary>
    public TouchDecision ClassifyContact(in OverlayPointer p, bool isDrawingShape = false)
    {
        var advanced = Advanced ?? DefaultAdvanced;
        double width = TouchContactClassifier.MeasureContactWidth(p.ContactWidth, p.ContactHeight, advanced.IsQuadIR);
        double threshold = 0;
        if (advanced.IsSpecialScreen && !string.IsNullOrEmpty(p.TouchDisplay.Device) && advanced.TouchCalibrations is { } profiles)
        {
            foreach (var profile in profiles)
            {
                if (profile?.Matches(p.TouchDisplay, NibMode, advanced.IsQuadIR) != true) continue;
                threshold = profile.PalmThreshold;
                break;
            }
        }
        return TouchContactClassifier.Classify(width, advanced, NibMode,
            ForceEraser, isDrawingShape, ForcePointEraser, PptGestureEligible, threshold);
    }

    public TouchDecision ClassifyPalm(in OverlayPointer p, bool isDrawingShape = false)
    {
        if (p.Kind != OverlayPointerKind.Touch) return new(TouchIntent.Draw, 0);
        if (FilterContactNoise && !TouchCalibration.TryMeasure(p.ContactWidth, p.ContactHeight, false, out _))
            return new(TouchIntent.Draw, 0);
        if (Advanced is null)
            return MathF.Max(p.ContactWidth, p.ContactHeight) >= PalmContactThreshold
                ? new(TouchIntent.EraseByPoint, 0) : new(TouchIntent.Draw, 0);
        var decision = ClassifyContact(p, isDrawingShape);
        if (FilterContactNoise && decision.Intent == TouchIntent.EraseByPoint)
            decision = decision with { EraserDiameter = double.IsFinite(decision.EraserDiameter) ? Math.Clamp(decision.EraserDiameter, 0, 400) : 0 };
        return decision;
    }

    /// <summary>True when this contact should be allowed to draw.</summary>
    public bool ShouldDraw(in OverlayPointer p)
    {
        if (p.Kind == OverlayPointerKind.Pen) return true;
        if (_palms.Contains(p.Id)) return false;
        if (SuppressesTouch(p)) return false;
        return true;
    }

    /// <summary>True when this contact should act as an area eraser (palm wipe).</summary>
    public bool ShouldErase(in OverlayPointer p) => p.Kind == OverlayPointerKind.Touch && _palms.Contains(p.Id);

    public void Reset()
    {
        _activePens.Clear();
        _palms.Clear();
        _pendingPalms.Clear();
        _radiusSamples.Clear();
    }
}
