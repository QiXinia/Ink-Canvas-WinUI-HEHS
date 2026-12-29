#:property TargetFramework=net11.0-windows10.0.26100.0
#:property PublishAot=false
#:property NuGetAudit=false
#:project ../src/InkCanvas.Modules.FormatCompatibility/InkCanvas.Modules.FormatCompatibility.csproj

using System.IO.Compression;
using System.Numerics;
using System.Text.Json;
using System.Xml.Linq;
using InkCanvas.Core.Ink;
using InkCanvas.Extensibility;
using InkCanvas.Features.Board;
using InkCanvas.Host.Contracts;
using InkCanvas.Modules.FormatCompatibility;

var paint = PressureAndPaths();
Write("ink-reference.json", new
{
    version = 1,
    sampleFields = new[] { "x", "y", "pressure", "timeMs", "hasPressure", "tiltX", "tiltY" },
    pointFields = new[] { "x", "y", "pressure", "width", "timeMs", "hasPressure", "tiltX", "tiltY" },
    pressure = paint.Curves,
    strokes = paint.Strokes,
    smartScript = SmartScript(),
});
Write("ink-reference-enb.json", await EnbAsync());
Write("ink-styles.json", SmartScriptStyles());

static (object Curves, IReadOnlyList<object> Strokes) PressureAndPaths()
{
    float?[] pressureInputs = [-0.2f, 0f, .04f, .25f, .5f, .75f, 1f, 1.25f, null];
    var curves = Enum.GetValues<PressureCurve>();
    var firm = new PressureCalibration(Min: .2f, Max: .8f, Sensitivity: .6f);
    var soft = new PressureCalibration(Min: .15f, Max: .9f, Sensitivity: 1.8f);
    var pressure = new
    {
        inputs = pressureInputs,
        cases = curves.Select(curve => new
        {
            mode = curve.ToString(), wireValue = (int)curve,
            expected = pressureInputs.Select(value => Number(PressureCurveMath.Evaluate(curve, value ?? float.NaN))).ToArray(),
        }).ToArray(),
        calibrationCases = new[]
        {
            CalibratedCurve("firm-linear", PressureCurve.Linear, firm),
            CalibratedCurve("soft-square", PressureCurve.Pow2, soft),
            CalibratedCurve("constant-bypasses-calibration", PressureCurve.Const, soft),
            CalibratedCurve("invalid-range-and-sensitivity", PressureCurve.Linear, new(.96f, .1f, 8f)),
        },
    };

    object CalibratedCurve(string id, PressureCurve curve, PressureCalibration calibration) => new
    {
        id,
        wireValue = (int)curve,
        calibration = Calibration(calibration),
        normalized = Calibration(calibration.Normalized()),
        expected = pressureInputs.Select(value => Number(PressureCurveMath.Evaluate(curve, value ?? float.NaN, calibration))).ToArray(),
    };

    Sample[] stylus =
    [
        new(0, 10, .12f, 0, true, -20, 17), new(8, 9, .82f, 8, true, -24, 24),
        new(16, 11, .32f, 8, true), new(24, 9, .5f, 19),
        new(32, 10, 1.12f, 24, true, 115, -100), new(40, 10, -.2f, 140, true),
        new(52, 10, .63f, 154, true),
    ];
    Sample[] finger =
    [
        new(0, 10, .5f, 0), new(3, 11, .5f, 10), new(8, 8, .5f, 19),
        new(20, 12, .5f, 28), new(39, 9, .5f, 38), new(52, 11, .5f, 57),
        new(57, 14, .5f, 69), new(60, 18, .5f, 83),
    ];
    Sample[] uneven =
    [
        new(10, 10, .2f, 0, true), new(10, 10, .52f, 0, true), new(16, 13, .8f, 12, true),
        new(23, 9, .78f, 12, true), new(27, 15, .5f, 7), new(40, 18, .3f, 27, true),
    ];

    var strokes = new List<object>();
    foreach (var curve in curves)
        strokes.Add(Replay($"device-{curve.ToString().ToLowerInvariant()}", stylus, new(StrokePathMode.Simple, curve, TaperKind.None, 6)));
    foreach (var curve in new[] { PressureCurve.Linear, PressureCurve.Const, PressureCurve.Sqrt, PressureCurve.Pow3 })
        strokes.Add(Replay($"finger-{curve.ToString().ToLowerInvariant()}", finger, new(StrokePathMode.Simple, curve, TaperKind.SmoothPen, 4)));
    foreach (var mode in Enum.GetValues<StrokePathMode>())
    {
        string name = mode.ToString().ToLowerInvariant();
        strokes.Add(Replay($"path-{name}", finger, new(mode, PressureCurve.Linear, TaperKind.None, 4)));
        strokes.Add(Replay($"uneven-{name}", uneven, new(mode, PressureCurve.Cbrt, TaperKind.SmoothPen, 3)));
        strokes.Add(Replay($"dot-{name}", [stylus[0]], new(mode, PressureCurve.Pow2, TaperKind.None, 6)));
    }
    strokes.Add(Replay("hardware-soft-pen", stylus, new(StrokePathMode.Simple, PressureCurve.Sqrt, TaperKind.SoftPen, 5)));
    strokes.Add(Replay("hardware-highlighter", stylus, new(StrokePathMode.Simple, PressureCurve.Pow2, TaperKind.None, 14, Highlighter: true)));
    strokes.Add(Replay("early-fallback-then-hardware", [.. finger[..2], .. stylus[2..]], new(StrokePathMode.Simple, PressureCurve.Cbrt, TaperKind.Natural, 5)));
    strokes.Add(Replay("calibrated-hardware", stylus, new(StrokePathMode.Simple, PressureCurve.Pow2, TaperKind.None, 5, Calibration: soft)));
    strokes.Add(Replay("calibrated-finger", finger, new(StrokePathMode.Simple, PressureCurve.Linear, TaperKind.SmoothPen, 4, Calibration: firm)));
    return (pressure, strokes);
}

