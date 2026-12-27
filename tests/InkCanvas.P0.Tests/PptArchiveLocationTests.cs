using InkCanvas.Core.Ink;
using InkCanvas.Features.Persistence;
using InkCanvas.Features.Ppt;
using Xunit;
using Xunit.Abstractions;

namespace InkCanvas.P0.Tests;

public sealed class PptArchiveLocationTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("ink-ppt-scope-").FullName;
    private readonly PptInkFileStore _store;
    private readonly ITestOutputHelper _output;
    private string Parent => Path.Combine(_root, "Auto Saved - Presentations");
    private const string Manifest = "InkCanvas-Ppt.json";
    private const string Index = "SlideIndex.json";

    public PptArchiveLocationTests(ITestOutputHelper output)
    {
        _store = new PptInkFileStore(_root);
        _output = output;
    }

    public void Dispose() => Directory.Delete(_root, recursive: true);

    private PptPresentationInfo Deck(string folder = "A", int count = 3) =>
        new("COM-1", "deck.pptx", Path.Combine(_root, folder, "deck.pptx"), true, count,
            960, 540, "PowerPoint.Application");

    private static InkStroke Stroke()
    {
        var stroke = new InkStroke(new StrokeAttributes());
        stroke.AddPoint(10, 20);
        stroke.AddPoint(20, 30);
        stroke.Complete();
        return stroke;
    }

    private static PptInkArchive Ink(PptPresentationInfo deck, int page, params InkStroke[] strokes) =>
        new(deck, page, page, new[] { new PptStoredSlide(256, page, strokes) }, LastSlideId: 256);

    private string Legacy(int count, string name = "deck.pptx")
    {
        string directory = Directory.CreateDirectory(Path.Combine(Parent, $"{name}_{count}")).FullName;
        File.WriteAllText(Path.Combine(directory, "Position"), "2");
        return directory;
    }

    [Fact]
    public void SameComObjectNameCountAndSlideId_DifferentDirectoriesNeverShareInkOrPosition()
    {
        var first = Deck();
        var second = Deck("B");
        var one = Stroke();
        var two = Stroke();
        Assert.False(PptInkFileStore.SameLocation(first, second));
        _store.Save(Ink(first, 2, one));
        Assert.Empty(_store.Load(second).Slides);
        Assert.Null(_store.LoadForSession(second).LastSlideIndex);
        Assert.Null(_store.TryLoadSlide(second, 256));
        Assert.Empty(_store.Load(second with { SlideCount = 4 }).Slides);
        _store.Save(Ink(second, 3, two));
        Assert.Equal(one.Id, Assert.Single(_store.TryLoadSlide(first, 256)).Id);
        Assert.Equal(two.Id, Assert.Single(_store.TryLoadSlide(second, 256)).Id);
        _store.Save(Ink(first, 1));
        var reopened = new PptInkFileStore(_root);
        Assert.Empty(reopened.TryLoadSlide(first, 256));
        Assert.Equal(two.Id, Assert.Single(reopened.TryLoadSlide(second, 256)).Id);
        Assert.Equal(3, reopened.LoadForSession(second).LastSlideIndex);
    }

    [Fact]
    public void PresentationEditsAndComChangesDoNotChangeLocationOrRewriteLiveSaveCount()
    {
        var before = Deck();
        Directory.CreateDirectory(Path.GetDirectoryName(before.FullName)!);
        File.WriteAllText(before.FullName, "initial");
        var stroke = Stroke();
        _store.Save(Ink(before, 1, stroke));
        File.AppendAllText(before.FullName, " after editing");
        var after = before with
        {
            Identity = "COM-2", SlideCount = 4,
            FullName = Path.Combine(_root, "a", ".", "DECK.PPTX")
        };
        Assert.True(PptInkFileStore.SameLocation(before, after));
        Assert.True(PptInkFileStore.SameLocation(before, before with { FullName = new Uri(before.FullName).AbsoluteUri }));
        var restored = _store.Load(after);
        Assert.Equal(3, restored.StoredSlideCount);
        Assert.Equal(4, restored.Presentation.SlideCount);
        Assert.Equal(stroke.Id, Assert.Single(Assert.Single(restored.Slides).Strokes).Id);
        var slides = Enumerable.Range(1, 4).Select(i => new PptSlideInfo(255 + i, i, "", null, null, null)).ToArray();
        Assert.True(SlideMappingInspector.Inspect(restored, slides).CountChanged);
        _store.Save(restored);
        Assert.Equal(4, _store.Load(after).StoredSlideCount);
        Assert.Equal(3, _store.Load(before).StoredSlideCount);
    }

    [Fact]
    public void CloudLinksKeepPathCaseAndQueryIdentityButNotNavigationFragments()
    {
        var first = Deck() with { FullName = "https://EXAMPLE.invalid/Deck.pptx?id=123#slide1" };
        var same = first with { FullName = "https://example.invalid/Deck.pptx?id=123#slide4" };
        var other = first with { FullName = "https://example.invalid/deck.pptx?id=123" };
        var differentId = first with { FullName = "https://example.invalid/Deck.pptx?id=124" };
        Assert.True(PptInkFileStore.SameLocation(first, same));
        Assert.False(PptInkFileStore.SameLocation(first, other));
        Assert.False(PptInkFileStore.SameLocation(first, differentId));
        Assert.Equal(_store.GetPresentationDirectory(first), _store.GetPresentationDirectory(same));
        Assert.NotEqual(_store.GetPresentationDirectory(first), _store.GetPresentationDirectory(other));
        Assert.DoesNotContain("example.invalid", _store.GetPresentationDirectory(first), StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void UnsavedIdentityDoesNotClaimSavedOrLegacyDirectories()
    {
        var saved = Deck();
        var unsaved = saved with { HasSavedPath = false };
        Assert.False(PptInkFileStore.SameLocation(saved, unsaved));
        Assert.False(PptInkFileStore.SameLocation(unsaved, unsaved));
        Assert.False(PptInkFileStore.SameLocation(saved, saved with { FullName = "" }));
        Assert.False(PptInkFileStore.SameLocation(saved, null));
        var legacy = Legacy(3);
        Assert.False(_store.ImportLegacyDirectory(unsaved, legacy));
        _store.Save(Ink(unsaved, 1, Stroke()));
        Assert.Empty(_store.Load(saved).Slides);
        Assert.Empty(_store.Load(unsaved with { Identity = "COM-2" }).Slides);
        Assert.Single(_store.Load(unsaved).Slides);
    }

    [Fact]
    public void LegacySearchPrioritizesExactCountThenNewestAndRejectsNonCanonicalSources()
    {
        var deck = Deck();
        var older = Legacy(1);
        var newer = Legacy(4);
        var exact = Legacy(3);
        Directory.SetLastWriteTimeUtc(older, DateTime.UtcNow.AddMinutes(-5));
        Directory.SetLastWriteTimeUtc(exact, DateTime.UtcNow.AddMinutes(-10));
        var other = Legacy(3, "deck.pptx_other");
        var backup = Directory.CreateDirectory(exact + ".bak-20260101").FullName;
        var external = Directory.CreateDirectory(Path.Combine(_root, "deck.pptx_3")).FullName;
        foreach (string invalid in new[] { backup, external, Path.Combine(Parent, "deck.pptx_+4") })
        {
            Directory.CreateDirectory(invalid);
            File.WriteAllText(Path.Combine(invalid, "Position"), "3");
            Assert.False(_store.ImportLegacyDirectory(deck, invalid));
        }
        Assert.False(_store.ImportLegacyDirectory(deck, other));
        Assert.Equal(new[] { exact, newer, older }, _store.FindLegacyDirectories(deck));
        Assert.Null(_store.Load(deck).LastSlideIndex);
        Assert.False(Directory.Exists(_store.GetPresentationDirectory(deck)));
    }

    [Fact]
    public void CaptionsDoNotChangeScopeAndLongFileNamesLeaveRoomForBackups()
    {
        var deck = Deck();
        var hiddenExtension = deck with { Name = "deck" };
        Assert.Equal(_store.GetPresentationDirectory(deck), _store.GetPresentationDirectory(hiddenExtension));
        var old = Legacy(3);
        Assert.Equal(old, Assert.Single(_store.FindLegacyDirectories(hiddenExtension)));
        string title = new string('课', 191) + "📚" + new string('a', 44) + ".pptx";
        var longDeck = deck with { FullName = Path.Combine(_root, title), Name = title };
        _store.Save(Ink(longDeck, 1, Stroke()));
        string directory = _store.GetPresentationDirectory(longDeck);
        Assert.True(Path.GetFileName(directory).Length < 200);
        Assert.NotNull(SlideInkMigrator.Backup(directory));
        Assert.Single(_store.Load(longDeck).Slides);
    }

    [Fact]
    public void LockedLegacySlideLeavesNoPartialArchiveAndCanBeRetried()
    {
        var deck = Deck();
        var stroke = Stroke();
        _store.Save(Ink(deck, 1, stroke));
        var after = deck with { SlideCount = 4 };
        string blocked = Path.Combine(_store.GetPresentationDirectory(deck), "slide-256.icink");
        using (File.Open(blocked, FileMode.Open, FileAccess.Read, FileShare.None))
        {
            Assert.Empty(_store.Load(after).Slides);
            Assert.False(Directory.Exists(_store.GetPresentationDirectory(after)));
            Assert.Empty(Directory.EnumerateDirectories(Parent, ".ink-*", SearchOption.AllDirectories));
        }
        Assert.Equal(stroke.Id, Assert.Single(Assert.Single(_store.Load(after).Slides).Strokes).Id);
    }

    [Fact]
    public void InvalidManifestFilesAndSupportedDirectoryLinksCannotEscapeTheArchive()
    {
        var deck = Deck();
        string directory = Directory.CreateDirectory(_store.GetPresentationDirectory(deck)).FullName;
        var stroke = Stroke();
        string outside = Path.Combine(Path.GetDirectoryName(directory)!, "outside.icink");
        InkFileStore.Save(outside, new[] { stroke });
        File.WriteAllText(Path.Combine(directory, Manifest),
            """{"Version":2,"Slides":[{"SlideId":256,"SlideIndex":1,"File":"../outside.icink"},{"SlideId":257,"SlideIndex":2,"File":"slide-257:stream.icink"}]}""");
        Assert.Empty(_store.Load(deck).Slides);
        Assert.Null(_store.TryLoadSlide(deck, 256));
        Assert.Null(_store.TryLoadSlide(deck, 257));

        // Windows requires the symbolic-link privilege or Developer Mode. Always check
        // manifest traversal above, and exercise real filesystem links where available.
        string link = Path.Combine(directory, "child");
        try { Directory.CreateSymbolicLink(link, directory); }
        catch (Exception ex) when (ex is UnauthorizedAccessException ||
            ex is IOException && (ex.HResult & 0xffff) is 5 or 1314)
        {
            _output.WriteLine("Symlink creation unavailable on this host. " + ex.Message);
            return;
        }
        try
        {
            Assert.Null(SlideInkMigrator.Backup(directory));
            Assert.Empty(Directory.EnumerateDirectories(Path.GetDirectoryName(directory)!, "*.bak-*"));
            Assert.Empty(Directory.EnumerateDirectories(Path.GetDirectoryName(directory)!, ".ink-*"));
        }
        finally { Directory.Delete(link); }
        string slideFile = Path.Combine(directory, "slide-256.icink");
        File.CreateSymbolicLink(slideFile, outside);
        try
        {
            File.WriteAllText(Path.Combine(directory, Manifest),
                """{"Version":2,"Slides":[{"SlideId":256,"SlideIndex":1,"File":"slide-256.icink"}]}""");
            Assert.Empty(_store.Load(deck).Slides);
            Assert.Null(_store.TryLoadSlide(deck, 256));
            Assert.Throws<IOException>(() => _store.Save(Ink(deck, 1)));
            Assert.Equal(stroke.Id, Assert.Single(InkFileStore.Load(outside)).Id);
            Assert.Null(SlideInkMigrator.Backup(directory));
        }
        finally { File.Delete(slideFile); }
        string linkedDeck = _store.GetPresentationDirectory(Deck("B"));
        Directory.CreateDirectory(Path.GetDirectoryName(linkedDeck)!);
        Directory.CreateSymbolicLink(linkedDeck, directory);
        try
        {
            Assert.Empty(_store.Load(Deck("B")).Slides);
            Assert.Throws<IOException>(() => _store.Save(Ink(Deck("B"), 1, Stroke())));
            Assert.Null(SlideInkMigrator.Backup(linkedDeck));
        }
        finally { Directory.Delete(linkedDeck); }
        _output.WriteLine("Real nested, file, and presentation links rejected.");
    }

    [Fact]
    public void ExplicitLegacyImportPreservesOriginalAndRebasesOnlyLocalThumbnails()
    {
        var deck = Deck();
        var other = Deck("B");
        string legacy = Legacy(3);
        var stroke = Stroke();
        InkFileStore.Save(Path.Combine(legacy, "slide-256.icink"), new[] { stroke });
        File.WriteAllText(Path.Combine(legacy, Manifest),
            """{"Version":2,"Slides":[{"SlideId":256,"SlideIndex":1,"File":"slide-256.icink"}]}""");
        var index = new SlideContentIndex
        {
            Name = deck.Name,
            Slides = new()
            {
                new() { SlideId = 256, Favorite = true, ThumbnailPath = Path.Combine(legacy, "thumb-256.png") },
                new() { SlideId = 257, ThumbnailPath = "https://example.invalid/thumb.png" }
            }
        };
        File.WriteAllText(Path.Combine(legacy, Index), index.Serialize());
        File.WriteAllText(Path.Combine(legacy, "thumb-256.png"), "thumbnail");
        File.WriteAllText(Path.Combine(legacy, "unrelated.txt"), "user file");
        string destination = _store.GetPresentationDirectory(deck);
        Assert.Empty(_store.Load(deck).Slides);
        Assert.Null(_store.TryLoadSlide(deck, 256));
        Assert.True(_store.ImportLegacyDirectory(deck, legacy));
        Assert.Empty(_store.FindLegacyDirectories(deck));
        Assert.False(_store.ImportLegacyDirectory(deck, legacy));
        Assert.Equal(2, _store.Load(deck).LastSlideIndex);
        Assert.Equal(stroke.Id, Assert.Single(_store.TryLoadSlide(deck, 256)).Id);
        Assert.Empty(_store.Load(other).Slides);
        Assert.Equal(index.Serialize(), File.ReadAllText(Path.Combine(legacy, Index)));
        var imported = SlideContentIndex.Deserialize(File.ReadAllText(Path.Combine(destination, Index)));
        Assert.True(imported.Slides[0].Favorite);
        Assert.Equal(Path.Combine(destination, "thumb-256.png"), imported.Slides[0].ThumbnailPath);
        Assert.Equal("", imported.Slides[1].ThumbnailPath);
        Assert.False(File.Exists(Path.Combine(destination, "unrelated.txt")));
        _store.Save(Ink(deck, 1));
        Assert.Equal(stroke.Id, Assert.Single(InkFileStore.Load(Path.Combine(legacy, "slide-256.icink"))).Id);
    }

    [Fact]
    public void CancelledOrStaleImportCannotPublishOrOverwriteASimultaneousSave()
    {
        var deck = Deck();
        string legacy = Legacy(3);
        string destination = _store.GetPresentationDirectory(deck);
        using (var pending = _store.PrepareLegacyImport(deck, legacy))
        {
            Assert.NotNull(pending);
            Assert.False(Directory.Exists(destination));
            pending.Dispose();
            Assert.False(pending.Commit());
            Assert.False(Directory.Exists(destination));
        }
        using (var pending = _store.PrepareLegacyImport(deck, legacy))
        {
            Assert.NotNull(pending);
            _store.SetAutoSaveRoot(Path.Combine(_root, "other"));
            Assert.False(pending.Commit());
            _store.SetAutoSaveRoot(_root);
        }
        var stroke = Stroke();
        using (var pending = _store.PrepareLegacyImport(deck, legacy))
        {
            Assert.NotNull(pending);
            _store.Save(Ink(deck, 3, stroke));
            Assert.False(pending.Commit());
        }
        Assert.Equal(3, _store.Load(deck).LastSlideIndex);
        Assert.Equal(stroke.Id, Assert.Single(_store.TryLoadSlide(deck, 256)).Id);
        Assert.Empty(Directory.EnumerateDirectories(Parent, ".ink-*", SearchOption.AllDirectories));
    }

    [Fact]
    public void SameLocationCountChangePreservesPositionIndexAndThumbnails()
    {
        var deck = Deck();
        _store.Save(Ink(deck, 2, Stroke()));
        string source = _store.GetPresentationDirectory(deck);
        File.WriteAllText(Path.Combine(source, Index), new SlideContentIndex
        {
            Slides = new() { new() { SlideId = 256, Favorite = true, ThumbnailPath = Path.Combine(source, "thumb-256.png") } }
        }.Serialize());
        File.WriteAllText(Path.Combine(source, "thumb-256.png"), "thumbnail");
        var after = deck with { SlideCount = 4 };
        var result = _store.Load(after);
        string destination = _store.GetPresentationDirectory(after);
        Assert.Equal(2, result.LastSlideIndex);
        Assert.Equal("2", File.ReadAllText(Path.Combine(destination, "Position")));
        var index = SlideContentIndex.Deserialize(File.ReadAllText(Path.Combine(destination, Index)));
        Assert.True(index.Slides[0].Favorite);
        Assert.Equal(Path.Combine(destination, "thumb-256.png"), index.Slides[0].ThumbnailPath);
        Assert.Equal("thumbnail", File.ReadAllText(index.Slides[0].ThumbnailPath));
    }

    [Theory]
    [InlineData("slide-257.icink")]
    [InlineData("InkCanvas-Ppt.json")]
    [InlineData("Position")]
    public void ReadOnlyTargetStopsBeforeClearingAnySlide(string name)
    {
        var deck = Deck();
        var one = Stroke();
        var two = Stroke();
        var original = new PptInkArchive(deck, 2, 2, new[] {
            new PptStoredSlide(256, 1, new[] { one }), new PptStoredSlide(257, 2, new[] { two }) });
        _store.Save(original);
        string blocked = Path.Combine(_store.GetPresentationDirectory(deck), name);
        var attributes = File.GetAttributes(blocked);
        File.SetAttributes(blocked, attributes | FileAttributes.ReadOnly);
        try
        {
            Assert.Throws<IOException>(() => _store.Save(original with
            {
                Slides = original.Slides.Select(slide => slide with { Strokes = Array.Empty<InkStroke>() }).ToArray()
            }));
            Assert.Equal(one.Id, Assert.Single(_store.TryLoadSlide(deck, 256)).Id);
            Assert.Equal(two.Id, Assert.Single(_store.TryLoadSlide(deck, 257)).Id);
        }
        finally { File.SetAttributes(blocked, attributes); }
    }

    [Fact]
    public void MigrationDoesNotClobberAnOverlappingSourceAndBacksUpNestedFiles()
    {
        var deck = Deck();
        string directory = _store.GetPresentationDirectory(deck);
        Directory.CreateDirectory(Path.Combine(directory, "notes"));
        File.WriteAllText(Path.Combine(directory, "notes", "lesson.txt"), "preserve");
        var one = Stroke();
        var two = Stroke();
        InkFileStore.Save(Path.Combine(directory, "slide-1.icink"), new[] { one });
        InkFileStore.Save(Path.Combine(directory, "slide-2.icink"), new[] { two });
        var slides = new[] { new PptSlideInfo(2, 1, "", null, null, null), new PptSlideInfo(1, 2, "", null, null, null) };
        var report = SlideInkMigrator.MigrateIfNeeded(_store.Load(deck), new(deck, slides, null), directory);
        Assert.True(report.Migrated);
        Assert.Equal(one.Id, Assert.Single(_store.TryLoadSlide(deck, 2)).Id);
        Assert.Equal(two.Id, Assert.Single(_store.TryLoadSlide(deck, 1)).Id);
        Assert.Equal(one.Id, Assert.Single(InkFileStore.Load(Path.Combine(directory, "slide-1.icink"))).Id);
        Assert.Equal(two.Id, Assert.Single(InkFileStore.Load(Path.Combine(directory, "slide-2.icink"))).Id);
        Assert.Equal("preserve", File.ReadAllText(Path.Combine(report.BackupDirectory, "notes", "lesson.txt")));
    }
}
