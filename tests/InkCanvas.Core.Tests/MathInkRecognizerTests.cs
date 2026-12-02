using InkCanvas.AnalyticGeometry.Handwriting;
using Xunit;

namespace InkCanvas.Core.Tests;

public sealed class MathInkRecognizerTests
{
    private static MathInkStroke Stroke(int id, params (double X, double Y)[] points)
        => new(id, points.Select(p => new InkSample(p.X, p.Y)).ToArray());

    private static MathInkStroke[] Boxed(double x, double y, double w, double h, ref int id, params (double X, double Y)[][] strokes)
    {
        var list = new MathInkStroke[strokes.Length];
        for (int i = 0; i < strokes.Length; i++)
            list[i] = new MathInkStroke(id++, strokes[i].Select(p => new InkSample(x + p.X * w, y + p.Y * h)).ToArray());
        return list;
    }

    [Fact]
    public void TrainedPrototypeHasFixedPointCloudSizeWhenLaterStrokesAreVeryShort()
    {
        var glyph = new[]
        {
            Stroke(0, (0, 0), (100, 0), (200, 0)),
            Stroke(1, (0, 10), (0, 10.1)),
            Stroke(2, (5, 10), (5, 10.1)),
        };

        var prototype = MathSymbolClassifier.CreatePrototype("x", glyph);

        Assert.Equal(24 * 4, prototype.Features.Length);
    }

    [Fact]
    public void RecognizesBasicEquationWithEqualsAndVariables()
    {
        var strokes = new[]
        {
            Stroke(0, (20, 40), (35, 70)),
            Stroke(1, (50, 40), (22, 100)),
            Stroke(2, (70, 58), (105, 58)),
            Stroke(3, (70, 74), (105, 74)),
            Stroke(4, (125, 45), (160, 88)),
            Stroke(5, (160, 45), (125, 88)),
        };

        var result = MathInkRecognizer.Recognize(strokes);
        Assert.Equal("y=x", result.Expression);
        Assert.NotNull(result.MathML);
        Assert.Contains("<mo>=</mo>", result.MathML);
        Assert.Equal(3, result.Symbols.Count);
    }

    [Fact]
    public void RecognizesTwoDimensionalFractionAndGeneratesMfracMathMl()
    {
        var strokes = new[]
        {
            Stroke(0, (80, 20), (110, 55)),
            Stroke(1, (110, 20), (80, 55)),
            Stroke(2, (50, 75), (145, 75)),
            Stroke(3, (78, 95), (92, 85), (110, 85), (118, 95), (108, 110), (76, 130), (120, 130)),
        };

        var result = MathInkRecognizer.Recognize(strokes);
        Assert.Equal("(x)/(2)", result.Expression);
        Assert.NotNull(result.MathML);
        Assert.Contains("<mfrac>", result.MathML);
    }

    [Fact]
    public void RecognizesSuperscriptExponentAndGeneratesMsupMathMl()
    {
        var strokes = new[]
        {
            Stroke(0, (30, 60), (80, 120)),
            Stroke(1, (80, 60), (30, 120)),
            Stroke(2, (92, 42), (102, 34), (116, 34), (122, 42), (112, 54), (90, 68), (124, 68)),
        };

        var result = MathInkRecognizer.Recognize(strokes);
        Assert.Equal("x^2", result.Expression);
        Assert.NotNull(result.MathML);
        Assert.Contains("<msup>", result.MathML);
    }

    [Fact]
    public void RecognizesRadicalWithEnclosedRadicand()
    {
        var strokes = new[]
        {
            Stroke(0, (20, 75), (32, 75), (46, 115), (65, 35), (155, 35)),
            Stroke(1, (82, 58), (122, 102)),
            Stroke(2, (122, 58), (82, 102)),
        };

        var result = MathInkRecognizer.Recognize(strokes);
        Assert.Equal("sqrt(x)", result.Expression);
        Assert.NotNull(result.MathML);
        Assert.Contains("<msqrt>", result.MathML);
    }

