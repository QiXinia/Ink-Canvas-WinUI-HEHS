using System.Numerics;
using System.Text.Json;
using InkCanvas.Features.Board;
using InkCanvas.Host.Contracts;
using InkCanvas.Modules.FormatCompatibility;

internal static class EnbInterop
{
    private sealed record Slide(Guid Id, float[] Size, string Image);
    private sealed record Fixture(float[] Viewport, Slide[] Slides);

    public static async Task RunAsync(string mode, string directory, string fixturePath)
    {
        var fixture = JsonSerializer.Deserialize<Fixture>(await File.ReadAllBytesAsync(fixturePath), JsonSerializerOptions.Web)
            ?? throw new InvalidDataException("Missing slide fixtures.");
        var format = new EnbFormat();
        var board = new BoardService();
        static Vector2 Size(float[] pair) => new(pair[0], pair[1]);
        string FileName(string name) => Path.Combine(directory, name);
        try
        {
            if (mode == "write")
            {
                Directory.CreateDirectory(directory);
                var png = Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mNk+A8AAQUBAScY42YAAAAASUVORK5CYII=");
                var sheets = fixture.Slides.Select(sheet =>
                {
                    var image = new BoardImageAsset
                    {
                        Width = sheet.Size[0], Height = sheet.Size[1], LayerOrder = 0, Data = png,
                        IsPageBackground = sheet.Image == "background",
                    };
                    return new BoardFormatPage(sheet.Id, Matrix3x2.Identity, BoardBackground.White, 1, [],
                        sheet.Image == "none" ? Array.Empty<BoardImageAsset>() : new[] { image }) { SlideSize = Size(sheet.Size) };
                }).ToArray();
                await format.WriteAsync(FileName("windows-slides.enb"), sheets);
                await LoadAsync("windows-slides.enb");
                foreach (var page in board.Pages) page.ViewCenter = Size(fixture.Viewport) / 2;
                await board.SaveRecoveryAsync(FileName("windows-slides.icink"));
                Console.WriteLine("PASS Windows generated ENB and ICINK sheets with independent viewport, background, picture and blank page");
                return;
            }

            foreach (var origin in new[] { "windows", "harmony" })
            foreach (var extension in new[] { ".icink", ".enb" })
            {
                var name = $"android-from-{origin}-slides{extension}";
                await LoadAsync(name);
                if (board.PageCount != fixture.Slides.Length) throw new InvalidDataException(name + ": missing pages");
                for (int i = 0; i < board.PageCount; i++)
                {
                    var expected = fixture.Slides[i];
                    var page = board.GetPageInfo(i);
                    if (page.Slide?.Id != expected.Id || page.Slide.Size != Size(expected.Size))
                        throw new InvalidDataException($"{name} page {i}: identity or paper size changed");
                    if (extension == ".icink" && page.Controller.ViewCenter * 2 != Size(fixture.Viewport))
                        throw new InvalidDataException($"{name} page {i}: viewport replaced by paper size");
                    if (page.Controller.Document.Count != (i == 0 ? 1 : 0))
                        throw new InvalidDataException($"{name} page {i}: missing or extra ink");
                    if (i == 0)
                    {
                        var points = page.Controller.Document.Strokes.Single().Points;
                        if (points.Count != 2 || points[0].Position != new Vector2(-22, 50) ||
                            points[1].Position != new Vector2(80, 100) || points[0].Pressure != .25f || points[1].Pressure != .75f)
                            throw new InvalidDataException(name + ": ink position or pressure changed");
                    }
                    if (expected.Image == "none")
                    {
                        if (page.Images.Count != 0) throw new InvalidDataException(name + ": blank page acquired artwork");
                        continue;
                    }
                    var picture = page.Images.Single();
                    var bounds = BoardElementMath.TransformedBounds(picture.Left, picture.Top, picture.Width, picture.Height, picture.Transform);
                    bool paper = expected.Image == "background";
                    if (picture.IsPageBackground != paper || bounds.Left != (paper ? 0 : 7) || bounds.Top != (paper ? 0 : -4)
                        || bounds.Width != expected.Size[0] || bounds.Height != expected.Size[1])
                        throw new InvalidDataException($"{name} page {i}: bitmap position, dimensions or role changed");
                    page.Controller.SelectAll();
                    if (page.Controller.SelectedElements.Count != (paper ? 0 : 1))
                        throw new InvalidDataException($"{name} page {i}: wrong image selection");
                }
                Console.WriteLine($"PASS Windows loaded {name} with Android ink, moved foreground image and stable paper");
            }
        }
        finally
        {
            foreach (var page in board.Pages) page.Dispose();
        }

        async Task LoadAsync(string name)
        {
            if (name.EndsWith(".icink", StringComparison.Ordinal))
            {
                await board.LoadBoardAsync(FileName(name));
                return;
            }
            var pages = await format.ReadAsync(FileName(name));
            board.PrepareInterchangeBoard(pages.Select(page => page.ToBoardPage()).ToArray(), entireBoard: true)();
        }
    }
}