static object Replay(string id, Sample[] input, Style style)
{
    var stroke = new InkStroke(new()
    {
        PathMode = style.Path, PressureCurve = style.Curve, TaperKind = style.Taper,
        BaseWidth = style.BaseWidth, IsHighlighter = style.Highlighter,
        PressureCalibration = style.Calibration ?? PressureCalibration.Default,
    });
    var counts = new int[input.Length];
    var stable = new int[input.Length];
    for (int i = 0; i < input.Length; i++)
    {
        input[i].AddTo(stroke);
        counts[i] = stroke.Count;
        stable[i] = stroke.StablePointCount;
    }
    var beforeComplete = Points(stroke);
    stroke.Complete();
    return new
    {
        id,
        style = new
        {
            pathMode = (int)style.Path, pressureCurve = (int)style.Curve, taperKind = (int)style.Taper,
            style.BaseWidth, isHighlighter = style.Highlighter,
            calibration = style.Calibration is { } calibration ? Calibration(calibration) : null,
        },
        samples = input.Select(p => p.Values()).ToArray(),
        expected = new
        {
            counts, stable, beforeComplete, points = Points(stroke),
            stableAfterComplete = stroke.StablePointCount, usesHardwarePressure = stroke.UsesHardwarePressure,
        },
    };
}

static object SmartScriptStyles()
{
    static InkStroke Line(float x1, float y1, float x2, float y2, bool pressure = false)
    {
        var a = new Vector2(x1, y1);
        var b = new Vector2(x2, y2);
        return CreateInk(Enumerable.Range(0, 11).Select(i => Vector2.Lerp(a, b, i / 10f)).ToArray(), pressure);
    }

    // Earlier desktop engines have the same six settings with only the Natural style.
    // Discover the optional enum from the actual engine so this tool can check both versions.
    var factory = typeof(SmartScriptOptions).GetMethod(nameof(SmartScriptOptions.FromSettings))!;
    var parameters = factory.GetParameters();
    var naturalOnly = parameters.Length == 6;
    var variants = naturalOnly ? new object[] { 0 } : Enum.GetValues(parameters[6].ParameterType).Cast<object>();
    if (naturalOnly) Console.WriteLine("MOBILE_INK_NATURAL_ONLY");