    [Fact]
    public void SymbolOverrideCorrectsRecognizedExpressionImmediately()
    {
        var strokes = new[]
        {
            Stroke(0, (20, 45), (55, 85)),
            Stroke(1, (55, 45), (20, 85)),
            Stroke(2, (80, 45), (80, 85)),
            Stroke(3, (65, 65), (95, 65)),
            Stroke(4, (120, 45), (120, 85)),
        };

        var initial = MathInkRecognizer.Recognize(strokes);
        Assert.Equal("x+1", initial.Expression);

        var corrected = MathInkRecognizer.Recognize(strokes, new Dictionary<int, string> { [0] = "a" });
        Assert.Equal("a+1", corrected.Expression);
    }

    [Fact]
    public void RecognizesLowercaseEnglishLettersWithPrintAndCursiveVariants()
    {
        var samples = new (string Expected, (double X, double Y)[][] Strokes)[]
        {
            ("a", new[] { new[] { (0.78, 0.25), (0.45, 0.10), (0.12, 0.45), (0.25, 0.88), (0.70, 0.75), (0.82, 0.25), (0.85, 0.92) } }),
            ("b", new[] { new[] { (0.20, 0.02), (0.20, 0.95) }, new[] { (0.20, 0.48), (0.68, 0.45), (0.88, 0.70), (0.62, 0.95), (0.20, 0.92) } }),
            ("d", new[] { new[] { (0.78, 0.02), (0.78, 0.96) }, new[] { (0.78, 0.46), (0.36, 0.44), (0.12, 0.70), (0.38, 0.95), (0.78, 0.90) } }),
            ("e", new[] { new[] { (0.15, 0.52), (0.85, 0.48), (0.72, 0.15), (0.30, 0.15), (0.12, 0.52), (0.32, 0.88), (0.85, 0.82) } }),
            ("f", new[] { new[] { (0.82, 0.12), (0.55, 0.04), (0.45, 0.35), (0.42, 0.96) }, new[] { (0.15, 0.45), (0.82, 0.45) } }),
            ("g", new[] { new[] { (0.80, 0.22), (0.48, 0.08), (0.15, 0.28), (0.42, 0.52), (0.80, 0.35), (0.78, 0.85), (0.50, 0.98), (0.18, 0.88) } }),
            ("h", new[] { new[] { (0.18, 0.04), (0.18, 0.96), (0.22, 0.52), (0.55, 0.38), (0.82, 0.55), (0.84, 0.96) } }),
            ("i", new[] { new[] { (0.50, 0.30), (0.50, 0.96) }, new[] { (0.50, 0.10), (0.51, 0.11) } }),
            ("k", new[] { new[] { (0.20, 0.04), (0.20, 0.96) }, new[] { (0.84, 0.28), (0.22, 0.60), (0.86, 0.96) } }),
            ("m", new[] { new[] { (0.08, 0.24), (0.08, 0.92), (0.12, 0.36), (0.32, 0.18), (0.50, 0.40), (0.50, 0.92), (0.54, 0.36), (0.74, 0.18), (0.92, 0.40), (0.92, 0.92) } }),
            ("n", new[] { new[] { (0.15, 0.92), (0.18, 0.25), (0.52, 0.15), (0.82, 0.35), (0.85, 0.92) } }),
            ("r", new[] { new[] { (0.22, 0.18), (0.22, 0.94), (0.26, 0.42), (0.52, 0.16), (0.86, 0.22) } }),
            ("t", new[] { new[] { (0.15, 0.35), (0.85, 0.35) }, new[] { (0.45, 0.05), (0.45, 0.86), (0.78, 0.92) } }), // reversed stroke order!
            ("u", new[] { new[] { (0.14, 0.12), (0.18, 0.72), (0.48, 0.92), (0.80, 0.72), (0.84, 0.12), (0.86, 0.92) } }),
            ("w", new[] { new[] { (0.06, 0.12), (0.28, 0.92), (0.50, 0.32), (0.72, 0.92), (0.94, 0.12) } }),
        };

        foreach (var (expected, raw) in samples)
        {
            int id = 0;
            var strokes = Boxed(20, 20, 48, 64, ref id, raw);
            var ranked = MathSymbolClassifier.Classify(strokes);
            Assert.True(ranked.Count > 0 && ranked[0].Symbol.Equals(expected, StringComparison.OrdinalIgnoreCase),
                $"Expected '{expected}', got '{(ranked.Count > 0 ? ranked[0].Symbol : "<none>")}' (top3: {string.Join(", ", ranked.Take(3).Select(r => $"{r.Symbol}:{r.Score:F2}"))})");
        }
    }

