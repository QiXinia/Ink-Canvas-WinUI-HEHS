using InkCanvas.Core.Ink;
using InkCanvas.Pdf;
using PdfSharp.Drawing;
using PdfSharp.Pdf;
using Xunit;

namespace InkCanvas.Core.Tests;

public sealed class PdfLegacyIdentityTests
{
    // Old Harmony serialized the same session-local four bytes in each quarter of the GUID.
    private static readonly Guid Legacy = new(Enumerable.Repeat(new byte[] { 83, 178, 240, 6 }, 4).SelectMany(x => x).ToArray());

    private static InkStroke Mark(Guid id, float x, long? order = null, float tilt = 4)
    {
        var stroke = new InkStroke(new() { BaseWidth = 3, TaperKind = TaperKind.None }) { Id = id, LayerOrder = order };
        stroke.RestorePoints(new InkPoint[] { new InkPoint(x, 10, .25f, 2, 0, true, tilt, -3),
            new InkPoint(x + 5, 36, .65f, 3, 97, true, 22, -37) });
        stroke.Complete();
        return stroke;
    }

    private static void AddSheet(PdfDocument document, params InkStroke[][] stamps)
    {
        var page = document.AddPage();
        var geometry = new PdfPageGeometry(0, 0, 300, 200, 0);
        page.Width = XUnit.FromPoint(geometry.Width);
        page.Height = XUnit.FromPoint(geometry.Height);
        foreach (var stamp in stamps)
            PdfAnnotationFile.AddEditableInk(document, page, stamp, geometry, geometry, default);
    }

    [Fact]
    public async Task CrossSessionFragmentsSurviveASecondSaveAndIndependentErasure()
    {
        string root = Directory.CreateTempSubdirectory("inkcanvas-pdf-fragments-").FullName;
        try
        {
            string source = Path.Combine(root, "old.pdf"), saved = Path.Combine(root, "new.pdf"), erased = Path.Combine(root, "edited.pdf");
            var ordinary = Guid.NewGuid();
            using (var document = new PdfDocument())
            {
                AddSheet(document, [Mark(Legacy, 50, 0), Mark(ordinary, 10, 1)],
                    [Mark(Legacy, 200, 2), Mark(ordinary, 30, 3), Mark(Legacy, 200, 4)]);
                AddSheet(document, [Mark(Legacy, 300)]);
                document.Save(source);
            }
            Guid newId;
            using (var file = await PdfAnnotationFile.OpenAsync(source))
            {
                var ink = file.GetInk(0);
                Assert.Equal(new float[] { 50, 30, 200 }, ink.Select(s => s.Points[0].X));
                Assert.Equal(Legacy, ink[0].Id);
                Assert.Equal(ordinary, ink[1].Id);
                Assert.Equal(4L, ink[2].LayerOrder);
                newId = ink[2].Id;
                Assert.Equal(3, ink.Select(s => s.Id).Distinct().Count());
                Assert.Equal(Legacy, Assert.Single(file.GetInk(1)).Id);
                await file.SaveAsync(saved, new Dictionary<int, IReadOnlyList<InkStroke>> { [0] = ink, [1] = file.GetInk(1) });
            }
            using (var reopened = await PdfAnnotationFile.OpenAsync(saved))
            {
                var ink = reopened.GetInk(0);
                Assert.Equal(new[] { Legacy, ordinary, newId }, ink.Select(s => s.Id));
                await reopened.SaveAsync(erased, new Dictionary<int, IReadOnlyList<InkStroke>> { [0] = ink.Skip(1).ToArray(), [1] = reopened.GetInk(1) });
            }
            using var final = await PdfAnnotationFile.OpenAsync(erased);
            Assert.Equal(new[] { ordinary, newId }, final.GetInk(0).Select(s => s.Id));
            Assert.Equal(Legacy, Assert.Single(final.GetInk(1)).Id);
        }
        finally { Directory.Delete(root, true); }
    }