    object Selection(string id, InkStroke[] strokes, int[] indices, SmartScriptMode mode,
        bool straightenStrokes = true, bool alignLines = true, bool optimizeCjk = true)
    {
        var selected = indices.Select(i => strokes[i]).ToArray();
        var styles = variants.Select(style =>
        {
            var options = naturalOnly
                ? SmartScriptOptions.FromSettings(mode, 1f, 1f, straightenStrokes, alignLines, optimizeCjk)
                : (SmartScriptOptions)factory.Invoke(null, [mode, 1f, 1f, straightenStrokes, alignLines, optimizeCjk, style])!;
            var after = SmartScriptEngine.RefineStrokes(selected, options);
            var expected = after is null ? [] : indices.Select((index, i) => (index, i))
                .Where(x => !ReferenceEquals(selected[x.i], after[x.i]))
                .Select(x => Replacement(strokes[x.index], after[x.i], x.index)).ToArray();
            return new { style = Convert.ToInt32(style), name = naturalOnly ? "Natural" : style.ToString(), expected };
        }).ToArray();
        return new
        {
            id, mode = (int)mode, straightenStrokes, alignLines, optimizeCjk, selectedIndices = indices,
            strokes = strokes.Select(Snapshot).ToArray(), styles,
        };
    }

    InkStroke[] axes =
    [
        Line(30, 100, 100, 100), Line(140, 70, 140, 140),
        Line(210, 75, 170, 138), Line(240, 75, 280, 138),
    ];
    var fold = CreateInk(
        [new(30, 40), new(37, 40.3f), new(45, 39.7f), new(53, 40), new(60, 40.5f), new(68, 39.8f),
         new(75, 40), new(83, 40), new(90, 40), new(90, 48), new(90, 56), new(89.7f, 64), new(90, 72),
         new(90.3f, 80), new(90, 88), new(90, 96), new(90, 104)], pressure: true);
    InkStroke[] selection =
    [
        Glyph(30, 70, 32, 46), Line(23, 94, 68, 94), Glyph(83, 73, 34, 45, pressure: true),
        Glyph(144, 68, 36, 46), Line(134, 88, 190, 88, pressure: true),
    ];
    object[] cases =
    [
        Selection("axes-and-sweeps", axes, [0, 1, 2, 3], SmartScriptMode.Strong),
        Selection("fold-hardware-pressure", [fold], [0], SmartScriptMode.Strong),
        Selection("three-glyphs-with-crossing-neighbors", selection, [0, 2, 3], SmartScriptMode.Strong),
        Selection("balanced-spacing-disabled", [Line(20, 70, 95, 78, pressure: true), Line(118, 39, 110, 111)],
            [0, 1], SmartScriptMode.Balanced, straightenStrokes: false, alignLines: false, optimizeCjk: false),
        Selection("off-keeps-source", [fold], [0], SmartScriptMode.Off),
    ];
    return new
    {
        version = 1,
        pointFields = new[] { "x", "y", "pressure", "width", "timeMs", "hasPressure", "tiltX", "tiltY" },
        cases,
    };
}

static object SmartScript()
{
    Vector2[] fold = [.. Enumerable.Range(0, 9).Select(i => new Vector2(20 + 7.5f * i, 40 + Jitter(i))),
        .. Enumerable.Range(1, 8).Select(i => new Vector2(80 + Jitter(i), 40 + 7.5f * i))];
    float Jitter(int i) => i is > 0 and < 8 ? (i % 2 == 0 ? 2.5f : -2.5f) : 0;
    var sharpened = SmartScriptEngine.RefineStrokeGeometry(fold, 3f, .9f, straightenStrokes: true, optimizeCjk: true);
    var foldCase = new
    {
        id = "cjk-right-angle",
        input = fold.Select(Position).ToArray(), baseWidth = 3, strength = .9, straightenStrokes = true, optimizeCjk = true,
        expected = sharpened.Select(Position).ToArray(),
    };