    [Fact]
    public void RecognizesUppercaseGeometryPointLettersAndStrokeOrderInvariance()
    {
        var samples = new (string Expected, (double X, double Y)[][] Strokes)[]
        {
            ("A", new[] { new[] { (0.22, 0.64), (0.78, 0.64) }, new[] { (0.50, 0.04), (0.10, 0.96) }, new[] { (0.50, 0.04), (0.90, 0.96) } }),
            ("B", new[] { new[] { (0.18, 0.04), (0.18, 0.96) }, new[] { (0.18, 0.06), (0.72, 0.10), (0.78, 0.30), (0.22, 0.48), (0.82, 0.66), (0.74, 0.94), (0.18, 0.96) } }),
            ("D", new[] { new[] { (0.18, 0.04), (0.18, 0.96) }, new[] { (0.18, 0.06), (0.72, 0.16), (0.88, 0.50), (0.72, 0.84), (0.18, 0.96) } }),
            ("E", new[] { new[] { (0.82, 0.06), (0.18, 0.06), (0.18, 0.94), (0.84, 0.94) }, new[] { (0.18, 0.50), (0.74, 0.50) } }),
            ("F", new[] { new[] { (0.18, 0.06), (0.18, 0.96) }, new[] { (0.18, 0.06), (0.84, 0.06) }, new[] { (0.18, 0.48), (0.74, 0.48) } }),
            ("H", new[] { new[] { (0.16, 0.04), (0.16, 0.96) }, new[] { (0.84, 0.04), (0.84, 0.96) }, new[] { (0.16, 0.50), (0.84, 0.50) } }),
            ("L", new[] { new[] { (0.18, 0.04), (0.18, 0.94), (0.86, 0.94) } }),
            ("M", new[] { new[] { (0.10, 0.96), (0.14, 0.06), (0.50, 0.62), (0.86, 0.06), (0.90, 0.96) } }),
            ("N", new[] { new[] { (0.14, 0.96), (0.14, 0.06), (0.86, 0.96), (0.86, 0.06) } }),
            ("P", new[] { new[] { (0.18, 0.04), (0.18, 0.96) }, new[] { (0.18, 0.06), (0.74, 0.10), (0.84, 0.32), (0.70, 0.52), (0.18, 0.54) } }),
            ("R", new[] { new[] { (0.18, 0.04), (0.18, 0.96) }, new[] { (0.18, 0.06), (0.74, 0.12), (0.80, 0.34), (0.22, 0.52), (0.86, 0.96) } }),
            ("T", new[] { new[] { (0.50, 0.08), (0.50, 0.96) }, new[] { (0.10, 0.08), (0.90, 0.08) } }), // reversed stroke order!
        };

        foreach (var (expected, raw) in samples)
        {
            int id = 0;
            var strokes = Boxed(20, 20, 50, 68, ref id, raw);
            var ranked = MathSymbolClassifier.Classify(strokes);
            Assert.True(ranked.Count > 0 && ranked[0].Symbol.Equals(expected, StringComparison.OrdinalIgnoreCase),
                $"Expected '{expected}', got '{(ranked.Count > 0 ? ranked[0].Symbol : "<none>")}' (top3: {string.Join(", ", ranked.Take(3).Select(r => $"{r.Symbol}:{r.Score:F2}"))})");
        }
    }