    [Fact]
    public async Task DistinctFilledRingsAndNonRepeatingIdentifiersRetainTheirOwnSemantics()
    {
        string root = Directory.CreateTempSubdirectory("inkcanvas-pdf-rings-").FullName;
        try
        {
            string source = Path.Combine(root, "old.pdf");
            var bytes = Legacy.ToByteArray();
            bytes[^1] ^= 1;
            var ordinary = new Guid(bytes);
            var one = new InkStroke(new() { TaperKind = TaperKind.None })
            {
                Id = Legacy,
                ShapeSource = new ShapeSource(Guid.NewGuid(), "custom", "rings") { FilledContourLengths = [6] }
            };
            one.RestorePoints(new InkPoint[] {
                new(10, 10, .4f, 2, 0), new(80, 10, .4f, 2, 1), new(80, 80, .4f, 2, 2),
                new(70, 20, .4f, 2, 3), new(30, 20, .4f, 2, 4), new(70, 60, .4f, 2, 5)
            });
            one.Complete();
            var two = one.Clone(); two.ShapeSource = one.ShapeSource with { FilledContourLengths = [3, 3] };
            using (var document = new PdfDocument())
            {
                AddSheet(document, [one, two, two.Clone(), Mark(ordinary, 50), Mark(ordinary, 70)]);
                document.Save(source);
            }
            using var file = await PdfAnnotationFile.OpenAsync(source);
            var ink = file.GetInk(0);
            Assert.Equal(3, ink.Count);
            Assert.Equal(new[] { 6 }, ink[0].ShapeSource.FilledContourLengths);
            Assert.Equal(new[] { 3, 3 }, ink[1].ShapeSource.FilledContourLengths);
            Assert.Equal(ordinary, ink[2].Id);
            Assert.Equal(70, ink[2].Points[0].X);
        }
        finally { Directory.Delete(root, true); }
    }

    [Fact]
    public async Task RepeatedSamplesAreComparedWithTheirPenShapeAndLayerData()
    {
        string root = Directory.CreateTempSubdirectory("inkcanvas-pdf-samples-").FullName;
        try
        {
            string source = Path.Combine(root, "old.pdf");
            var sample = Mark(Legacy, 20);
            var pen = sample.Clone(); pen.Attributes.InkWashSeed = 101;
            var layer = sample.Clone(); layer.InkLayerIndex = 1;
            var shape = sample.Clone(); shape.ShapeSource = new ShapeSource(Guid.NewGuid(), "custom", "triangle");
            var frame = sample.Clone(); frame.ImportObjectFrame([5, 5, 30, 40, 1, 0, 0, 1, 4, 10]);
            var tilt = Mark(Legacy, 20, tilt: 14);
            var width = sample.Clone(); width.Attributes.BaseWidth = 4;
            using (var document = new PdfDocument())
            {
                AddSheet(document, [sample, pen, shape, frame, tilt, width, shape.Clone(), layer, layer.Clone()]);
                AddSheet(document, Enumerable.Range(1, 40).Select(i => Mark(Legacy, i * 5)).ToArray());
                document.Save(source);
            }
            using var file = await PdfAnnotationFile.OpenAsync(source);
            var ink = file.GetInk(0);
            Assert.Equal(7, ink.Count);
            Assert.Equal(7, ink.Select(s => s.Id).Distinct().Count());
            Assert.Equal(1, ink[^1].InkLayerIndex);
            Assert.Single(ink, s => s.ShapeSource?.Definition == "triangle");
            Assert.Single(ink, s => s.ExportObjectFrame() is not null);
            Assert.Single(ink, s => s.Points[0].TiltX == 14);
            Assert.Single(ink, s => s.Attributes.BaseWidth == 4);
            Assert.Single(ink, s => s.Attributes.InkWashSeed == 101);
            Assert.Equal(40, file.GetInk(1).Select(s => s.Id).Distinct().Count());
        }
        finally { Directory.Delete(root, true); }
    }
}
