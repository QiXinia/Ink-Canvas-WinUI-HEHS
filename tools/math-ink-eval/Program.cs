using System.Diagnostics;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using InkCanvas.AnalyticGeometry.Algebra;
using InkCanvas.AnalyticGeometry.Handwriting;
using InkCanvas.Core.Latex;

internal static class Program
{
    private static readonly XNamespace InkMl = "http://www.w3.org/2003/InkML";
    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true, PropertyNameCaseInsensitive = true };
    private static readonly Dictionary<string, string> SymbolAliases = new(StringComparer.Ordinal)
    {
        [@"\sqrt"] = "√", [@"\pi"] = "π", [@"\alpha"] = "α", [@"\beta"] = "β",
        [@"\gamma"] = "γ", [@"\delta"] = "δ", [@"\theta"] = "θ", [@"\vartheta"] = "ϑ",
        [@"\lambda"] = "λ", [@"\mu"] = "μ", [@"\sigma"] = "σ", [@"\varphi"] = "φ",
        [@"\infty"] = "∞", [@"\int"] = "∫", [@"\sum"] = "∑", [@"\prod"] = "∏",
        [@"\times"] = "×", [@"\cdot"] = "·", [@"\div"] = "÷", [@"\neq"] = "≠",
        [@"\le"] = "≤", [@"\leq"] = "≤", [@"\ge"] = "≥", [@"\geq"] = "≥",
        [@"\pm"] = "±", [@"\emptyset"] = "∅", [@"\angle"] = "∠", [@"\partial"] = "∂",
        [@"\Theta"] = "Θ", [@"\zeta"] = "ζ", [@"\nu"] = "ν", [@"\xi"] = "ξ",
        [@"\Psi"] = "Ψ", [@"\upsilon"] = "υ", [@"\oint"] = "∮", [@"\Pi"] = "Π",
        [@"\epsilon"] = "ϵ", [@"\phi"] = "φ", [@"\gamma"] = "γ", [@"\sigma"] = "σ",
        [@"\approx"] = "≈", [@"\bigoplus"] = "⊕", [@"\oplus"] = "⊕", [@"\ominus"] = "⊖",
        [@"\in"] = "∈", [@"\neg"] = "¬", [@"\wedge"] = "∧", [@"\subseteq"] = "⊆",
        [@"\triangleq"] = "≜", [@"\aleph"] = "ℵ", [@"\iff"] = "⇔", [@"\leftarrow"] = "←",
        [@"\Rightarrow"] = "⇒", [@"\rightleftharpoons"] = "⇌", [@"\rangle"] = "⟩",
        [@"\lfloor"] = "⌊", [@"\overline"] = "-", [@"\tilde"] = "~", [@"\dot"] = ".",
        [@"\vec"] = "→", [@"\mathbb{Q}"] = "Q", [@"\mathbb{S}"] = "S", [@"\mathbb{Z}"] = "Z",
        [@"\#"] = "#", [@"\|"] = "∥", [@"\{"] = "{",
    };

    private static int Main(string[] args)
    {
        try
        {
            if (args.Length < 3)
            {
                Console.Error.WriteLine("Usage: MathInkEval prepare|prepare-glyphs|baseline|baseline-validation|symbols|train <dataset-root> <manifest-dir> <output-dir> [prototype-limit] [legacy-confidence-threshold] | validate|evaluate <dataset-root> <manifest-dir> <model.json> <output-dir> | validate-learned <dataset-root> <manifest-dir> <model.json> <output-dir> | evaluate-symbols <dataset-root> <manifest-dir> <model.json> <output-dir> | compare <baseline.json> <validation.json> <comparison.json> | score-predictions <dataset-root> <manifest-dir> <predictions.jsonl> <output-dir> | score-manifest <dataset-root> <manifest.jsonl> <split-name> <predictions.jsonl> <output-dir>");
                return 2;
            }

            string command = args[0];
            string datasetRoot = Path.GetFullPath(args[1]);
            return command switch
            {
                "prepare" when args.Length == 3 => Prepare(datasetRoot, Path.GetFullPath(args[2])),
                "prepare-glyphs" when args.Length == 3 => PrepareGlyphs(datasetRoot, Path.GetFullPath(args[2])),
                "baseline" when args.Length == 4 => RunBaseline(datasetRoot, Path.GetFullPath(args[2]), Path.GetFullPath(args[3])),
                "baseline-validation" when args.Length == 4 => RunBaseline(datasetRoot, Path.GetFullPath(args[2]), Path.GetFullPath(args[3]), null, "validation"),
                "symbols" when args.Length == 4 => RunSymbols(datasetRoot, Path.GetFullPath(args[2]), Path.GetFullPath(args[3])),
                "evaluate-learned-symbols" when args.Length == 5 => RunLearnedSymbolEvaluation(datasetRoot, Path.GetFullPath(args[2]), Path.GetFullPath(args[3]), Path.GetFullPath(args[4])),
                "evaluate-learned-symbols" when args.Length == 6
                    && double.TryParse(args[5], NumberStyles.Float, CultureInfo.InvariantCulture, out double learnedSymbolWeight) =>
                    RunLearnedSymbolEvaluation(datasetRoot, Path.GetFullPath(args[2]), Path.GetFullPath(args[3]), Path.GetFullPath(args[4]), learnedSymbolWeight),
                "train" when args.Length == 4 => RunTrain(datasetRoot, Path.GetFullPath(args[2]), Path.GetFullPath(args[3])),
                "train" when args.Length == 5 && int.TryParse(args[4], out int prototypeLimit) =>
                    RunTrain(datasetRoot, Path.GetFullPath(args[2]), Path.GetFullPath(args[3]), prototypeLimit),
                "train" when args.Length == 6 && int.TryParse(args[4], out int cappedPrototypeLimit)
                    && double.TryParse(args[5], NumberStyles.Float, CultureInfo.InvariantCulture, out double confidenceThreshold) =>
                    RunTrain(datasetRoot, Path.GetFullPath(args[2]), Path.GetFullPath(args[3]), cappedPrototypeLimit, confidenceThreshold),
                "evaluate" when args.Length == 5 => RunBaseline(datasetRoot, Path.GetFullPath(args[2]), Path.GetFullPath(args[4]), Path.GetFullPath(args[3])),
                "validate" when args.Length == 5 => RunBaseline(datasetRoot, Path.GetFullPath(args[2]), Path.GetFullPath(args[4]), Path.GetFullPath(args[3]), "validation"),
                "validate-learned" when args.Length == 5 => RunLearnedBaseline(datasetRoot, Path.GetFullPath(args[2]), Path.GetFullPath(args[3]), Path.GetFullPath(args[4])),
                "validate-learned" when args.Length == 6
                    && double.TryParse(args[5], NumberStyles.Float, CultureInfo.InvariantCulture, out double learnedThreshold) =>
                    RunLearnedBaseline(datasetRoot, Path.GetFullPath(args[2]), Path.GetFullPath(args[3]), Path.GetFullPath(args[4]), learnedThreshold),
                "validate-learned" when args.Length == 7
                    && double.TryParse(args[5], NumberStyles.Float, CultureInfo.InvariantCulture, out double blendThreshold)
                    && double.TryParse(args[6], NumberStyles.Float, CultureInfo.InvariantCulture, out double blendWeight) =>
                    RunLearnedBaseline(datasetRoot, Path.GetFullPath(args[2]), Path.GetFullPath(args[3]), Path.GetFullPath(args[4]), blendThreshold, blendWeight),
                "evaluate-symbols" when args.Length == 5 => RunSymbolEvaluation(datasetRoot, Path.GetFullPath(args[2]), Path.GetFullPath(args[3]), Path.GetFullPath(args[4])),
                "compare" when args.Length == 4 => RunComparison(Path.GetFullPath(args[1]), Path.GetFullPath(args[2]), Path.GetFullPath(args[3])),
                "score-predictions" when args.Length == 5 => RunExternalPredictions(datasetRoot, Path.GetFullPath(args[2]),
                    Path.GetFullPath(args[3]), Path.GetFullPath(args[4])),
                "score-manifest" when args.Length == 6 => RunExternalPredictions(datasetRoot,
                    Path.GetFullPath(args[2]), args[3], Path.GetFullPath(args[4]), Path.GetFullPath(args[5])),
                _ => throw new ArgumentException("Unknown command " + command),
            };
        }
        catch (Exception error)
        {
            Console.Error.WriteLine(error);
            return 1;
        }
    }

    private static int Prepare(string datasetRoot, string outputPath)
    {
        string excerpt = ResolveExcerpt(datasetRoot);
        var files = Enum.GetValues<DatasetSplit>()
            .ToDictionary(split => split, split => Directory.GetFiles(Path.Combine(excerpt, split.DirectoryName()), "*.inkml")
                .OrderBy(Path.GetFileName, StringComparer.Ordinal).ToArray());
        foreach (var split in Enum.GetValues<DatasetSplit>())
            if (files[split].Length == 0) throw new InvalidDataException($"No InkML files found for {split}.");

        var symbolTraining = new List<(string Path, InkSampleFile Sample)>();
        var symbolValidation = new List<(string Path, InkSampleFile Sample)>();
        int uniqueSymbolGeometryGroups = 0;
        var symbolSamples = files[DatasetSplit.Symbols]
            .Select(path =>
            {
                var sample = ReadInk(path);
                return (Path: path, Sample: sample, Label: NormalizeSymbolLabel(sample.Label));
            })
            .GroupBy(item => item.Label, StringComparer.Ordinal);
        foreach (var labelGroup in symbolSamples)
        {
            var unique = labelGroup.GroupBy(item => GeometryDigest(item.Sample.Strokes), StringComparer.Ordinal)
                .Select(group => group.OrderBy(item => item.Sample.SampleId, StringComparer.Ordinal).First())
                .OrderBy(item => SeededKey(labelGroup.Key + "\n" + GeometryDigest(item.Sample.Strokes)), StringComparer.Ordinal)
                .ToArray();
            uniqueSymbolGeometryGroups += unique.Length;
            if (unique.Length > 1)
            {
                symbolValidation.Add((unique[0].Path, unique[0].Sample));
                symbolTraining.AddRange(unique.Skip(1).Select(item => (item.Path, item.Sample)));
            }
            else if (unique.Length == 1)
            {
                symbolTraining.Add((unique[0].Path, unique[0].Sample));
            }
        }

        Directory.CreateDirectory(outputPath);
        WriteManifest("symbols-train.jsonl", symbolTraining.Select(item => Manifest(item.Sample, "symbols")), outputPath);
        WriteManifest("symbols-validation.jsonl", symbolValidation.Select(item => Manifest(item.Sample, "symbols")), outputPath);
        WriteManifest("expressions-train.jsonl", files[DatasetSplit.Train].Select(path => Manifest(ReadInk(path), "train"))
            .Concat(files[DatasetSplit.Synthetic].Select(path => Manifest(ReadInk(path), "synthetic"))), outputPath);
        WriteManifest("expressions-validation.jsonl", files[DatasetSplit.Validation].Select(path => Manifest(ReadInk(path), "valid")), outputPath);
        WriteManifest("expressions-test.jsonl", files[DatasetSplit.Test].Select(path => Manifest(ReadInk(path), "test")), outputPath);

        var validationGeometry = symbolValidation.Select(item => GeometryDigest(NormalizeGlyph(item.Sample.Strokes)))
            .ToHashSet(StringComparer.Ordinal);
        var glyphTraining = symbolTraining.Select(item =>
        {
            string label = NormalizeSymbolLabel(item.Sample.Label);
            string geometry = GeometryDigest(NormalizeGlyph(item.Sample.Strokes));
            return new GlyphManifestEntry(item.Sample.SampleId, "symbols", [], label, geometry);
        }).ToList();
        var trainById = files[DatasetSplit.Train].ToDictionary(path => Path.GetFileNameWithoutExtension(path)!, StringComparer.Ordinal);
        string referencesPath = Path.Combine(excerpt, "symbols.jsonl");
        int availableGlyphReferences = 0;
        int availableSyntheticExpressions = 0;
        int syntheticBoundingBoxGlyphs = 0;
        int skippedSyntheticBoundingBoxes = 0;
        int excludedValidationGlyphReferences = 0;
        if (File.Exists(referencesPath))
        {
            foreach (string line in File.ReadLines(referencesPath))
            {
                if (string.IsNullOrWhiteSpace(line)) continue;
                var reference = JsonSerializer.Deserialize<SymbolReference>(line)
                    ?? throw new InvalidDataException("Invalid symbols.jsonl row.");
                if (!trainById.TryGetValue(reference.SourceSampleId, out string? sourcePath) || sourcePath is null) continue;
                var source = ReadInk(sourcePath);
                if (reference.StrokeIndices.Length == 0 || reference.StrokeIndices.Any(index => index < 0 || index >= source.Strokes.Count))
                    throw new InvalidDataException("Invalid glyph stroke reference: " + reference.SourceSampleId);
                var glyph = reference.StrokeIndices.Select(index => source.Strokes[index]).ToArray();
                string label = NormalizeSymbolLabel(reference.Label);
                string geometry = GeometryDigest(NormalizeGlyph(glyph));
                availableGlyphReferences++;
                if (validationGeometry.Contains(geometry))
                {
                    excludedValidationGlyphReferences++;
                    continue;
                }
                glyphTraining.Add(new GlyphManifestEntry(reference.SourceSampleId, "train", reference.StrokeIndices,
                    label, geometry));
            }
        }

        string syntheticBoundsPath = Path.Combine(excerpt, "synthetic-bboxes.jsonl");
        if (File.Exists(syntheticBoundsPath))
        {
            var syntheticByLabel = files[DatasetSplit.Synthetic].Select(ReadInk)
                .GroupBy(sample => sample.NormalizedLabel, StringComparer.Ordinal)
                .ToDictionary(group => group.Key, group => group.ToArray(), StringComparer.Ordinal);
            var requiredLabels = syntheticByLabel.Keys.ToHashSet(StringComparer.Ordinal);
            var boundsByLabel = new Dictionary<string, BBoxExpression>(StringComparer.Ordinal);
            foreach (string line in File.ReadLines(syntheticBoundsPath))
            {
                if (string.IsNullOrWhiteSpace(line)) continue;
                using var document = JsonDocument.Parse(line);
                var root = document.RootElement;
                string normalizedLabel = root.TryGetProperty("normalizedLabel", out var normalizedElement)
                    ? normalizedElement.GetString() ?? ""
                    : "";
                if (normalizedLabel.Length == 0 || !requiredLabels.Contains(normalizedLabel)) continue;
                string label = root.TryGetProperty("label", out var labelElement) ? labelElement.GetString() ?? "" : "";
                var glyphBounds = root.GetProperty("bboxes").EnumerateArray()
                    .Select(box => new BBoxToken(
                        box.GetProperty("token").GetString() ?? "",
                        box.GetProperty("xMin").GetDouble(), box.GetProperty("yMin").GetDouble(),
                        box.GetProperty("xMax").GetDouble(), box.GetProperty("yMax").GetDouble()))
                    .ToArray();
                boundsByLabel.TryAdd(normalizedLabel, new BBoxExpression(label, normalizedLabel, glyphBounds));
            }

            foreach (var (normalizedLabel, samples) in syntheticByLabel)
            {
                if (!boundsByLabel.TryGetValue(normalizedLabel, out var bboxExpression)) continue;
                foreach (var sample in samples)
                {
                    availableSyntheticExpressions++;
                    var assignedGlyphs = AssignSyntheticGlyphs(sample.Strokes, bboxExpression.Tokens);
                    foreach (var glyph in assignedGlyphs)
                    {
                        string label = NormalizeSymbolLabel(glyph.Token);
                        if (!IsTrainableGlyphLabel(label))
                        {
                            skippedSyntheticBoundingBoxes++;
                            continue;
                        }

                        string geometry = GeometryDigest(NormalizeGlyph(glyph.Strokes));
                        if (validationGeometry.Contains(geometry))
                        {
                            excludedValidationGlyphReferences++;
                            continue;
                        }

                        glyphTraining.Add(new GlyphManifestEntry(sample.SampleId, "synthetic", glyph.StrokeIndices,
                            label, geometry));
                        syntheticBoundingBoxGlyphs++;
                    }
                }
            }
        }

        var uniqueGlyphTraining = glyphTraining
            .GroupBy(entry => entry.Label + "\n" + entry.GeometryHash, StringComparer.Ordinal)
            .Select(group => group.OrderBy(entry => entry.Source, StringComparer.Ordinal)
                .ThenBy(entry => entry.SampleId, StringComparer.Ordinal).First())
            .OrderBy(entry => entry.Label, StringComparer.Ordinal)
            .ThenBy(entry => entry.GeometryHash, StringComparer.Ordinal)
            .ToArray();
        File.WriteAllLines(Path.Combine(outputPath, "glyph-training.jsonl"), uniqueGlyphTraining
            .Select(entry => JsonSerializer.Serialize(entry)));
        File.WriteAllLines(Path.Combine(outputPath, "glyph-validation.jsonl"), symbolValidation.Select(item =>
        {
            string label = NormalizeSymbolLabel(item.Sample.Label);
            string geometry = GeometryDigest(NormalizeGlyph(item.Sample.Strokes));
            return new GlyphManifestEntry(item.Sample.SampleId, "symbols", [], label, geometry);
        }).OrderBy(entry => entry.SampleId, StringComparer.Ordinal).Select(entry => JsonSerializer.Serialize(entry)));

        var audit = new
        {
            dataset = ResolveDatasetName(datasetRoot),
            symbolSplitSeed = "sha256(label + normalized glyph geometry + math-ink-eval-v1)",
            officialSplitCounts = files.ToDictionary(pair => pair.Key.DirectoryName(), pair => pair.Value.Length),
            symbolTraining = symbolTraining.Count,
            symbolValidation = symbolValidation.Count,
            uniqueSymbolGeometryGroups,
            symbolReferenceRowsAvailableInTrainingSplit = availableGlyphReferences,
            syntheticExpressionsWithBoundingBoxes = availableSyntheticExpressions,
            syntheticBoundingBoxGlyphs,
            skippedSyntheticBoundingBoxes,
            uniqueGlyphTraining = uniqueGlyphTraining.Length,
            glyphValidation = symbolValidation.Count,
            excludedValidationGlyphReferences,
            expressionTraining = files[DatasetSplit.Train].Length + files[DatasetSplit.Synthetic].Length,
            expressionValidation = files[DatasetSplit.Validation].Length,
            expressionTest = files[DatasetSplit.Test].Length,
            sourceArchiveSha256 = ResolveSourceArchiveHash(datasetRoot)
                ?? "f1977f120b0efa8abf715ac544b0596b213b099133da99b5e64f946730929269",
        };
        File.WriteAllText(Path.Combine(outputPath, "dataset-audit.json"), JsonSerializer.Serialize(audit, JsonOptions));
        Console.WriteLine(JsonSerializer.Serialize(audit, JsonOptions));
        return 0;
    }

    private static int PrepareGlyphs(string datasetRoot, string outputPath)
    {
        string excerpt = ResolveExcerpt(datasetRoot);
        string symbolsDirectory = Path.Combine(excerpt, "symbols");
        string trainingDirectory = Path.Combine(excerpt, "train");
        string referencesPath = Path.Combine(excerpt, "symbols.jsonl");
        if (!File.Exists(referencesPath))
            throw new FileNotFoundException("MathWriting glyph references are required.", referencesPath);

        var symbolSamples = Directory.GetFiles(symbolsDirectory, "*.inkml")
            .OrderBy(Path.GetFileName, StringComparer.Ordinal)
            .Select(path => (Path: path, Sample: ReadInk(path)))
            .Select(item => (item.Path, item.Sample, Label: NormalizeSymbolLabel(item.Sample.Label)))
            .GroupBy(item => item.Label, StringComparer.Ordinal);
        var standaloneTraining = new List<(string SampleId, string Label, string Geometry)>();
        var standaloneValidation = new List<(string SampleId, string Label, string Geometry)>();
        foreach (var labelGroup in symbolSamples)
        {
            var unique = labelGroup
                .GroupBy(item => GeometryDigest(item.Sample.Strokes), StringComparer.Ordinal)
                .Select(group => group.OrderBy(item => item.Sample.SampleId, StringComparer.Ordinal).First())
                .OrderBy(item => SeededKey(labelGroup.Key + "\n" + GeometryDigest(item.Sample.Strokes)), StringComparer.Ordinal)
                .ToArray();
            for (int index = 0; index < unique.Length; index++)
            {
                var item = unique[index];
                var entry = (item.Sample.SampleId, labelGroup.Key,
                    GeometryDigest(NormalizeGlyph(item.Sample.Strokes)));
                if (index == 0 && unique.Length > 1) standaloneValidation.Add(entry);
                else standaloneTraining.Add(entry);
            }
        }

        var validationGeometry = standaloneValidation
            .Select(item => item.Geometry)
            .ToHashSet(StringComparer.Ordinal);
        var trainingEntries = standaloneTraining
            .Select(item => new GlyphManifestEntry(item.SampleId, "symbols", [], item.Label, item.Geometry))
            .ToList();
        var trainingPaths = Directory.GetFiles(trainingDirectory, "*.inkml")
            .ToDictionary(path => Path.GetFileNameWithoutExtension(path)!, StringComparer.Ordinal);
        int availableReferences = 0;
        int excludedValidationReferences = 0;
        int syntheticBoundingBoxGlyphs = 0;
        int skippedSyntheticBoundingBoxes = 0;
        foreach (string line in File.ReadLines(referencesPath))
        {
            if (string.IsNullOrWhiteSpace(line)) continue;
            var reference = JsonSerializer.Deserialize<SymbolReference>(line)
                ?? throw new InvalidDataException("Invalid symbols.jsonl row.");
            if (!trainingPaths.TryGetValue(reference.SourceSampleId, out string? sourcePath) || sourcePath is null)
                continue;

            var source = ReadInk(sourcePath);
            if (reference.StrokeIndices.Length == 0
                || reference.StrokeIndices.Any(index => index < 0 || index >= source.Strokes.Count))
                throw new InvalidDataException("Invalid glyph stroke reference: " + reference.SourceSampleId);
            var glyph = reference.StrokeIndices.Select(index => source.Strokes[index]).ToArray();
            string label = NormalizeSymbolLabel(reference.Label);
            string geometry = GeometryDigest(NormalizeGlyph(glyph));
            availableReferences++;
            if (validationGeometry.Contains(geometry))
            {
                excludedValidationReferences++;
                continue;
            }
            trainingEntries.Add(new GlyphManifestEntry(reference.SourceSampleId, "train",
                reference.StrokeIndices, label, geometry));
        }

        string syntheticDirectory = Path.Combine(excerpt, "synthetic");
        string syntheticBoundsPath = Path.Combine(excerpt, "synthetic-bboxes.jsonl");
        if (Directory.Exists(syntheticDirectory) && File.Exists(syntheticBoundsPath))
        {
            var syntheticSamples = Directory.GetFiles(syntheticDirectory, "*.inkml")
                .OrderBy(Path.GetFileName, StringComparer.Ordinal)
                .Select(path => (Path: path, Sample: ReadInk(path)))
                .GroupBy(item => item.Sample.NormalizedLabel, StringComparer.Ordinal)
                .ToDictionary(group => group.Key, group => group.ToArray(), StringComparer.Ordinal);
            var requiredLabels = syntheticSamples.Keys.ToHashSet(StringComparer.Ordinal);
            var boundsByLabel = new Dictionary<string, BBoxExpression>(StringComparer.Ordinal);
            foreach (string line in File.ReadLines(syntheticBoundsPath))
            {
                if (string.IsNullOrWhiteSpace(line)) continue;
                using var document = JsonDocument.Parse(line);
                var root = document.RootElement;
                string normalizedLabel = root.TryGetProperty("normalizedLabel", out var normalizedElement)
                    ? normalizedElement.GetString() ?? "" : "";
                if (normalizedLabel.Length == 0 || !requiredLabels.Contains(normalizedLabel)) continue;

                string label = root.TryGetProperty("label", out var labelElement)
                    ? labelElement.GetString() ?? "" : "";
                var tokens = root.GetProperty("bboxes").EnumerateArray()
                    .Select(box => new BBoxToken(
                        box.GetProperty("token").GetString() ?? "",
                        box.GetProperty("xMin").GetDouble(), box.GetProperty("yMin").GetDouble(),
                        box.GetProperty("xMax").GetDouble(), box.GetProperty("yMax").GetDouble()))
                    .ToArray();
                boundsByLabel.TryAdd(normalizedLabel, new BBoxExpression(label, normalizedLabel, tokens));
            }

            foreach (var (normalizedLabel, samples) in syntheticSamples)
            {
                if (!boundsByLabel.TryGetValue(normalizedLabel, out var expression)) continue;
                foreach (var (sourcePath, sample) in samples)
                {
                    var glyphs = AssignSyntheticGlyphs(sample.Strokes, expression.Tokens);
                    foreach (var glyph in glyphs)
                    {
                        string label = NormalizeSymbolLabel(glyph.Token);
                        if (!IsTrainableGlyphLabel(label))
                        {
                            skippedSyntheticBoundingBoxes++;
                            continue;
                        }
                        string geometry = GeometryDigest(NormalizeGlyph(glyph.Strokes));
                        if (validationGeometry.Contains(geometry))
                        {
                            excludedValidationReferences++;
                            continue;
                        }
                        trainingEntries.Add(new GlyphManifestEntry(sample.SampleId, "synthetic",
                            glyph.StrokeIndices, label, geometry));
                        syntheticBoundingBoxGlyphs++;
                    }
                }
            }
        }

        var uniqueTraining = trainingEntries
            .GroupBy(entry => entry.Label + "\n" + entry.GeometryHash, StringComparer.Ordinal)
            .Select(group => group.OrderBy(entry => entry.Source, StringComparer.Ordinal)
                .ThenBy(entry => entry.SampleId, StringComparer.Ordinal).First())
            .OrderBy(entry => entry.Label, StringComparer.Ordinal)
            .ThenBy(entry => entry.GeometryHash, StringComparer.Ordinal)
            .ToArray();

        Directory.CreateDirectory(outputPath);
        string trainingManifestPath = Path.Combine(outputPath, "glyph-training.jsonl");
        string validationManifestPath = Path.Combine(outputPath, "glyph-validation.jsonl");
        File.WriteAllLines(trainingManifestPath, uniqueTraining.Select(entry => JsonSerializer.Serialize(entry)));
        File.WriteAllLines(validationManifestPath, standaloneValidation
            .OrderBy(entry => entry.SampleId, StringComparer.Ordinal)
            .Select(entry => JsonSerializer.Serialize(new GlyphManifestEntry(
                entry.SampleId, "symbols", [], entry.Label, entry.Geometry))));

        var audit = new
        {
            dataset = ResolveDatasetName(datasetRoot),
            sourceLicense = "CC BY-NC-SA 4.0",
            sourceArchiveSha256 = ResolveSourceArchiveHash(datasetRoot)
                ?? "f1977f120b0efa8abf715ac544b0596b213b099133da99b5e64f946730929269",
            preparation = "symbol-traces-and-official-training-symbol-references-v1",
            trainingManifestSha256 = HashFile(trainingManifestPath),
            trainingGlyphs = uniqueTraining.Length,
            standaloneTrainingGlyphs = standaloneTraining.Count,
            officialTrainingSymbolReferences = availableReferences,
            syntheticInkMlExpressionsWithBoundingBoxes = syntheticBoundingBoxGlyphs,
            skippedSyntheticBoundingBoxes,
            validationManifestSha256 = HashFile(validationManifestPath),
            validationGlyphs = standaloneValidation.Count,
            excludedTrainingReferencesMatchingValidationGeometry = excludedValidationReferences,
            expressionValidationRead = false,
            testSplitRead = false,
        };
        File.WriteAllText(Path.Combine(outputPath, "dataset-audit.json"),
            JsonSerializer.Serialize(audit, JsonOptions));
        Console.WriteLine(JsonSerializer.Serialize(audit, JsonOptions));
        return 0;
    }

    private static int RunBaseline(string datasetRoot, string manifestDirectory, string outputPath)
        => RunBaseline(datasetRoot, manifestDirectory, outputPath, null, "test");

    private static int RunLearnedBaseline(string datasetRoot, string manifestDirectory,
        string modelPath, string outputPath, double maximumLegacyConfidence = 1.0,
        double learnedModelWeight = 1.0)
    {
        if (!double.IsFinite(maximumLegacyConfidence) || maximumLegacyConfidence < 0 || maximumLegacyConfidence > 1)
            throw new ArgumentOutOfRangeException(nameof(maximumLegacyConfidence));
        if (!double.IsFinite(learnedModelWeight) || learnedModelWeight < 0 || learnedModelWeight > 1)
            throw new ArgumentOutOfRangeException(nameof(learnedModelWeight));
        var learnedModel = JsonSerializer.Deserialize<MathInkLearnedSymbolModel>(
            File.ReadAllText(modelPath), JsonOptions)
            ?? throw new InvalidDataException("Invalid learned symbol model.");
        if (learnedModel.Format is not ("math-ink-neural-symbol-classifier-v1" or "math-ink-tree-symbol-classifier-v1"))
            throw new InvalidDataException("Unsupported learned symbol model format: " + learnedModel.Format);
        return RunBaseline(datasetRoot, manifestDirectory, outputPath, null, "validation",
            learnedModel, modelPath, maximumLegacyConfidence, learnedModelWeight);
    }

    private static int RunBaseline(string datasetRoot, string manifestDirectory, string outputPath,
        string? modelPath, string split = "test", MathInkLearnedSymbolModel? learnedModel = null,
        string? learnedModelPath = null, double maximumLegacyConfidenceForLearnedModel = 1.0,
        double learnedModelWeight = 1.0)
    {
        if (modelPath is not null && learnedModel is not null)
            throw new ArgumentException("Choose one trained symbol model format.");
        string excerpt = ResolveExcerpt(datasetRoot);
        string manifestPath = Path.Combine(manifestDirectory, split == "validation" ? "expressions-validation.jsonl" : "expressions-test.jsonl");
        if (!File.Exists(manifestPath)) throw new FileNotFoundException("Run prepare first to create the fixed sample manifest.", manifestPath);
        Directory.CreateDirectory(outputPath);

        var files = ReadManifest(manifestPath);
        var model = modelPath is null ? null : ReadModel(modelPath);
        var firstItem = ReadInk(Path.Combine(excerpt, files[0].Source, files[0].SampleId + ".inkml"));
        for (int warmup = 0; warmup < 3; warmup++)
        {
            if (learnedModel is not null) MathInkRecognizer.RecognizeWithLearnedModel(firstItem.Strokes,
                learnedModel, maximumLegacyConfidence: maximumLegacyConfidenceForLearnedModel,
                learnedModelWeight: learnedModelWeight);
            else if (model is not null) MathInkRecognizer.RecognizeWithPrototypes(firstItem.Strokes, model.Prototypes,
                maximumLegacyConfidenceForPrototypes: model.MaximumLegacyConfidenceForPrototypes ?? 1.0);
            else MathInkRecognizer.Recognize(firstItem.Strokes);
        }
        var rows = new List<ExpressionRow>(files.Count);
        long elapsedTicks = 0;
        int groundTruthParsed = 0, predictionParsed = 0, groundTruthExpressionCount = 0,
            topThree = 0, exact = 0, latexTokenExact = 0, topThreeLatexTokenExact = 0;
        long totalEdit = 0, totalCharacters = 0, expressionEdit = 0, expressionCharacters = 0;
        foreach (var entry in files)
        {
            var item = ReadInk(Path.Combine(excerpt, entry.Source, entry.SampleId + ".inkml"));
            if (item.Strokes.Count == 0 || string.IsNullOrWhiteSpace(item.NormalizedLabel))
                throw new InvalidDataException("Empty input or label: " + item.SampleId);

            bool gtParsed = TryCanonicalizeLatex(item.NormalizedLabel, out string expected, out string groundTruthParseError);
            if (gtParsed) groundTruthParsed++;
            var timer = Stopwatch.StartNew();
            var result = learnedModel is not null
                ? MathInkRecognizer.RecognizeWithLearnedModel(item.Strokes, learnedModel,
                    maximumLegacyConfidence: maximumLegacyConfidenceForLearnedModel,
                    learnedModelWeight: learnedModelWeight)
                : model is not null
                    ? MathInkRecognizer.RecognizeWithPrototypes(item.Strokes, model.Prototypes,
                        maximumLegacyConfidenceForPrototypes: model.MaximumLegacyConfidenceForPrototypes ?? 1.0)
                    : MathInkRecognizer.Recognize(item.Strokes);
            timer.Stop();
            elapsedTicks += timer.ElapsedTicks;
            double recognizerMilliseconds = timer.Elapsed.TotalMilliseconds;

            bool predParsed = TryCanonicalizeExpression(result.Expression, out string actual, out string predictionParseError);
            if (predParsed) predictionParsed++;
            bool isExact = gtParsed && predParsed && string.Equals(expected, actual, StringComparison.Ordinal);
            if (isExact) exact++;
            var expectedTokens = TokenizeLatex(item.NormalizedLabel);
            bool isLatexTokenExact = expectedTokens.SequenceEqual(TokenizeLatex(result.Expression), StringComparer.Ordinal);
            if (isLatexTokenExact) latexTokenExact++;
            bool inTopThree = gtParsed && result.Candidates.Take(3).Any(candidate =>
                TryCanonicalizeExpression(candidate, out string candidateMarkup)
                && string.Equals(expected, candidateMarkup, StringComparison.Ordinal));
            if (inTopThree) topThree++;
            bool inTopThreeLatexTokenExact = result.Candidates.Take(3).Any(candidate =>
                expectedTokens.SequenceEqual(TokenizeLatex(candidate), StringComparer.Ordinal));
            if (inTopThreeLatexTokenExact) topThreeLatexTokenExact++;

            bool expectedExpressionParsed = TryExpressionFromLatex(item.NormalizedLabel, out string expectedExpr);
            if (expectedExpressionParsed) groundTruthExpressionCount++;
            string predictedExpr = result.Expression;
            int distance = Levenshtein(NormalizeText(expectedExpr), NormalizeText(predictedExpr));
            int charCount = Math.Max(1, NormalizeText(expectedExpr).Length);
            totalEdit += distance;
            totalCharacters += charCount;
            if (expectedExpressionParsed)
            {
                expressionEdit += distance;
                expressionCharacters += charCount;
            }
            var structures = predParsed ? StructureCountsFromExpression(result.Expression) : new StructureSummary(0, 0, 0, 0);
            var expectedStructures = gtParsed ? StructureCountsFromLatex(item.NormalizedLabel) : new StructureSummary(0, 0, 0, 0);
            rows.Add(new ExpressionRow(item.SampleId, item.Split, item.Strokes.Count, result.Symbols.Count,
                item.NormalizedLabel, result.Expression, result.Candidates.Take(3).ToArray(), groundTruthParseError,
                predictionParseError, gtParsed, predParsed,
                expectedExpressionParsed, isExact, isLatexTokenExact, inTopThree, inTopThreeLatexTokenExact,
                distance, charCount,
                recognizerMilliseconds, result.Symbols.Count == 0 ? 0 : result.Symbols.Average(symbol => symbol.Confidence),
                expectedStructures.Fractions, expectedStructures.Radicals, expectedStructures.Superscripts, expectedStructures.Subscripts,
                structures.Fractions, structures.Radicals, structures.Superscripts, structures.Subscripts,
                result.Symbols.Select(symbol => $"{symbol.Symbol}:{string.Join("|", symbol.Alternatives.Take(3))}").ToArray()));
        }

        double elapsedMs = elapsedTicks * 1000d / Stopwatch.Frequency;
        double[] sampleLatencies = rows.Select(row => row.RecognizerMilliseconds).Order().ToArray();
        var groundTruthErrors = rows.Where(row => !row.GroundTruthParsed)
            .GroupBy(row => ShortError(row.GroundTruthParseError))
            .OrderByDescending(group => group.Count())
            .Select(group => new { error = group.Key, count = group.Count() }).ToArray();
        var predictionErrors = rows.Where(row => row.GroundTruthParsed && !row.PredictionParsed)
            .GroupBy(row => ShortError(row.PredictionParseError))
            .OrderByDescending(group => group.Count())
            .Select(group => new { error = group.Key, count = group.Count() }).ToArray();
        var strokeBuckets = rows.GroupBy(row => row.StrokeCount switch
            {
                <= 6 => "1-6",
                <= 12 => "7-12",
                <= 24 => "13-24",
                _ => "25+",
            })
            .OrderBy(group => group.Key, StringComparer.Ordinal)
            .Select(group => new
            {
                strokeCount = group.Key,
                sampleCount = group.Count(),
                groundTruthParseCoverage = Rate(group.Count(row => row.GroundTruthParsed), group.Count()),
                exactMatch = Rate(group.Count(row => row.Exact), group.Count()),
                characterErrorRate = group.Sum(row => row.CharacterEditDistance) / (double)Math.Max(1, group.Sum(row => row.GroundTruthCharacters)),
            }).ToArray();
        var commonMistakenSymbols = rows.Where(row => !row.Exact)
            .SelectMany(row => row.Symbols.Select(symbol => symbol.Split(':', 2)[0]))
            .GroupBy(symbol => symbol, StringComparer.Ordinal)
            .OrderByDescending(group => group.Count())
            .ThenBy(group => group.Key, StringComparer.Ordinal)
            .Take(20)
            .Select(group => new { symbol = group.Key, count = group.Count() }).ToArray();
        var byExpectedStructure = new[]
        {
            StructureMetric("fraction", rows.Where(row => row.ExpectedFractionCount > 0)),
            StructureMetric("radical", rows.Where(row => row.ExpectedRadicalCount > 0)),
            StructureMetric("superscript", rows.Where(row => row.ExpectedSuperscriptCount > 0)),
            StructureMetric("subscript", rows.Where(row => row.ExpectedSubscriptCount > 0)),
            StructureMetric("linear-or-flat", rows.Where(row => row.ExpectedFractionCount == 0 && row.ExpectedRadicalCount == 0
                && row.ExpectedSuperscriptCount == 0 && row.ExpectedSubscriptCount == 0)),
        };
        const double expressionExactMatchTarget = 0.95;
        const double recognitionAccuracyTarget = 0.95;
        object modelDescriptor = learnedModel is not null
            ? new
            {
                learnedModel.Format,
                learnedModel.SourceLicense,
                trainingManifestSha256 = learnedModel.TrainingManifestSha256,
                classCount = learnedModel.ClassNames.Length,
                modelPath = Path.GetFullPath(learnedModelPath!),
            }
            : model is null
                ? "MathSymbolClassifier handcrafted normalized point-cloud templates + MathInkRecognizer spatial parser"
                : new
                {
                    model.Format,
                    model.SourceLicense,
                    model.TrainingSamples,
                    model.ClassCount,
                    model.MaximumLegacyConfidenceForPrototypes,
                    modelPath = Path.GetFullPath(modelPath!),
                };
        var metrics = new
        {
            run = model is null && learnedModel is null
                ? split == "validation" ? "baseline-validation-v1" : "baseline-test-v1"
                : learnedModel is null
                    ? split == "validation" ? "prototype-validation-v1" : "prototype-test-v1"
                    : "learned-glyph-classifier-validation-v1",
            evaluationSplit = split,
            evaluationManifestSha256 = HashFile(manifestPath),
            model = modelDescriptor,
            modelBytes = modelPath is not null ? new FileInfo(modelPath).Length
                : learnedModelPath is not null ? new FileInfo(learnedModelPath).Length : 0,
            modelSha256 = modelPath is not null ? HashFile(modelPath)
                : learnedModelPath is not null ? HashFile(learnedModelPath) : null,
            trainingManifestSha256 = model?.TrainingManifestSha256 ?? learnedModel?.TrainingManifestSha256,
            maximumLegacyConfidenceForLearnedModel = learnedModel is null
                ? (double?)null : maximumLegacyConfidenceForLearnedModel,
            learnedModelWeight = learnedModel is null ? (double?)null : learnedModelWeight,
            input = "InkML vector traces, X/Y channels only",
            sampleCount = rows.Count,
            groundTruthParseCoverage = Rate(groundTruthParsed, rows.Count),
            groundTruthExpressionCoverage = Rate(groundTruthExpressionCount, rows.Count),
            predictionMathMlCoverage = Rate(predictionParsed, rows.Count),
            expressionExactMatch = Rate(exact, rows.Count),
            expressionExactMatchTarget,
            expressionExactMatchTargetReached = Rate(exact, rows.Count) >= expressionExactMatchTarget,
            latexTokenExactMatch = Rate(latexTokenExact, rows.Count),
            topThreeLatexTokenExactMatch = Rate(topThreeLatexTokenExact, rows.Count),
            recognitionAccuracy = Rate(latexTokenExact, rows.Count),
            recognitionAccuracyTarget,
            targetReached = Rate(latexTokenExact, rows.Count) >= recognitionAccuracyTarget,
            expressionExactMatchOnParseable = Rate(exact, groundTruthParsed),
            topThreeExactMatch = Rate(topThree, rows.Count),
            characterErrorRate = totalCharacters == 0 ? 1 : (double)totalEdit / totalCharacters,
            characterErrorRateOnGroundTruthExpressionSubset = expressionCharacters == 0 ? 1 : (double)expressionEdit / expressionCharacters,
            totalRecognizerMilliseconds = elapsedMs,
            meanMillisecondsPerFormula = rows.Count == 0 ? 0 : elapsedMs / rows.Count,
            p50MillisecondsPerFormula = Percentile(sampleLatencies, .50),
            p95MillisecondsPerFormula = Percentile(sampleLatencies, .95),
            maximumMillisecondsPerFormula = sampleLatencies.DefaultIfEmpty(0).Max(),
            groundTruthLatexParseErrors = groundTruthErrors,
            predictionParseErrors = predictionErrors,
            byStrokeCount = strokeBuckets,
            byExpectedStructure,
            commonOutputSymbolsInFailedFormulas = commonMistakenSymbols,
            results = rows,
        };
        string reportName = model is null && learnedModel is null ? "baseline.json" : "evaluation.json";
        File.WriteAllLines(Path.Combine(outputPath, "formula-errors.jsonl"), rows.Where(row => !row.Exact)
            .Select(row => JsonSerializer.Serialize(row)));
        File.WriteAllText(Path.Combine(outputPath, reportName), JsonSerializer.Serialize(metrics, JsonOptions));
        Console.WriteLine(JsonSerializer.Serialize(new
        {
            metrics.sampleCount, metrics.groundTruthParseCoverage, metrics.expressionExactMatch,
            metrics.latexTokenExactMatch, metrics.recognitionAccuracy, metrics.targetReached,
            metrics.expressionExactMatchOnParseable, metrics.topThreeExactMatch, metrics.topThreeLatexTokenExactMatch,
            metrics.characterErrorRate,
            metrics.groundTruthExpressionCoverage, metrics.characterErrorRateOnGroundTruthExpressionSubset,
            metrics.meanMillisecondsPerFormula, metrics.groundTruthLatexParseErrors, metrics.predictionParseErrors,
            errorCount = rows.Count(row => !row.Exact), storageBytes = DirectorySize(outputPath)
        }, JsonOptions));
        return 0;
    }

    private static int RunSymbols(string datasetRoot, string manifestDirectory, string outputPath)
    {
        string excerpt = ResolveExcerpt(datasetRoot);
        string trainingManifest = Path.Combine(manifestDirectory, "symbols-train.jsonl");
        string validationManifest = Path.Combine(manifestDirectory, "symbols-validation.jsonl");
        var train = ReadManifest(trainingManifest);
        var validation = ReadManifest(validationManifest);
        var trainingLabels = train.Select(entry => ReadInk(Path.Combine(excerpt, entry.Source, entry.SampleId + ".inkml")))
            .Select(sample => NormalizeSymbolLabel(sample.Label)).Distinct(StringComparer.Ordinal).ToHashSet(StringComparer.Ordinal);
        var rows = new List<SymbolRow>(validation.Count);
        int correct = 0, topThree = 0;
        foreach (var entry in validation)
        {
            var item = ReadInk(Path.Combine(excerpt, entry.Source, entry.SampleId + ".inkml"));
            var scaled = NormalizeGlyph(item.Strokes);
            var ranked = MathSymbolClassifier.Classify(scaled);
            string expected = NormalizeSymbolLabel(item.Label);
            string predicted = ranked.Count == 0 ? "?" : ranked[0].Symbol;
            var alternatives = ranked.Take(3).Select(result => result.Symbol).ToArray();
            bool right = string.Equals(expected, predicted, StringComparison.Ordinal);
            bool withinTop3 = alternatives.Contains(expected, StringComparer.Ordinal);
            if (right) correct++;
            if (withinTop3) topThree++;
            rows.Add(new SymbolRow(item.SampleId, expected, predicted, right, withinTop3,
                ranked.Take(3).Select(result => new { symbol = result.Symbol, score = result.Score }).ToArray(),
                item.Strokes.Count, trainingLabels.Contains(expected)));
        }

        var confusion = rows.Where(row => !row.Correct)
            .GroupBy(row => (row.Expected, row.Predicted))
            .OrderByDescending(group => group.Count())
            .ThenBy(group => group.Key.Expected)
            .Select(group => new { expected = group.Key.Expected, predicted = group.Key.Predicted, count = group.Count() })
            .ToArray();
        var report = new
        {
            run = "baseline-symbols-v1",
            trainingManifestSha256 = HashFile(trainingManifest),
            validationManifestSha256 = HashFile(validationManifest),
            trainSamples = train.Count,
            validationSamples = rows.Count,
            seenLabels = trainingLabels.Count,
            unseenValidationLabels = rows.Count(row => !row.LabelSeenInTraining),
            top1Accuracy = Rate(correct, rows.Count),
            top3Accuracy = Rate(topThree, rows.Count),
            confusion,
            results = rows,
        };
        Directory.CreateDirectory(outputPath);
        File.WriteAllText(Path.Combine(outputPath, "symbol-baseline.json"), JsonSerializer.Serialize(report, JsonOptions));
        Console.WriteLine(JsonSerializer.Serialize(new
        {
            report.trainSamples, report.validationSamples, report.seenLabels, report.unseenValidationLabels,
            report.top1Accuracy, report.top3Accuracy, report.confusion
        }, JsonOptions));
        return 0;
    }

    private static int RunLearnedSymbolEvaluation(string datasetRoot, string manifestDirectory,
        string modelPath, string outputPath, double learnedModelWeight = 1.0)
    {
        if (!double.IsFinite(learnedModelWeight) || learnedModelWeight < 0 || learnedModelWeight > 1)
            throw new ArgumentOutOfRangeException(nameof(learnedModelWeight));
        var model = JsonSerializer.Deserialize<MathInkLearnedSymbolModel>(
            File.ReadAllText(modelPath), JsonOptions)
            ?? throw new InvalidDataException("Invalid learned symbol model.");
        if (model.Format is not ("math-ink-neural-symbol-classifier-v1" or "math-ink-tree-symbol-classifier-v1"))
            throw new InvalidDataException("Unsupported learned symbol model format: " + model.Format);
        string excerpt = ResolveExcerpt(datasetRoot);
        var validation = ReadManifest(Path.Combine(manifestDirectory, "glyph-validation.jsonl"));
        var results = new List<object>(validation.Count);
        int top1 = 0, top3 = 0, top5 = 0, top10 = 0;
        foreach (var entry in validation)
        {
            var sample = ReadInk(Path.Combine(excerpt, entry.Source, entry.SampleId + ".inkml"));
            var ranked = MathSymbolClassifier.Classify(NormalizeGlyph(sample.Strokes), model,
                learnedModelWeight: learnedModelWeight);
            string expected = NormalizeSymbolLabel(sample.Label);
            bool correct = ranked.Count > 0 && string.Equals(ranked[0].Symbol, expected, StringComparison.Ordinal);
            bool within3 = ranked.Take(3).Any(item => item.Symbol == expected);
            bool within5 = ranked.Take(5).Any(item => item.Symbol == expected);
            bool within10 = ranked.Take(8).Any(item => item.Symbol == expected);
            if (correct) top1++;
            if (within3) top3++;
            if (within5) top5++;
            if (within10) top10++;
            results.Add(new
            {
                entry.SampleId,
                Expected = expected,
                Predicted = ranked.FirstOrDefault().Symbol ?? "?",
                Correct = correct,
                TopThree = within3,
                TopFive = within5,
                TopTen = within10,
                Candidates = ranked.Select(item => new { item.Symbol, item.Score }).ToArray(),
            });
        }

        var report = new
        {
            run = "learned-glyph-validation-v1",
            evaluationSplit = "symbol-validation",
            trainingManifestSha256 = model.TrainingManifestSha256,
            validationManifestSha256 = HashFile(Path.Combine(manifestDirectory, "glyph-validation.jsonl")),
            sourceArchiveSha256 = model.SourceArchiveSha256,
            trainingSamples = model.TrainingSamples,
            validationSamples = results.Count,
            classCount = model.ClassNames.Length,
            top1Accuracy = Rate(top1, results.Count),
            top3Accuracy = Rate(top3, results.Count),
            top5Accuracy = Rate(top5, results.Count),
            top10Accuracy = Rate(top10, results.Count),
            learnedModelWeight,
            modelBytes = new FileInfo(modelPath).Length,
            modelSha256 = HashFile(modelPath),
            results,
        };
        Directory.CreateDirectory(outputPath);
        File.WriteAllText(Path.Combine(outputPath, "symbol-evaluation.json"),
            JsonSerializer.Serialize(report, JsonOptions));
        Console.WriteLine(JsonSerializer.Serialize(new
        {
            report.trainingSamples, report.validationSamples, report.classCount,
            report.top1Accuracy, report.top3Accuracy, report.top5Accuracy, report.top10Accuracy,
            report.modelBytes, report.modelSha256,
        }, JsonOptions));
        return 0;
    }

    private static int RunTrain(string datasetRoot, string manifestDirectory, string outputPath,
        int maxPrototypesPerLabel = 3, double maximumLegacyConfidenceForPrototypes = 1.0)
    {
        if (maxPrototypesPerLabel is < 1 or > 16)
            throw new ArgumentOutOfRangeException(nameof(maxPrototypesPerLabel), "Prototype limit must be between 1 and 16 per label.");
        if (!double.IsFinite(maximumLegacyConfidenceForPrototypes)
            || maximumLegacyConfidenceForPrototypes is < 0 or > 1)
            throw new ArgumentOutOfRangeException(nameof(maximumLegacyConfidenceForPrototypes), "Legacy confidence threshold must be between 0 and 1.");
        string excerpt = ResolveExcerpt(datasetRoot);
        string manifestPath = Path.Combine(manifestDirectory, "glyph-training.jsonl");
        if (!File.Exists(manifestPath)) throw new FileNotFoundException("Run prepare first to create the fixed glyph training manifest.", manifestPath);

        var entries = File.ReadAllLines(manifestPath).Where(line => !string.IsNullOrWhiteSpace(line))
            .Select(line => JsonSerializer.Deserialize<GlyphManifestEntry>(line)
                ?? throw new InvalidDataException("Invalid glyph training manifest row."))
            .ToArray();
        var sourceInkCache = new Dictionary<(string Source, string SampleId), InkSampleFile>();
        var trainingPrototypes = entries.Select(entry =>
        {
            var strokes = ReadGlyph(excerpt, entry, sourceInkCache);
            return (Entry: entry, Prototype: MathSymbolClassifier.CreatePrototype(entry.Label, strokes));
        }).ToArray();
        var prototypes = trainingPrototypes.GroupBy(item => item.Prototype.Symbol, StringComparer.Ordinal)
            .OrderBy(group => group.Key, StringComparer.Ordinal)
            .SelectMany(group => SelectRepresentativePrototypes(group.ToArray(), maxPrototypesPerLabel))
            .ToArray();
        var audit = ReadDatasetAudit(manifestDirectory);
        var model = new TrainedSymbolModel(
            "math-ink-prototypes-v1",
            audit.Dataset,
            "CC BY-NC-SA 4.0",
            audit.SourceArchiveSha256,
            HashFile(manifestPath),
            entries.Length,
            prototypes.Select(prototype => prototype.Symbol).Distinct(StringComparer.Ordinal).Count(),
            prototypes,
            maximumLegacyConfidenceForPrototypes);

        Directory.CreateDirectory(outputPath);
        string modelPath = Path.Combine(outputPath, "math-ink-symbols-v1.json");
        File.WriteAllText(modelPath, JsonSerializer.Serialize(model, JsonOptions));
        var report = new
        {
            run = "prototype-training-v1",
            model = Path.GetFileName(modelPath),
            model.Format,
            sourceDataset = model.SourceDataset,
            sourceLicense = model.SourceLicense,
            sourceArchiveSha256 = model.SourceArchiveSha256,
            trainingManifestSha256 = model.TrainingManifestSha256,
            trainingSamples = model.TrainingSamples,
            model.ClassCount,
            maxPrototypesPerLabel,
            maximumLegacyConfidenceForPrototypes,
            prototypeSelection = "deterministic-sampled-medoid-plus-farthest",
            medoidCandidateLimit = 64,
            selectedPrototypes = prototypes.Length,
            modelBytes = new FileInfo(modelPath).Length,
            modelSha256 = HashFile(modelPath),
            prototypeFeatureCount = prototypes.Sum(prototype => prototype.Features.Length),
        };
        File.WriteAllText(Path.Combine(outputPath, "training.json"), JsonSerializer.Serialize(report, JsonOptions));
        Console.WriteLine(JsonSerializer.Serialize(report, JsonOptions));
        return 0;
    }

    private static MathInkSymbolPrototype[] SelectRepresentativePrototypes(
        (GlyphManifestEntry Entry, MathInkSymbolPrototype Prototype)[] samples,
        int maximumCount)
    {
        var ordered = samples.OrderBy(sample => sample.Entry.GeometryHash, StringComparer.Ordinal).ToArray();
        if (ordered.Length <= maximumCount) return ordered.Select(sample => sample.Prototype).ToArray();

        int candidateCount = Math.Min(64, ordered.Length);
        int[] candidateIndices = Enumerable.Range(0, candidateCount)
            .Select(position => (int)Math.Round(position * (ordered.Length - 1d) / Math.Max(1, candidateCount - 1)))
            .Distinct().ToArray();
        int medoidIndex = candidateIndices[0];
        double lowestAverageDistance = double.PositiveInfinity;
        foreach (int candidate in candidateIndices)
        {
            double distanceSum = 0;
            foreach (int other in candidateIndices)
            {
                if (candidate != other)
                    distanceSum += PrototypeDistance(ordered[candidate].Prototype, ordered[other].Prototype);
            }
            double averageDistance = distanceSum / Math.Max(1, candidateIndices.Length - 1);
            if (averageDistance < lowestAverageDistance)
            {
                lowestAverageDistance = averageDistance;
                medoidIndex = candidate;
            }
        }

        var selected = new List<int>(maximumCount) { medoidIndex };
        while (selected.Count < maximumCount)
        {
            int farthestIndex = -1;
            double farthestDistance = double.NegativeInfinity;
            for (int candidate = 0; candidate < ordered.Length; candidate++)
            {
                if (selected.Contains(candidate)) continue;
                double nearestDistance = selected.Min(index => PrototypeDistance(
                    ordered[candidate].Prototype, ordered[index].Prototype));
                if (nearestDistance > farthestDistance)
                {
                    farthestDistance = nearestDistance;
                    farthestIndex = candidate;
                }
            }
            if (farthestIndex < 0) break;
            selected.Add(farthestIndex);
        }

        return selected.Select(index => ordered[index].Prototype).ToArray();
    }

    private static double PrototypeDistance(MathInkSymbolPrototype left, MathInkSymbolPrototype right)
    {
        if (left.Features.Length != right.Features.Length) return double.PositiveInfinity;
        double squaredDistance = 0;
        for (int index = 0; index < left.Features.Length; index++)
        {
            double difference = left.Features[index] - right.Features[index];
            squaredDistance += difference * difference;
        }
        return Math.Sqrt(squaredDistance / left.Features.Length);
    }

    private static int RunSymbolEvaluation(string datasetRoot, string manifestDirectory, string modelPath, string outputPath)
    {
        string excerpt = ResolveExcerpt(datasetRoot);
        var model = ReadModel(modelPath);
        string manifestPath = Path.Combine(manifestDirectory, "glyph-validation.jsonl");
        if (!File.Exists(manifestPath)) throw new FileNotFoundException("Run prepare first to create the fixed glyph validation manifest.", manifestPath);
        var entries = File.ReadAllLines(manifestPath).Where(line => !string.IsNullOrWhiteSpace(line))
            .Select(line => JsonSerializer.Deserialize<GlyphManifestEntry>(line)
                ?? throw new InvalidDataException("Invalid glyph validation manifest row."))
            .ToArray();

        var rows = new List<SymbolRow>(entries.Length);
        int correct = 0, topThree = 0;
        foreach (var entry in entries)
        {
            var strokes = ReadGlyph(excerpt, entry);
            var ranked = MathSymbolClassifier.Classify(strokes, model.Prototypes,
                model.MaximumLegacyConfidenceForPrototypes ?? 1.0);
            string predicted = ranked.Count == 0 ? "?" : ranked[0].Symbol;
            var alternatives = ranked.Take(3).Select(result => result.Symbol).ToArray();
            bool right = string.Equals(entry.Label, predicted, StringComparison.Ordinal);
            bool withinTop3 = alternatives.Contains(entry.Label, StringComparer.Ordinal);
            if (right) correct++;
            if (withinTop3) topThree++;
            rows.Add(new SymbolRow(entry.SampleId, entry.Label, predicted, right, withinTop3,
                ranked.Take(3).Select(result => new { symbol = result.Symbol, score = result.Score }).ToArray(),
                strokes.Count, true));
        }

        var confusion = rows.Where(row => !row.Correct)
            .GroupBy(row => (row.Expected, row.Predicted))
            .OrderByDescending(group => group.Count())
            .ThenBy(group => group.Key.Expected, StringComparer.Ordinal)
            .Select(group => new { expected = group.Key.Expected, predicted = group.Key.Predicted, count = group.Count() })
            .ToArray();
        var report = new
        {
            run = "prototype-symbol-evaluation-v1",
            model = Path.GetFullPath(modelPath),
            validationManifestSha256 = HashFile(manifestPath),
            modelTrainingManifestSha256 = model.TrainingManifestSha256,
            modelSha256 = HashFile(modelPath),
            model.MaximumLegacyConfidenceForPrototypes,
            trainingSamples = model.TrainingSamples,
            validationSamples = rows.Count,
            top1Accuracy = Rate(correct, rows.Count),
            top3Accuracy = Rate(topThree, rows.Count),
            confusion,
            results = rows,
        };
        Directory.CreateDirectory(outputPath);
        File.WriteAllText(Path.Combine(outputPath, "symbol-evaluation.json"), JsonSerializer.Serialize(report, JsonOptions));
        Console.WriteLine(JsonSerializer.Serialize(new
        {
            report.trainingSamples, report.validationSamples, report.top1Accuracy, report.top3Accuracy,
            report.confusion, modelBytes = new FileInfo(modelPath).Length
        }, JsonOptions));
        return 0;
    }

    private static IReadOnlyList<SyntheticGlyph> AssignSyntheticGlyphs(
        IReadOnlyList<MathInkStroke> strokes,
        IReadOnlyList<BBoxToken> tokens)
    {
        var assigned = new List<int>[tokens.Count];
        for (int index = 0; index < assigned.Length; index++) assigned[index] = [];

        foreach (var (stroke, strokeIndex) in strokes.Select((stroke, index) => (stroke, index)))
        {
            int bestTokenIndex = -1;
            double bestTokenArea = double.PositiveInfinity;
            double centerX = stroke.Bounds.CenterX;
            double centerY = stroke.Bounds.CenterY;
            for (int tokenIndex = 0; tokenIndex < tokens.Count; tokenIndex++)
            {
                var token = tokens[tokenIndex];
                if (centerX < token.XMin || centerX > token.XMax || centerY < token.YMin || centerY > token.YMax)
                    continue;
                double tokenArea = Math.Max(1, token.XMax - token.XMin) * Math.Max(1, token.YMax - token.YMin);
                if (tokenArea < bestTokenArea)
                {
                    bestTokenArea = tokenArea;
                    bestTokenIndex = tokenIndex;
                }
            }
            if (bestTokenIndex >= 0) assigned[bestTokenIndex].Add(strokeIndex);
        }

        var result = new List<SyntheticGlyph>();
        for (int tokenIndex = 0; tokenIndex < tokens.Count; tokenIndex++)
        {
            if (assigned[tokenIndex].Count == 0) continue;
            int[] strokeIndices = assigned[tokenIndex].ToArray();
            result.Add(new SyntheticGlyph(tokens[tokenIndex].Token, strokeIndices,
                strokeIndices.Select(index => strokes[index]).ToArray()));
        }
        return result;
    }

    private static bool IsTrainableGlyphLabel(string label)
        => !string.IsNullOrWhiteSpace(label) && label.Length <= 3 && !label.Contains('\\') && label != "?";

    private static int RunComparison(string baselinePath, string validationPath, string outputPath)
    {
        using var baseline = JsonDocument.Parse(File.ReadAllText(baselinePath));
        using var candidate = JsonDocument.Parse(File.ReadAllText(validationPath));
        JsonElement baselineRoot = baseline.RootElement;
        JsonElement candidateRoot = candidate.RootElement;

        double baselineExact = baselineRoot.GetProperty("expressionExactMatch").GetDouble();
        double candidateExact = candidateRoot.GetProperty("expressionExactMatch").GetDouble();
        double baselineRecognitionAccuracy = baselineRoot.TryGetProperty("recognitionAccuracy", out var baselineRecognitionElement)
            ? baselineRecognitionElement.GetDouble() : baselineExact;
        double candidateRecognitionAccuracy = candidateRoot.TryGetProperty("recognitionAccuracy", out var candidateRecognitionElement)
            ? candidateRecognitionElement.GetDouble() : candidateExact;
        double baselineCer = baselineRoot.GetProperty("characterErrorRate").GetDouble();
        double candidateCer = candidateRoot.GetProperty("characterErrorRate").GetDouble();
        double baselineCoverage = baselineRoot.GetProperty("predictionMathMlCoverage").GetDouble();
        double candidateCoverage = candidateRoot.GetProperty("predictionMathMlCoverage").GetDouble();
        double baselineMilliseconds = baselineRoot.GetProperty("meanMillisecondsPerFormula").GetDouble();
        double candidateMilliseconds = candidateRoot.GetProperty("meanMillisecondsPerFormula").GetDouble();
        double baselineP95Milliseconds = baselineRoot.TryGetProperty("p95MillisecondsPerFormula", out var baselineP95Element)
            ? baselineP95Element.GetDouble() : baselineMilliseconds;
        double candidateP95Milliseconds = candidateRoot.TryGetProperty("p95MillisecondsPerFormula", out var candidateP95Element)
            ? candidateP95Element.GetDouble() : candidateMilliseconds;
        long modelBytes = candidateRoot.GetProperty("modelBytes").GetInt64();
        string modelPath = candidateRoot.GetProperty("model").GetProperty("modelPath").GetString()
            ?? throw new InvalidDataException("Validation report does not identify its model artifact.");
        string candidateDirectory = Path.GetDirectoryName(validationPath)!;
        string trainingDirectory = Path.GetDirectoryName(modelPath)!;
        long experimentArtifactBytes = DirectorySize(candidateDirectory)
            + (string.Equals(candidateDirectory, trainingDirectory, StringComparison.OrdinalIgnoreCase)
                ? 0 : DirectorySize(trainingDirectory));
        const double maximumLatencyRatio = 1.25;
        const long maximumArtifactBytes = 512L * 1024 * 1024;
        double meanLatencyRatio = baselineMilliseconds <= 0 ? double.PositiveInfinity : candidateMilliseconds / baselineMilliseconds;
        double p95LatencyRatio = baselineP95Milliseconds <= 0 ? double.PositiveInfinity : candidateP95Milliseconds / baselineP95Milliseconds;
        double latencyRatio = Math.Max(meanLatencyRatio, p95LatencyRatio);
        bool exactDidNotRegress = candidateExact >= baselineExact;
        bool recognitionAccuracyDidNotRegress = candidateRecognitionAccuracy >= baselineRecognitionAccuracy;
        bool cerDidNotRegress = candidateCer <= baselineCer;
        bool coverageDidNotRegress = candidateCoverage >= baselineCoverage;
        bool latencyWithinBudget = latencyRatio <= maximumLatencyRatio;
        bool storageWithinBudget = experimentArtifactBytes <= maximumArtifactBytes;
        bool accepted = exactDidNotRegress && recognitionAccuracyDidNotRegress && cerDidNotRegress
            && coverageDidNotRegress && latencyWithinBudget && storageWithinBudget;
        var report = new
        {
            run = "validation-comparison-v1",
            baseline = Path.GetFullPath(baselinePath),
            candidate = Path.GetFullPath(validationPath),
            baselineExactMatch = baselineExact,
            candidateExactMatch = candidateExact,
            baselineRecognitionAccuracy,
            candidateRecognitionAccuracy,
            baselineCharacterErrorRate = baselineCer,
            candidateCharacterErrorRate = candidateCer,
            baselinePredictionMathMlCoverage = baselineCoverage,
            candidatePredictionMathMlCoverage = candidateCoverage,
            baselineMeanMillisecondsPerFormula = baselineMilliseconds,
            candidateMeanMillisecondsPerFormula = candidateMilliseconds,
            baselineP95MillisecondsPerFormula = baselineP95Milliseconds,
            candidateP95MillisecondsPerFormula = candidateP95Milliseconds,
            meanLatencyRatio,
            p95LatencyRatio,
            latencyRatio,
            maximumLatencyRatio,
            modelBytes,
            experimentArtifactBytes,
            maximumArtifactBytes,
            accuracyTarget = 0.95,
            targetReached = candidateRecognitionAccuracy >= 0.95,
            gates = new
            {
                exactMatchDidNotRegress = exactDidNotRegress,
                recognitionAccuracyDidNotRegress,
                characterErrorRateDidNotRegress = cerDidNotRegress,
                predictionCoverageDidNotRegress = coverageDidNotRegress,
                latencyWithinBudget,
                storageWithinBudget,
            },
            accepted,
        };

        string fullOutputPath = Path.GetFullPath(outputPath);
        Directory.CreateDirectory(Path.GetDirectoryName(fullOutputPath)!);
        File.WriteAllText(fullOutputPath, JsonSerializer.Serialize(report, JsonOptions));
        Console.WriteLine(JsonSerializer.Serialize(report, JsonOptions));
        return 0;
    }

    private static int RunExternalPredictions(string datasetRoot, string manifestDirectory,
        string predictionPath, string outputPath)
        => RunExternalPredictions(datasetRoot, Path.Combine(manifestDirectory, "expressions-validation.jsonl"),
            "validation", predictionPath, outputPath);

    private static int RunExternalPredictions(string datasetRoot, string manifestPath, string evaluationSplit,
        string predictionPath, string outputPath)
    {
        string excerpt = ResolveExcerpt(datasetRoot);
        var manifest = ReadManifest(manifestPath);
        var predictions = File.ReadLines(predictionPath).Where(line => !string.IsNullOrWhiteSpace(line))
            .Select(line => JsonSerializer.Deserialize<ExternalPrediction>(line, JsonOptions)
                ?? throw new InvalidDataException("Invalid external prediction row."))
            .ToDictionary(row => row.SampleId, StringComparer.Ordinal);
        if (predictions.Count != manifest.Count)
            throw new InvalidDataException($"Expected {manifest.Count} external predictions, received {predictions.Count}.");
        var modelMetadata = predictions.Values.First();
        if (predictions.Values.Any(row => !string.Equals(row.Model, modelMetadata.Model, StringComparison.Ordinal)
            || !string.Equals(row.ModelArchiveSha256, modelMetadata.ModelArchiveSha256, StringComparison.Ordinal)))
            throw new InvalidDataException("External prediction rows contain mixed model metadata.");

        var rows = new List<ExternalPredictionRow>(manifest.Count);
        int groundTruthParsed = 0, predictionParsed = 0, exact = 0, latexTokenExact = 0,
            latexTokenExactOnParseable = 0, topThreeExact = 0, topFiveExact = 0,
            topTenExact = 0, topTwentyExact = 0, topFiveLatexExact = 0, topTenLatexExact = 0,
            topTwentyLatexExact = 0;
        long characterEdits = 0, characterCount = 0, tokenEdits = 0, tokenCount = 0;
        var latencies = new double[manifest.Count];
        for (int index = 0; index < manifest.Count; index++)
        {
            var entry = manifest[index];
            if (!predictions.TryGetValue(entry.SampleId, out var prediction))
                throw new InvalidDataException("Missing external prediction for " + entry.SampleId);

            var sample = ReadInk(Path.Combine(excerpt, entry.Source, entry.SampleId + ".inkml"));
            bool expectedParsed = TryCanonicalizeLatex(sample.NormalizedLabel, out string expectedMarkup, out string expectedError);
            if (expectedParsed) groundTruthParsed++;
            bool actualParsed = TryCanonicalizeLatex(prediction.Prediction, out string actualMarkup, out string actualError);
            if (actualParsed) predictionParsed++;
            bool isExact = expectedParsed && actualParsed && string.Equals(expectedMarkup, actualMarkup, StringComparison.Ordinal);
            if (isExact) exact++;
            var expectedTokens = TokenizeLatex(sample.NormalizedLabel);
            var predictedLatexTokens = TokenizeLatex(prediction.Prediction);
            bool isLatexTokenExact = expectedTokens.SequenceEqual(predictedLatexTokens, StringComparer.Ordinal);
            if (isLatexTokenExact) latexTokenExact++;
            if (expectedParsed && isLatexTokenExact) latexTokenExactOnParseable++;
            var candidateRows = prediction.Candidates?.ToArray()
                ?? [new ExternalCandidate(prediction.Prediction, prediction.Tokens, 0)];
            var candidateMarkupRows = candidateRows.Select(candidate =>
            {
                bool parsed = TryCanonicalizeLatex(candidate.Prediction, out string markup, out _);
                return (Parsed: parsed, Markup: markup);
            }).ToArray();
            var candidateExactMatches = candidateMarkupRows.Select(candidate =>
                candidate.Parsed
                && expectedParsed && string.Equals(expectedMarkup, candidate.Markup, StringComparison.Ordinal)).ToArray();
            var candidateLatexExactMatches = candidateRows.Select(candidate =>
                expectedTokens.SequenceEqual(TokenizeLatex(candidate.Prediction), StringComparer.Ordinal)).ToArray();
            var annotatedCandidates = candidateRows.Select((candidate, index) =>
                candidate with { IsParseable = candidateMarkupRows[index].Parsed }).ToArray();
            bool withinTopThree = candidateExactMatches.Take(3).Any(match => match);
            bool withinTopFive = candidateExactMatches.Take(5).Any(match => match);
            bool withinTopTen = candidateExactMatches.Take(10).Any(match => match);
            bool withinTopTwenty = candidateExactMatches.Take(20).Any(match => match);
            bool withinTopFiveLatex = candidateLatexExactMatches.Take(5).Any(match => match);
            bool withinTopTenLatex = candidateLatexExactMatches.Take(10).Any(match => match);
            bool withinTopTwentyLatex = candidateLatexExactMatches.Take(20).Any(match => match);
            if (withinTopThree) topThreeExact++;
            if (withinTopFive) topFiveExact++;
            if (withinTopTen) topTenExact++;
            if (withinTopTwenty) topTwentyExact++;
            if (withinTopFiveLatex) topFiveLatexExact++;
            if (withinTopTenLatex) topTenLatexExact++;
            if (withinTopTwentyLatex) topTwentyLatexExact++;

            bool expectedExpressionParsed = TryExpressionFromLatex(sample.NormalizedLabel, out string expectedExpression);
            bool actualExpressionParsed = TryExpressionFromLatex(prediction.Prediction, out string actualExpression);
            int characterDistance = Levenshtein(NormalizeText(expectedExpression), NormalizeText(actualExpression));
            int expectedCharacters = Math.Max(1, NormalizeText(expectedExpression).Length);
            characterEdits += characterDistance;
            characterCount += expectedCharacters;

            var predictedTokens = prediction.Tokens?.ToArray() ?? TokenizeLatex(prediction.Prediction);
            int tokenDistance = Levenshtein(expectedTokens, predictedTokens);
            tokenEdits += tokenDistance;
            tokenCount += Math.Max(1, expectedTokens.Length);
            latencies[index] = prediction.Milliseconds;
            rows.Add(new ExternalPredictionRow(entry.SampleId, sample.NormalizedLabel, prediction.Prediction,
                expectedParsed, actualParsed, expectedError, actualError, isExact, isLatexTokenExact,
                expectedExpressionParsed, actualExpressionParsed, characterDistance, expectedCharacters, tokenDistance,
                expectedTokens.Length, prediction.Milliseconds, withinTopThree, withinTopFive, withinTopTen, withinTopTwenty,
                withinTopFiveLatex, withinTopTenLatex, withinTopTwentyLatex,
                prediction.Tokens ?? Array.Empty<string>(), annotatedCandidates,
                candidateExactMatches, candidateLatexExactMatches));
        }

        var orderedLatencies = latencies.Order().ToArray();
        var report = new
        {
                run = "external-onnx-candidate-scoring-v1",
            evaluationSplit,
            evaluationManifestSha256 = HashFile(manifestPath),
            predictionFileSha256 = HashFile(predictionPath),
            model = new
            {
                Format = modelMetadata.Model,
                modelPath = Path.GetFullPath(modelMetadata.ModelArchivePath),
                sourceLicense = modelMetadata.ModelLicense,
            },
            modelBytes = new FileInfo(modelMetadata.ModelArchivePath).Length,
            modelSha256 = modelMetadata.ModelArchiveSha256,
            sampleCount = rows.Count,
            groundTruthMathMlCoverage = Rate(groundTruthParsed, rows.Count),
            predictionMathMlCoverage = Rate(predictionParsed, rows.Count),
            expressionExactMatch = Rate(exact, rows.Count),
            latexTokenExactMatch = Rate(latexTokenExact, rows.Count),
            latexTokenExactMatchOnParseable = Rate(latexTokenExactOnParseable, groundTruthParsed),
            topThreeExactMatch = Rate(topThreeExact, rows.Count),
            topFiveExactMatch = Rate(topFiveExact, rows.Count),
            topTenExactMatch = Rate(topTenExact, rows.Count),
            topTwentyExactMatch = Rate(topTwentyExact, rows.Count),
            topFiveLatexTokenExactMatch = Rate(topFiveLatexExact, rows.Count),
            topTenLatexTokenExactMatch = Rate(topTenLatexExact, rows.Count),
            topTwentyLatexTokenExactMatch = Rate(topTwentyLatexExact, rows.Count),
            expressionExactMatchTarget = 0.95,
            expressionExactMatchTargetReached = Rate(exact, rows.Count) >= 0.95,
            recognitionAccuracy = Rate(latexTokenExact, rows.Count),
            recognitionAccuracyTarget = 0.95,
            targetReached = Rate(latexTokenExact, rows.Count) >= 0.95,
            expressionExactMatchOnParseable = Rate(exact, groundTruthParsed),
            characterErrorRate = characterCount == 0 ? 1 : (double)characterEdits / characterCount,
            tokenErrorRate = tokenCount == 0 ? 1 : (double)tokenEdits / tokenCount,
            meanMillisecondsPerFormula = latencies.Length == 0 ? 0 : latencies.Average(),
            p50MillisecondsPerFormula = Percentile(orderedLatencies, .50),
            p95MillisecondsPerFormula = Percentile(orderedLatencies, .95),
            groundTruthLatexParseErrors = rows.Where(row => !row.GroundTruthParsed)
                .GroupBy(row => ShortError(row.GroundTruthParseError))
                .OrderByDescending(group => group.Count())
                .Select(group => new { error = group.Key, count = group.Count() }).ToArray(),
            predictionLatexParseErrors = rows.Where(row => row.GroundTruthParsed && !row.PredictionParsed)
                .GroupBy(row => ShortError(row.PredictionParseError))
                .OrderByDescending(group => group.Count())
                .Select(group => new { error = group.Key, count = group.Count() }).ToArray(),
            results = rows,
        };

        Directory.CreateDirectory(outputPath);
        File.WriteAllText(Path.Combine(outputPath, "evaluation.json"), JsonSerializer.Serialize(report, JsonOptions));
        File.WriteAllLines(Path.Combine(outputPath, "formula-errors.jsonl"), rows.Where(row => !row.Exact)
            .Select(row => JsonSerializer.Serialize(row)));
        Console.WriteLine(JsonSerializer.Serialize(new
        {
            report.sampleCount, report.groundTruthMathMlCoverage, report.predictionMathMlCoverage,
            report.expressionExactMatch, report.latexTokenExactMatch, report.recognitionAccuracy,
            report.targetReached, report.expressionExactMatchOnParseable, report.characterErrorRate,
            report.topThreeExactMatch, report.topFiveExactMatch, report.topTenExactMatch,
            report.topTwentyExactMatch, report.topFiveLatexTokenExactMatch, report.topTenLatexTokenExactMatch,
            report.topTwentyLatexTokenExactMatch, report.tokenErrorRate,
            report.meanMillisecondsPerFormula, report.p95MillisecondsPerFormula,
            report.predictionLatexParseErrors, storageBytes = DirectorySize(outputPath),
        }, JsonOptions));
        return 0;
    }

    private static string[] TokenizeLatex(string latex)
        => Regex.Matches(latex ?? "", @"\\[a-zA-Z]+|\\.|\S")
            .Select(match => match.Value).ToArray();

    private static int Levenshtein(IReadOnlyList<string> first, IReadOnlyList<string> second)
    {
        int[] previous = Enumerable.Range(0, second.Count + 1).ToArray();
        int[] current = new int[second.Count + 1];
        for (int i = 1; i <= first.Count; i++)
        {
            current[0] = i;
            for (int j = 1; j <= second.Count; j++)
                current[j] = Math.Min(Math.Min(current[j - 1] + 1, previous[j] + 1),
                    previous[j - 1] + (string.Equals(first[i - 1], second[j - 1], StringComparison.Ordinal) ? 0 : 1));
            (previous, current) = (current, previous);
        }
        return previous[second.Count];
    }

    private static IReadOnlyList<MathInkStroke> ReadGlyph(string excerpt, GlyphManifestEntry entry,
        Dictionary<(string Source, string SampleId), InkSampleFile>? sourceInkCache = null)
    {
        if (entry.Source == "symbols")
        {
            var sample = ReadInk(Path.Combine(excerpt, "symbols", entry.SampleId + ".inkml"));
            return NormalizeGlyph(sample.Strokes);
        }

        if (entry.Source is not ("train" or "synthetic"))
            throw new InvalidDataException("Unknown glyph source " + entry.Source);
        var key = (entry.Source, entry.SampleId);
        InkSampleFile expression;
        if (sourceInkCache is not null && sourceInkCache.TryGetValue(key, out var cached))
        {
            expression = cached;
        }
        else
        {
            expression = ReadInk(Path.Combine(excerpt, entry.Source, entry.SampleId + ".inkml"));
            sourceInkCache?.Add(key, expression);
        }
        if (entry.StrokeIndices.Length == 0 || entry.StrokeIndices.Any(index => index < 0 || index >= expression.Strokes.Count))
            throw new InvalidDataException("Invalid glyph stroke reference " + entry.SampleId);
        return NormalizeGlyph(entry.StrokeIndices.Select(index => expression.Strokes[index]).ToArray());
    }

    private static TrainedSymbolModel ReadModel(string modelPath)
    {
        var model = JsonSerializer.Deserialize<TrainedSymbolModel>(File.ReadAllText(modelPath), JsonOptions)
            ?? throw new InvalidDataException("Invalid prototype model.");
        if (!string.Equals(model.Format, "math-ink-prototypes-v1", StringComparison.Ordinal))
            throw new InvalidDataException("Unsupported prototype model format: " + (model.Format ?? "<null>"));
        if (model.Prototypes is null || model.Prototypes.Length == 0)
            throw new InvalidDataException("Prototype model contains no prototypes.");
        int invalidFeatures = model.Prototypes.Count(prototype => prototype.Features is null || prototype.Features.Length != 96);
        if (invalidFeatures > 0)
            throw new InvalidDataException($"Prototype model contains {invalidFeatures} prototypes with invalid feature vectors.");
        return model;
    }

    private static DatasetAudit ReadDatasetAudit(string manifestDirectory)
    {
        string auditPath = Path.Combine(manifestDirectory, "dataset-audit.json");
        return JsonSerializer.Deserialize<DatasetAudit>(File.ReadAllText(auditPath), JsonOptions)
            ?? throw new InvalidDataException("Invalid dataset audit manifest.");
    }

    private static string HashFile(string path)
    {
        using var stream = File.OpenRead(path);
        return Convert.ToHexString(SHA256.HashData(stream)).ToLowerInvariant();
    }

    private static string ShortError(string error)
    {
        if (string.IsNullOrWhiteSpace(error)) return "unspecified";
        error = error.Replace('\r', ' ').Replace('\n', ' ').Trim();
        if (error.Contains("不支持的符号", StringComparison.Ordinal))
        {
            var match = Regex.Match(error, "不支持的符号\\s*(.*?)[,，]位置");
            return match.Success ? "unsupported symbol: " + match.Groups[1].Value : "unsupported symbol";
        }
        if (error.Contains("MathML 结构", StringComparison.Ordinal)) return "unsupported MathML structure";
        if (error.Contains("缺少右括号", StringComparison.Ordinal)) return "missing closing parenthesis";
        if (error.Contains("无法排版的符号", StringComparison.Ordinal)) return "unrenderable symbol";
        if (error.Contains("括号不匹配", StringComparison.Ordinal) || error.Contains("括号", StringComparison.Ordinal))
            return "mismatched parentheses";
        if (error.Contains("需要数字", StringComparison.Ordinal)) return "missing operand";
        return error.Length <= 100 ? error : error[..100];
    }

    private static string ResolveExcerpt(string datasetRoot)
    {
        string nested = Path.Combine(datasetRoot, "mathwriting-2024-excerpt");
        return Directory.Exists(nested) ? nested : datasetRoot;
    }

    private static string ResolveDatasetName(string datasetRoot)
    {
        string? parent = Path.GetDirectoryName(datasetRoot);
        foreach (string directory in new[] { datasetRoot, parent }.OfType<string>())
        {
            string sampleAudit = Path.Combine(directory, "sample-audit.json");
            if (!File.Exists(sampleAudit)) continue;
            using var document = JsonDocument.Parse(File.ReadAllText(sampleAudit));
            if (document.RootElement.TryGetProperty("dataset", out var datasetElement)
                && datasetElement.ValueKind == JsonValueKind.String)
                return datasetElement.GetString() ?? "Google MathWriting 2024";
        }

        return Path.GetFileName(ResolveExcerpt(datasetRoot)).Contains("excerpt", StringComparison.OrdinalIgnoreCase)
            ? "Google MathWriting 2024 excerpt"
            : "Google MathWriting 2024";
    }

    private static string? ResolveSourceArchiveHash(string datasetRoot)
    {
        string? parent = Path.GetDirectoryName(datasetRoot);
        var directories = new[] { datasetRoot, parent }
            .OfType<string>()
            .Distinct(StringComparer.OrdinalIgnoreCase);

        foreach (string directory in directories)
        {
            string sampleAudit = Path.Combine(directory, "sample-audit.json");
            if (File.Exists(sampleAudit))
            {
                using var document = JsonDocument.Parse(File.ReadAllText(sampleAudit));
                if (document.RootElement.TryGetProperty("archiveSha256", out var hashElement)
                    && hashElement.ValueKind == JsonValueKind.String)
                    return hashElement.GetString();
            }

            foreach (string archiveName in new[] { "mathwriting-2024-excerpt.tgz", "mathwriting-2024.tgz" })
            {
                string archivePath = Path.Combine(directory, archiveName);
                if (File.Exists(archivePath)) return HashFile(archivePath);
            }
        }

        return null;
    }

    private static void WriteManifest(string name, IEnumerable<ManifestEntry> entries, string folder)
    {
        File.WriteAllLines(Path.Combine(folder, name), entries.OrderBy(entry => entry.SampleId, StringComparer.Ordinal)
            .Select(entry => JsonSerializer.Serialize(entry)));
    }

    private static ManifestEntry Manifest(InkSampleFile sample, string split) =>
        new(sample.SampleId, split, Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(sample.NormalizedLabel + "\n" + sample.SampleId)))
            .ToLowerInvariant());

    private static List<ManifestEntry> ReadManifest(string path)
        => File.ReadAllLines(path).Where(line => !string.IsNullOrWhiteSpace(line))
            .Select(line => JsonSerializer.Deserialize<ManifestEntry>(line) ?? throw new InvalidDataException("Invalid manifest row."))
            .ToList();

    private static InkSampleFile ReadInk(string path)
    {
        var document = XDocument.Load(path, LoadOptions.None);
        string Annotation(string type) => document.Root?.Elements(InkMl + "annotation")
            .FirstOrDefault(element => string.Equals((string?)element.Attribute("type"), type, StringComparison.Ordinal))?.Value.Trim() ?? "";
        string[] channels = document.Root?.Element(InkMl + "traceFormat")?.Elements(InkMl + "channel")
            .Select(element => (string?)element.Attribute("name") ?? "").ToArray() ?? [];
        int xIndex = Array.FindIndex(channels, name => name.Equals("X", StringComparison.OrdinalIgnoreCase));
        int yIndex = Array.FindIndex(channels, name => name.Equals("Y", StringComparison.OrdinalIgnoreCase));
        if (xIndex < 0 || yIndex < 0) throw new InvalidDataException("InkML is missing X or Y channels: " + path);

        var strokes = new List<MathInkStroke>();
        foreach (var trace in document.Root?.Elements(InkMl + "trace") ?? [])
        {
            var points = new List<InkSample>();
            foreach (string tuple in trace.Value.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            {
                var values = tuple.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
                if (values.Length <= Math.Max(xIndex, yIndex)) continue;
                if (!double.TryParse(values[xIndex], NumberStyles.Float, CultureInfo.InvariantCulture, out double x)
                    || !double.TryParse(values[yIndex], NumberStyles.Float, CultureInfo.InvariantCulture, out double y)
                    || !double.IsFinite(x) || !double.IsFinite(y)) continue;
                points.Add(new InkSample(x, y));
            }
            if (points.Count > 0) strokes.Add(new MathInkStroke(strokes.Count, points));
        }
        return new InkSampleFile(Path.GetFileNameWithoutExtension(path), Annotation("splitTagOriginal"),
            Annotation("label"), Annotation("normalizedLabel") is { Length: > 0 } normalized ? normalized : Annotation("label"),
            strokes);
    }

    private static IReadOnlyList<MathInkStroke> NormalizeGlyph(IReadOnlyList<MathInkStroke> strokes)
    {
        var bounds = strokes.Select(stroke => stroke.Bounds).Aggregate(InkBounds.Empty, (left, right) => left.Union(right));
        double scale = bounds.Height > 1 ? 48 / bounds.Height : bounds.Width > 1 ? 40 / bounds.Width : 1;
        return strokes.Select(stroke => new MathInkStroke(stroke.Id, stroke.Points.Select(point =>
            new InkSample((point.X - bounds.Left) * scale, (point.Y - bounds.Top) * scale)).ToArray())).ToArray();
    }

    private static string NormalizeSymbolLabel(string label)
    {
        label = label.Trim();
        if (SymbolAliases.TryGetValue(label, out var alias)) return alias;
        if (LatexToMathML.TryConvert(label, out string mathMl, out _, out _))
        {
            try { return MathMarkup.ToExpression(mathMl); }
            catch (FormatException) { }
        }
        return label.Replace("\\{", "{").Replace("\\}", "}");
    }

    private static bool TryCanonicalizeLatex(string latex, out string markup, out string error)
    {
        markup = "";
        if (!LatexToMathML.TryConvert(latex, out string mathMl, out error, out _)) return false;
        try
        {
            markup = CanonicalMarkup(mathMl);
            return true;
        }
        catch (FormatException exception)
        {
            error = exception.Message;
            return false;
        }
    }

    private static bool TryCanonicalizeExpression(string expression, out string markup)
        => TryCanonicalizeExpression(expression, out markup, out _);

    private static bool TryCanonicalizeExpression(string expression, out string markup, out string error)
    {
        markup = "";
        error = "";
        if (string.IsNullOrWhiteSpace(expression))
        {
            error = "Empty expression";
            return false;
        }
        try
        {
            markup = CanonicalMarkup(MathMarkup.ToMathML(expression));
            return true;
        }
        catch (FormatException exception)
        {
            error = exception.Message;
            return false;
        }
    }

    private static string CanonicalMarkup(string markup)
    {
        var document = XDocument.Parse(markup);
        return document.Root is null ? "" : CanonicalMathNode(document.Root);
    }

    private static string CanonicalMathNode(XElement element)
    {
        string name = element.Name.LocalName;
        if (name is "annotation" or "annotation-xml" or "mspace") return "";
        if (name is "math" or "semantics" or "mrow" or "mstyle")
            return string.Concat(element.Elements().Select(CanonicalMathNode));
        if (name is "mi" or "mn" or "mo" or "mtext" or "ms")
        {
            string value = string.Concat(element.Nodes().OfType<XText>().Select(node => node.Value))
                .Normalize(NormalizationForm.FormKC).Trim();
            return name + value.Length.ToString(CultureInfo.InvariantCulture) + ":" + value;
        }
        return name + "(" + string.Concat(element.Elements().Select(CanonicalMathNode)) + ")";
    }

    private static bool TryExpressionFromLatex(string latex, out string expression)
    {
        expression = latex;
        if (!LatexToMathML.TryConvert(latex, out string mathMl, out _, out _)) return false;
        try
        {
            expression = MathMarkup.ToExpression(mathMl);
            return true;
        }
        catch (FormatException) { return false; }
    }

    private static string NormalizeText(string value) =>
        string.Concat((value ?? "").Normalize(NormalizationForm.FormKC).Where(character => !char.IsWhiteSpace(character)))
            .Replace("×", "*").Replace("·", "*").Replace("÷", "/").Replace("−", "-");

    private static int Levenshtein(string first, string second)
    {
        int[] previous = Enumerable.Range(0, second.Length + 1).ToArray();
        int[] current = new int[second.Length + 1];
        for (int i = 1; i <= first.Length; i++)
        {
            current[0] = i;
            for (int j = 1; j <= second.Length; j++)
                current[j] = Math.Min(Math.Min(current[j - 1] + 1, previous[j] + 1),
                    previous[j - 1] + (first[i - 1] == second[j - 1] ? 0 : 1));
            (previous, current) = (current, previous);
        }
        return previous[second.Length];
    }

    private static StructureSummary StructureCounts(string markup)
    {
        var names = XDocument.Parse(markup).Descendants().Select(element => element.Name.LocalName).ToArray();
        return new(names.Count(name => name == "mfrac"), names.Count(name => name is "msqrt" or "mroot"),
            names.Count(name => name is "msup" or "msubsup"), names.Count(name => name is "msub" or "msubsup"));
    }

    private static StructureSummary StructureCountsFromLatex(string latex)
        => LatexToMathML.TryConvert(latex, out string mathMl, out _, out _)
            ? StructureCounts(mathMl)
            : new StructureSummary(0, 0, 0, 0);

    private static StructureSummary StructureCountsFromExpression(string expression)
    {
        try { return StructureCounts(MathMarkup.ToMathML(expression)); }
        catch (FormatException) { return new StructureSummary(0, 0, 0, 0); }
    }

    private static MetricBucket StructureMetric(string structure, IEnumerable<ExpressionRow> source)
    {
        var rows = source.ToArray();
        return new MetricBucket(structure, rows.Length, Rate(rows.Count(row => row.Exact), rows.Length),
            rows.Sum(row => row.CharacterEditDistance) / (double)Math.Max(1, rows.Sum(row => row.GroundTruthCharacters)));
    }

    private static string GeometryDigest(IReadOnlyList<MathInkStroke> strokes)
    {
        var bounds = strokes.Select(stroke => stroke.Bounds).Aggregate(InkBounds.Empty, (left, right) => left.Union(right));
        double scale = Math.Max(bounds.Width, bounds.Height) > 1 ? 128 / Math.Max(bounds.Width, bounds.Height) : 1;
        var builder = new StringBuilder();
        foreach (var stroke in strokes)
        {
            builder.Append('[');
            foreach (var point in stroke.Points)
                builder.Append(Math.Round((point.X - bounds.Left) * scale, 0).ToString(CultureInfo.InvariantCulture))
                    .Append(',').Append(Math.Round((point.Y - bounds.Top) * scale, 0).ToString(CultureInfo.InvariantCulture)).Append(';');
            builder.Append(']');
        }
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(builder.ToString()))).ToLowerInvariant();
    }

    private static string SeededKey(string value) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes("math-ink-eval-v1\n" + value))).ToLowerInvariant();
    private static double Rate(int numerator, int denominator) => denominator == 0 ? 0 : (double)numerator / denominator;

    private static double Percentile(double[] sortedValues, double percentile)
    {
        if (sortedValues.Length == 0) return 0;
        int index = Math.Clamp((int)Math.Ceiling(percentile * (sortedValues.Length - 1)), 0, sortedValues.Length - 1);
        return sortedValues[index];
    }

    private static long DirectorySize(string path) => Directory.Exists(path)
        ? Directory.EnumerateFiles(path, "*", SearchOption.AllDirectories).Sum(file => new FileInfo(file).Length)
        : 0;

    private enum DatasetSplit { Symbols, Train, Synthetic, Validation, Test }
    private static string DirectoryName(this DatasetSplit split) => split switch
    {
        DatasetSplit.Symbols => "symbols", DatasetSplit.Train => "train", DatasetSplit.Synthetic => "synthetic",
        DatasetSplit.Validation => "valid", DatasetSplit.Test => "test", _ => throw new ArgumentOutOfRangeException(nameof(split))
    };

    private sealed record InkSampleFile(string SampleId, string Split, string Label, string NormalizedLabel, IReadOnlyList<MathInkStroke> Strokes);
    private sealed record ManifestEntry(string SampleId, string Source, string LabelHash);
    private sealed record ExternalCandidate(string Prediction, IReadOnlyList<string>? Tokens, double Score,
        bool? IsParseable = null);
    private sealed record ExternalPrediction(string SampleId, string Prediction, IReadOnlyList<string>? Tokens,
        IReadOnlyList<ExternalCandidate>? Candidates, double Milliseconds, string Model, string ModelArchivePath,
        string ModelArchiveSha256, string ModelLicense);
    private sealed record ExternalPredictionRow(string SampleId, string GroundTruthLatex, string Prediction,
        bool GroundTruthParsed, bool PredictionParsed, string GroundTruthParseError, string PredictionParseError,
        bool Exact, bool LatexTokenExact, bool GroundTruthExpressionParsed, bool PredictionExpressionParsed,
        int CharacterEditDistance,
        int GroundTruthCharacters, int TokenEditDistance, int GroundTruthTokens, double Milliseconds,
        bool InTopThree, bool InTopFive, bool InTopTen, bool InTopTwenty,
        bool InTopFiveLatexTokenExact, bool InTopTenLatexTokenExact, bool InTopTwentyLatexTokenExact,
        IReadOnlyList<string> Tokens, IReadOnlyList<ExternalCandidate> Candidates,
        IReadOnlyList<bool> CandidateExactMatches, IReadOnlyList<bool> CandidateLatexTokenExactMatches);
    private sealed record GlyphManifestEntry(string SampleId, string Source, int[] StrokeIndices, string Label, string GeometryHash);
    private sealed record BBoxExpression(string Label, string NormalizedLabel, IReadOnlyList<BBoxToken> Tokens);
    private sealed record BBoxToken(string Token, double XMin, double YMin, double XMax, double YMax);
    private sealed record SyntheticGlyph(string Token, int[] StrokeIndices, IReadOnlyList<MathInkStroke> Strokes);
    private sealed record SymbolReference(
        [property: JsonPropertyName("sourceSampleId")] string SourceSampleId,
        [property: JsonPropertyName("strokeIndices")] int[] StrokeIndices,
        [property: JsonPropertyName("label")] string Label);
    private sealed record DatasetAudit(string Dataset, string? SourceArchiveSha256);
    private sealed record TrainedSymbolModel(string Format, string SourceDataset, string SourceLicense,
        string? SourceArchiveSha256, string TrainingManifestSha256, int TrainingSamples, int ClassCount,
        MathInkSymbolPrototype[] Prototypes, double? MaximumLegacyConfidenceForPrototypes = null);
    private sealed record StructureSummary(int Fractions, int Radicals, int Superscripts, int Subscripts);
    private sealed record MetricBucket(string Structure, int SampleCount, double ExactMatch, double CharacterErrorRate);
    private sealed record ExpressionRow(string SampleId, string Split, int StrokeCount, int SymbolCount,
        string GroundTruthLatex, string Prediction, IReadOnlyList<string> Candidates, string GroundTruthParseError,
        string PredictionParseError, bool GroundTruthParsed, bool PredictionParsed, bool GroundTruthExpressionParsed,
        bool Exact, bool LatexTokenExact, bool InTopThree, bool InTopThreeLatexTokenExact,
        int CharacterEditDistance, int GroundTruthCharacters, double RecognizerMilliseconds, double MeanSymbolConfidence,
        int ExpectedFractionCount, int ExpectedRadicalCount, int ExpectedSuperscriptCount, int ExpectedSubscriptCount,
        int FractionCount, int RadicalCount, int SuperscriptCount, int SubscriptCount,
        IReadOnlyList<string> Symbols);
    private sealed record SymbolRow(string SampleId, string Expected, string Predicted, bool Correct, bool InTopThree,
        IReadOnlyList<object> TopThree, int StrokeCount, bool LabelSeenInTraining);
}