    [Fact]
    public void RecognizesPointDefinitionWithUppercaseContext()
    {
        // Write "P=(1,2)" — bicameral P/p should resolve to uppercase 'P' before '=('!
        int id = 0;
        var strokes = new List<MathInkStroke>();
        strokes.AddRange(Boxed(10, 30, 40, 62, ref id, new[] { (0.18, 0.04), (0.18, 0.96) }, new[] { (0.18, 0.06), (0.74, 0.10), (0.84, 0.32), (0.70, 0.52), (0.18, 0.54) })); // P
        strokes.AddRange(Boxed(66, 48, 34, 24, ref id, new[] { (0.10, 0.25), (0.90, 0.25) }, new[] { (0.10, 0.75), (0.90, 0.75) })); // =
        strokes.AddRange(Boxed(114, 30, 18, 62, ref id, new[] { (0.75, 0.05), (0.35, 0.30), (0.25, 0.50), (0.35, 0.70), (0.75, 0.95) })); // (
        strokes.AddRange(Boxed(142, 34, 10, 54, ref id, new[] { (0.5, 0.0), (0.5, 1.0) })); // 1

        var result = MathInkRecognizer.Recognize(strokes);
        Assert.StartsWith("P=(1", result.Expression);
    }

    [Fact]
    public void RecognizesMultiLetterTrigonometricFunctionWithContextDisambiguation()
    {
        // Write "cosx" where 'o' is drawn like a '0' circle — context resolver should still output "cos(x)".
        int id = 0;
        var strokes = new List<MathInkStroke>();
        strokes.AddRange(Boxed(10, 40, 36, 46, ref id, new[] { (0.85, 0.20), (0.45, 0.08), (0.12, 0.50), (0.45, 0.92), (0.85, 0.82) })); // c
        strokes.AddRange(Boxed(60, 40, 36, 46, ref id, new[] { (0.50, 0.05), (0.15, 0.20), (0.08, 0.50), (0.18, 0.85), (0.50, 0.96), (0.82, 0.85), (0.92, 0.50), (0.82, 0.20), (0.50, 0.05) })); // o / 0
        strokes.AddRange(Boxed(110, 40, 34, 46, ref id, new[] { (0.82, 0.15), (0.45, 0.05), (0.18, 0.25), (0.50, 0.50), (0.82, 0.72), (0.48, 0.95), (0.15, 0.85) })); // s
        strokes.AddRange(Boxed(162, 40, 36, 46, ref id, new[] { (0.10, 0.10), (0.90, 0.90) }, new[] { (0.90, 0.10), (0.10, 0.90) })); // x

        var result = MathInkRecognizer.Recognize(strokes);
        Assert.Equal("cos(x)", result.Expression);
        Assert.NotNull(result.MathML);
    }

    [Fact]
    public void RecognizesLogFunctionWithVerticalBarDisambiguation()
    {
        // Write "lnx" where 'l' is a single vertical line (looks like '1') — context resolver should output "ln(x)".
        int id = 0;
        var strokes = new List<MathInkStroke>();
        strokes.AddRange(Boxed(10, 30, 12, 60, ref id, new[] { (0.5, 0.0), (0.5, 1.0) })); // l / 1
        strokes.AddRange(Boxed(40, 46, 36, 44, ref id, new[] { (0.15, 0.92), (0.18, 0.25), (0.52, 0.15), (0.82, 0.35), (0.85, 0.92) })); // n
        strokes.AddRange(Boxed(96, 46, 36, 44, ref id, new[] { (0.10, 0.10), (0.90, 0.90) }, new[] { (0.90, 0.10), (0.10, 0.90) })); // x

        var result = MathInkRecognizer.Recognize(strokes);
        Assert.Equal("ln(x)", result.Expression);
    }

    [Theory]
    [InlineData(0.35)]
    [InlineData(1.0)]
    [InlineData(2.0)]
    public void RecognizesCompactFractionsAndKeepsOriginalCorrectionBounds(double scale)
    {
        var strokes = new[]
        {
            Stroke(0, (25, 8), (25, 33)),
            Stroke(1, (13, 42), (37, 43)),
            Stroke(2, (25, 52), (25, 80)),
        }.Select(stroke => new MathInkStroke(stroke.Id, stroke.Points
            .Select(point => new InkSample(160 + point.X * scale, 12 + point.Y * scale)).ToArray())).ToArray();

        var result = MathInkRecognizer.Recognize(strokes);
        Assert.Equal("(1)/(1)", result.Expression);
        Assert.Contains("<mfrac>", result.MathML);
        var original = strokes[1].Bounds;
        var recognized = Assert.Single(result.Symbols, symbol => symbol.StrokeIds.SequenceEqual(new[] { 1 })).Bounds;
        Assert.Equal(original.Left, recognized.Left, 6);
        Assert.Equal(original.Top, recognized.Top, 6);
    }