    InkStroke[] radicals = [Glyph(40, 100, 17, 46), Glyph(66, 100, 18, 46), Glyph(114, 102, 17, 46), Glyph(140, 102, 18, 46)];
    InkStroke[] spacing = [Glyph(0, 100, 40, 40), Glyph(50, 100, 40, 40), Glyph(100, 100, 40, 40), Glyph(210, 100, 40, 40)];
    InkStroke[] paragraph = [Glyph(40, 100, 38, 38), Glyph(92, 100, 38, 38), Glyph(56, 164, 38, 38),
        Glyph(108, 164, 38, 38), Glyph(36, 230, 38, 38), Glyph(88, 230, 38, 38)];
    var flat = CreateInk([..Enumerable.Range(0, 9).Select(i => new Vector2(93 + i * 5f, 127 + Jitter(i)))], pressure: true);
    InkStroke[] mixed = [Glyph(36, 100, 40, 40, pressure: true), flat, Glyph(155, 99, 40, 40, pressure: true),
        Glyph(221, 106, 40, 40, marker: true), Glyph(286, 106, 40, 40, recognized: true)];
    var cases = new List<object>();
    foreach (var mode in Enum.GetValues<SmartScriptMode>())
        cases.Add(Selection($"mixed-{mode.ToString().ToLowerInvariant()}", mixed, mode));
    cases.Add(Selection("cjk-left-right-radicals", radicals, SmartScriptMode.Strong, characterSpacing: 1.4f));
    cases.Add(Selection("multiline-alignment", paragraph, SmartScriptMode.Strong, lineSpacing: 1.45f));
    cases.Add(new
    {
        id = "character-spacing-keeps-word-gap", operation = "adjustSpacing", characterSpacing = 1.4, lineSpacing = (double?)null,
        optimizeCjk = true, strokes = spacing.Select(Snapshot).ToArray(),
        expected = Replacements(spacing, SmartScriptEngine.AdjustSpacing(spacing, characterSpacingMultiplier: 1.4f)),
    });

    var latest = Glyph(114, 103, 37, 44, pressure: true);
    InkStroke[] nearby = [Glyph(10, 100, 40, 40, pressure: true), Glyph(63, 106, 39, 41, pressure: true),
        Glyph(115, 314, 37, 44, pressure: true), Glyph(102, 102, 37, 44, layer: 1),
        Glyph(102, 102, 37, 44, color: 0xffaa1224), Glyph(66, 102, 34, 44, marker: true), latest];
    var online = SmartScriptEngine.RefineOnline(latest, nearby[..^1], SmartScriptMode.Strong);
    cases.Add(new
    {
        id = "online-nearby-same-layer-and-color", operation = "online", mode = (int)SmartScriptMode.Strong,
        latestIndex = nearby.Length - 1, recentIndices = Enumerable.Range(0, nearby.Length - 1).ToArray(), strokes = nearby.Select(Snapshot).ToArray(),
        expected = nearby.Select((before, index) => (before, index)).Where(item => online?.ContainsKey(item.before) == true)
            .Select(item => Replacement(item.before, online[item.before], item.index)).ToArray(),
    });
    object Straight(string id, float x, float y, float strength = 1f, bool enabled = true)
    {
        var input = Enumerable.Range(0, 11).Select(i => new Vector2(200 + x * i / 10, 160 + y * i / 10)).ToArray();
        var result = SmartScriptEngine.RefineStrokeGeometry(input, 3f, strength, enabled, optimizeCjk: true);
        return new
        {
            id, input = input.Select(Position).ToArray(), baseWidth = 3, strength,
            straightenStrokes = enabled, optimizeCjk = true, expected = result.Select(Position).ToArray(),
        };
    }

    object[] geometry =
    [
        foldCase,
        Straight("axis-right", 150, -26),
        Straight("axis-left", -136, 21, .9f),
        Straight("axis-up", 18, -119),
        Straight("axis-down", -18, 119, .55f),
        Straight("axis-disabled", 150, -26, enabled: false),
        Straight("axis-diagonal", 110, -29),
        Straight("axis-short", 8, 1),
    ];
    return new { geometry, cases };

    object Selection(string id, InkStroke[] strokes, SmartScriptMode mode, float characterSpacing = 1, float lineSpacing = 1)
    {
        var options = SmartScriptOptions.FromSettings(mode, characterSpacing, lineSpacing, straightenStrokes: true, alignLines: true);
        return new
        {
            id, operation = "selection", mode = (int)mode,
            characterSpacing, lineSpacing, straightenStrokes = true, alignLines = true, optimizeCjk = true,
            strokes = strokes.Select(Snapshot).ToArray(),
            expected = Replacements(strokes, SmartScriptEngine.RefineStrokes(strokes, options)),
        };
    }
}

