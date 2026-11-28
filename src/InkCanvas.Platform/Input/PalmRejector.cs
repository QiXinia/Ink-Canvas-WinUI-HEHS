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

    public bool IsPenActive => _activePens.Count > 0;
    public bool SuppressesTouch(in OverlayPointer p)
        => p.Kind == OverlayPointerKind.Touch && PenHasPriority && _activePens.Values.Contains(p.InputSurface);

    public IReadOnlyCollection<uint> ActivePalms => _palms;

    public TouchDecision OnDown(in OverlayPointer p, bool isDrawingShape = false)
    {
        if (p.Kind == OverlayPointerKind.Pen) _activePens[p.Id] = p.InputSurface;
        return OnMove(p, isDrawingShape);
    }

    public void OnUp(in OverlayPointer p)
    {
        _activePens.Remove(p.Id);
        _palms.Remove(p.Id);
    }

    public TouchDecision OnMove(in OverlayPointer p, bool isDrawingShape = false)
    {
        if (p.Kind != OverlayPointerKind.Touch) return new(TouchIntent.Draw, 0);
        var decision = ClassifyPalm(p, isDrawingShape);
        if (decision.Intent is TouchIntent.EraseByPoint or TouchIntent.EraseByStroke) _palms.Add(p.Id);
        return decision;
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
    /// 1:1 touch classification including QuadIR contact measurement and the special-screen
    /// multiplier. <b>未验证</b>：按要求跳过行为验证，需在真实红外屏上复核。
    /// </summary>
    public TouchDecision ClassifyContact(in OverlayPointer p, bool isDrawingShape = false)
    {
        var advanced = Advanced ?? DefaultAdvanced;
        double width = TouchContactClassifier.MeasureContactWidth(p.ContactWidth, p.ContactHeight, advanced.IsQuadIR);
        return TouchContactClassifier.Classify(width, advanced, NibMode,
            ForceEraser, isDrawingShape, ForcePointEraser, PptGestureEligible);
    }

    public TouchDecision ClassifyPalm(in OverlayPointer p, bool isDrawingShape = false)
    {
        float shorter = MathF.Min(p.ContactWidth, p.ContactHeight);
        float longer = MathF.Max(p.ContactWidth, p.ContactHeight);
        if (!float.IsFinite(longer) || shorter <= 0 || longer > shorter * 3.5f) return new(TouchIntent.Draw, 0);
        if (Advanced is null)
            return longer >= PalmContactThreshold ? new(TouchIntent.EraseByPoint, 0) : new(TouchIntent.Draw, 0);
        return ClassifyContact(p, isDrawingShape);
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
    }
}