    [Fact]
    public void KeepsDecimalDotSeparateFromNearbyDigit()
    {
        var result = MathInkRecognizer.Recognize(new[]
        {
            Stroke(0, (4, 0), (4, 40)),
            Stroke(1, (10, 39)),
            Stroke(2, (18, 0), (18, 40)),
        });
        Assert.Equal("1.1", result.Expression);
        Assert.Equal(3, result.Symbols.Count);
    }

    [Fact]
    public void RecognizesACoordinateCommaAndDoesNotAttachItToADigit()
    {
        var result = MathInkRecognizer.Recognize(new[]
        {
            Stroke(0, (16, 2), (9, 12), (7, 25), (9, 37), (16, 47)),
            Stroke(1, (22, 6), (22, 45)),
            Stroke(2, (30, 41), (29, 46), (26, 50)),
            Stroke(3, (39, 6), (39, 45)),
            Stroke(4, (48, 2), (55, 12), (57, 25), (55, 37), (48, 47)),
        });
        Assert.Equal("(1,1)", result.Expression);
        Assert.NotNull(result.MathML);
    }

    [Fact]
    public void DistinguishesMultiplicationFromXByHorizontalAlignment()
    {
        var result = MathInkRecognizer.Recognize(new[]
        {
            Stroke(0, (10, 0), (10, 50)),
            Stroke(1, (26, 17), (42, 33)),
            Stroke(2, (42, 17), (26, 33)),
            Stroke(3, (57, 0), (57, 50)),
        });
        Assert.Equal("1*1", result.Expression);
        Assert.Contains(result.Candidates.Skip(1), candidate => candidate.Contains('x'));
    }

    [Fact]
    public void AssociatesExponentWithClosedParenthesis()
    {
        var result = MathInkRecognizer.Recognize(new[]
        {
            Stroke(0, (14, 16), (6, 29), (4, 44), (6, 59), (14, 71)),
            Stroke(1, (24, 21), (24, 69)),
            Stroke(2, (35, 16), (43, 29), (45, 44), (43, 59), (35, 71)),
            Stroke(3, (51, 13), (58, 7), (67, 8), (71, 14), (66, 23), (51, 31), (72, 31)),
        });
        Assert.Equal("(1)^2", result.Expression);
        Assert.Contains("<msup>", result.MathML);
    }

    [Fact]
    public void RecognizesFractionInsideRadicalWrittenFromRightToLeft()
    {
        var result = MathInkRecognizer.Recognize(new[]
        {
            Stroke(0, (172, 12), (53, 12), (34, 108), (21, 55), (9, 54)),
            Stroke(1, (106, 24), (107, 48)),
            Stroke(2, (77, 56), (137, 57)),
            Stroke(3, (107, 65), (107, 92)),
        });
        Assert.Equal("sqrt((1)/(1))", result.Expression);
        Assert.Contains("<msqrt>", result.MathML);
        Assert.Contains("<mfrac>", result.MathML);
    }

    [Fact]
    public void RecognizesDivisionSignAndKeepsItsDotsTogether()
    {
        var result = MathInkRecognizer.Recognize(new[]
        {
            Stroke(0, (15, 0), (15, 49)),
            Stroke(1, (30, 24), (56, 25)),
            Stroke(2, (42, 14)),
            Stroke(3, (43, 36)),
            Stroke(4, (73, 0), (73, 49)),
        });
        Assert.Equal("1/1", result.Expression);
        Assert.Equal(new[] { 1, 2, 3 }, result.Symbols.Single(symbol => symbol.Symbol == "÷").StrokeIds);
    }
}