static InkStroke Glyph(float x, float y, float width, float height, bool pressure = false, bool marker = false, bool recognized = false,
    int layer = 0, uint color = 0xff101010) => CreateInk(
    [new(x, y), new(x + width * .5f, y + .6f), new(x + width, y + 1), new(x + width + .3f, y + height * .5f),
     new(x + width, y + height), new(x + width * .5f, y + height - .7f), new(x, y + height - 1),
     new(x - .2f, y + height * .5f), new(x, y)], pressure, marker, recognized, layer, color);

static InkStroke CreateInk(Vector2[] positions, bool pressure, bool marker = false, bool recognized = false,
    int layer = 0, uint color = 0xff101010)
{
    var ink = new InkStroke(new() { BaseWidth = 3, TaperKind = TaperKind.None, IsHighlighter = marker, Color = InkColor.FromPackedArgb(color) })
    { InkLayerIndex = layer, IsRecognizedShape = recognized };
    ink.RestorePoints(positions.Select((point, index) => new InkPoint(point.X, point.Y,
        pressure ? (.25f + .125f * (index % 5)) : .5f, pressure ? (2.5f + .25f * (index % 5)) : 3f,
        index * 9, pressure, tiltX: pressure ? -14 : 0, tiltY: pressure ? 7 : 0)).ToArray());
    ink.Complete();
    return ink;
}

static object[] Replacements(InkStroke[] strokes, List<InkStroke> refined) => refined is null ? [] :
    Enumerable.Range(0, strokes.Length).Where(i => !ReferenceEquals(strokes[i], refined[i]))
        .Select(i => Replacement(strokes[i], refined[i], i)).ToArray();

static object Replacement(InkStroke before, InkStroke after, int index) =>
    new { index, idPreserved = before.Id == after.Id, stroke = Snapshot(after) };

static object Snapshot(InkStroke ink) => new
{
    color = ink.Attributes.Color.PackedArgb,
    baseWidth = Number(ink.Attributes.BaseWidth),
    isHighlighter = ink.Attributes.IsHighlighter,
    highlighterAlpha = ink.Attributes.HighlighterAlpha,
    layer = ink.InkLayerIndex,
    layerOrder = ink.LayerOrder,
    recognized = ink.IsRecognizedShape,
    points = Points(ink),
};

static object[][] Points(InkStroke ink) => ink.Points.Select(point => new object[]
{
    Number(point.X), Number(point.Y), Number(point.Pressure), Number(point.Width), Number(point.TimeMs),
    point.HasPressure, Number(point.TiltX), Number(point.TiltY),
}).ToArray();

static double[] Position(Vector2 value) => [Number(value.X), Number(value.Y)];
static object Calibration(PressureCalibration value) =>
    new { min = Number(value.Min), max = Number(value.Max), sensitivity = Number(value.Sensitivity) };

static double Number(float value)
{
    double rounded = Math.Round((double)value, 6, MidpointRounding.ToEven);
    return rounded == 0 ? 0 : rounded;
}

