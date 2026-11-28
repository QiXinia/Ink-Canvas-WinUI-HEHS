using InkCanvas.Features.Ppt;
using Xunit;

namespace InkCanvas.Core.Tests;

public sealed class PptSlidePreviewSourceTests
{
    private static PptPresentationInfo Deck(int count) => new("deck-" + count, "Large", "Large.pptx", true,
        count, 960, 540, "PowerPoint.Application");

    [Theory]
    [InlineData(201)]
    [InlineData(801)]
    public async Task OnlyRequestedPagesRenderAndCacheStaysBounded(int count)
    {
        using var transport = new Transport();
        using var previews = new PptSlidePreviewSource(transport);
        var presentation = Deck(count);
        Assert.Empty(transport.Calls);
        await previews.GetPageAsync(presentation, count, default);
        await previews.GetPageAsync(presentation, count, default);
        Assert.Equal(new[] { count }, transport.Calls);
        for (int index = 1; index <= 100; index++) await previews.GetPageAsync(presentation, index, default);
        Assert.InRange(previews.CachedCount, 1, 32);
        Assert.InRange(previews.CachedBytes, 1, 16 * 1024 * 1024);
    }

    [Fact]
    public async Task ChangingSlideCountInvalidatesIndexBasedPreviews()
    {
        using var transport = new Transport();
        using var previews = new PptSlidePreviewSource(transport);
        var presentation = Deck(801);
        await previews.GetPageAsync(presentation, 2, default);
        await previews.GetPageAsync(presentation with { SlideCount = 802 }, 2, default);
        Assert.Equal(new[] { 2, 2 }, transport.Calls);
    }

    [Fact]
    public async Task CompressedPreviewCacheAlsoHonorsByteLimit()
    {
        using var transport = new Transport { Render = (index, _) => Task.FromResult(Page(index) with { Image = new byte[2 * 1024 * 1024] }) };
        using var previews = new PptSlidePreviewSource(transport);
        for (int index = 1; index <= 20; index++) await previews.GetPageAsync(Deck(801), index, default);
        Assert.Equal(8, previews.CachedCount);
        Assert.Equal(16 * 1024 * 1024, previews.CachedBytes);
    }

    [Fact]
    public async Task HungPageTimesOutOnceAndFollowingPagesRemainAvailable()
    {
        using var transport = new Transport { Render = (index, _) => index == 1
            ? new TaskCompletionSource<PptSlidePreviewPage>().Task : Task.FromResult(Page(index)) };
        using var previews = new PptSlidePreviewSource(transport, TimeSpan.FromMilliseconds(80));
        await Assert.ThrowsAsync<TimeoutException>(() => previews.GetPageAsync(Deck(801), 1, default));
        await Assert.ThrowsAsync<TimeoutException>(() => previews.GetPageAsync(Deck(801), 1, default));
        var next = await previews.GetPageAsync(Deck(801), 801, default);
        Assert.Equal(801, next.Slide.Index);
        Assert.Equal(new[] { 1, 801 }, transport.Calls);
        Assert.Equal(1, previews.TimeoutCount);
    }

    [Fact]
    public async Task CancellationDropsOldViewportWithoutDisablingThatPage()
    {
        using var transport = new Transport { Render = async (index, token) =>
        {
            await Task.Delay(500, token);
            return Page(index);
        } };
        using var previews = new PptSlidePreviewSource(transport);
        using var canceled = new CancellationTokenSource(30);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => previews.GetPageAsync(Deck(801), 400, canceled.Token));
        transport.Render = (index, _) => Task.FromResult(Page(index));
        Assert.Equal(400, (await previews.GetPageAsync(Deck(801), 400, default)).Slide.Index);
        Assert.Equal(0, previews.TimeoutCount);
    }

    [Fact]
    public async Task BrokenPreviewIsSkippedAndOtherPresentationDoesNotReuseIt()
    {
        using var transport = new Transport { Render = (_, _) => throw new IOException("broken slide") };
        using var previews = new PptSlidePreviewSource(transport);
        await Assert.ThrowsAsync<IOException>(() => previews.GetPageAsync(Deck(201), 3, default));
        transport.Render = (index, _) => Task.FromResult(Page(index));
        Assert.Equal(3, (await previews.GetPageAsync(Deck(801), 3, default)).Slide.Index);
    }

    [Fact]
    public async Task SavedPreviewSurvivesReopeningAndRejectsDirtyRevisedOrDamagedEntries()
    {
        var directory = Directory.CreateTempSubdirectory("inkcanvas-preview-test-");
        try
        {
            string path = Path.Combine(directory.FullName, "deck.pptx");
            string cache = Path.Combine(directory.FullName, "cache");
            await File.WriteAllTextAsync(path, "original deck");
            byte[] png = Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mP8/x8AAwMCAO+aYVQAAAAASUVORK5CYII=");
            var deck = Deck(2) with { FullName = path, IsSavedForPreview = true };
            var transport = new Transport
            {
                Render = (index, _) => Task.FromResult(Page(index) with { Image = png, IsSavedRevision = true })
            };
            using (var first = new PptSlidePreviewSource(transport, cacheDirectory: cache))
                await first.GetPageAsync(deck, 1, default);
            using (var reopened = new PptSlidePreviewSource(transport, cacheDirectory: cache))
            {
                var cached = await reopened.GetPageAsync(deck with { Identity = "another-session" }, 1, default);
                Assert.Equal(png, cached.Image);
                Assert.Equal(256, cached.Slide.SlideId);
                Assert.Equal(0, reopened.ExportCount);
                await reopened.GetPageAsync(deck with { IsSavedForPreview = false }, 1, default);
                Assert.Equal(1, reopened.ExportCount);
            }
            string entry = Assert.Single(Directory.GetFiles(cache));
            byte[] corrupted = await File.ReadAllBytesAsync(entry);
            corrupted[60] ^= 1;
            await File.WriteAllBytesAsync(entry, corrupted);
            using (var repaired = new PptSlidePreviewSource(transport, cacheDirectory: cache))
            {
                await repaired.GetPageAsync(deck, 1, default);
                await File.AppendAllTextAsync(path, " revised");
                await repaired.GetPageAsync(deck, 1, default);
                Assert.Equal(2, repaired.ExportCount);
                transport.Render = (index, _) => Task.FromResult(Page(index) with { Image = png });
                await repaired.GetPageAsync(deck, 2, default);
                Assert.Equal(3, repaired.ExportCount);
                Assert.Equal(2, Directory.GetFiles(cache).Length);
            }
        }
        finally { directory.Delete(recursive: true); }
    }

    private static PptSlidePreviewPage Page(int index) => new(new(index + 255, index, "", null, null, null), new byte[1024]);

    private sealed class Transport : IPptSlidePreviewTransport
    {
        public List<int> Calls { get; } = new();
        public Func<int, CancellationToken, Task<PptSlidePreviewPage>> Render { get; set; } = (index, _) => Task.FromResult(Page(index));
        public Task<PptSlidePreviewPage> RenderAsync(PptPresentationInfo presentation, int index, CancellationToken token)
        {
            Calls.Add(index);
            return Render(index, token);
        }
        public void Dispose() { }
    }
}