static async Task<object> EnbAsync()
{
    using var module = new BoardFormatExports();
    var format = module.Enb;
    var png = Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAAAIAAAACCAYAAABytg0kAAAAGUlEQVR4nGP4b8DwX2A+QwODgMH//wxAAAA7/AWchNQhywAAAABJRU5ErkJggg==");
    var pen = CreateInk([new(10, 20), new(50, 80), new(100, 120)], pressure: true, color: 0xffff1100);
    pen.LayerOrder = 1;
    var marker = CreateInk([new(15, 38), new(115, 40)], pressure: false, marker: true, color: 0xfffbc511);
    marker.Attributes.BaseWidth = 14;
    marker.Attributes.HighlighterAlpha = 110;
    marker.LayerOrder = 3;
    BoardImageAsset[] images =
    [
        new() { Name = "alpha.png", ContentType = "image/png", Data = png, Left = 10, Top = 20, Width = 120, Height = 80,
            Transform = [0, 1, -1, 0, 30, 40], LayerOrder = 2 },
        new() { Name = "beta.png", ContentType = "image/png", Data = png, Left = 200, Top = 100, Width = 60, Height = 60, LayerOrder = 4 },
    ];
    BoardFormatPage[] pages =
    [
        new(new("1d825a52-4ea6-4dd6-af5c-3102d7786d31"), Matrix3x2.Identity, BoardBackground.Green, 1, new[] { pen, marker }, images),
        new(new("b93dd7ea-45b3-4ffc-8db3-fe3938837784"), Matrix3x2.Identity, BoardBackground.Cream, 1, [], []),
    ];
    string path = Path.Combine(Path.GetTempPath(), $"mobile-enb-reference-{Guid.NewGuid():N}.enb");
    try
    {
        await format.WriteAsync(path, pages);
        var reread = await format.ReadAsync(path);
        using var archive = ZipFile.OpenRead(path);
        return new
        {
            version = 1, source = "InkCanvas Windows ENB catalog",
            input = pages.Select(Page).ToArray(),
            packageEntries = archive.Entries.OrderBy(entry => entry.FullName, StringComparer.Ordinal).Select(Entry).ToArray(),
            expected = reread.Select(Page).ToArray(),
        };
    }
    finally { File.Delete(path); }

    static object Page(BoardFormatPage page) => new
    {
        id = page.Id, background = page.Background.ToString(), page.LayerCount,
        view = new[] { page.View.M11, page.View.M12, page.View.M21, page.View.M22, page.View.M31, page.View.M32 },
        strokes = page.Strokes.Select(Snapshot).ToArray(),
        images = page.Images.Select(image => new
        {
            image.Name, image.ContentType,
            box = new[] { image.Left, image.Top, image.Width, image.Height }.Select(Number).ToArray(),
            transform = image.Transform?.Select(Number).ToArray(), image.LayerOrder,
            data = Convert.ToBase64String(image.Data),
        }).ToArray(),
    };

    static object Entry(ZipArchiveEntry entry)
    {
        using var contents = entry.Open();
        if (!entry.FullName.EndsWith(".xml", StringComparison.OrdinalIgnoreCase))
        {
            using var bytes = new MemoryStream();
            contents.CopyTo(bytes);
            return new { path = entry.FullName, encoding = "base64", data = Convert.ToBase64String(bytes.ToArray()) };
        }
        using var reader = new StreamReader(contents);
        string xml = reader.ReadToEnd().ReplaceLineEndings("\n");
        if (entry.FullName == "Document.xml")
        {
            var document = XDocument.Parse(xml);
            foreach (var field in document.Descendants().Where(field => field.Name.LocalName is "CreatedDateTime" or "ModifiedDateTime"))
                field.Value = "2000-01-01T00:00:00";
            xml = document.ToString(SaveOptions.DisableFormatting);
        }
        return new { path = entry.FullName, encoding = "utf8", data = xml };
    }
}

static void Write(string name, object value) =>
    Console.WriteLine($"MOBILE_INK_REFERENCE {name} {JsonSerializer.Serialize(value, new JsonSerializerOptions(JsonSerializerDefaults.Web))}");

readonly record struct Sample(float X, float Y, float Pressure, float TimeMs, bool HasPressure = false, float TiltX = 0, float TiltY = 0)
{
    internal void AddTo(InkStroke ink) => ink.AddPoint(X, Y, Pressure, TimeMs, HasPressure, TiltX, TiltY);
    internal object[] Values() => [X, Y, Pressure, TimeMs, HasPressure, TiltX, TiltY];
}

readonly record struct Style(StrokePathMode Path, PressureCurve Curve, TaperKind Taper, float BaseWidth,
    bool Highlighter = false, PressureCalibration? Calibration = null);

sealed class BoardFormatExports : IModuleContext, IDisposable
{
    private readonly FormatCompatibilityModule _module = new();
    private IBoardFormatCatalog _catalog;

    internal BoardFormatExports() => _module.Start(this);
    internal IBoardFormatExtension Enb => _catalog.Formats.Single(format => format.Extension == ".enb");
    public T GetService<T>() where T : class => throw new NotSupportedException();
    public void Export<T>(T service) where T : class
    {
        if (service is IBoardFormatCatalog catalog) _catalog = catalog;
    }
    public void RegisterCleanup(Action cleanup) => throw new NotSupportedException();
    public Action Protect(Action callback) => callback;
    public void Dispose() => _module.Stop();
}
