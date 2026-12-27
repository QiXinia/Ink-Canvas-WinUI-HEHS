using System.Reflection;
using InkCanvas.Core.Ink;
using InkCanvas.Features.Persistence;
using InkCanvas.Features.Ppt;
using Xunit;

namespace InkCanvas.P0.Tests;

public sealed class PresentationRecoveryTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("inkcanvas-ppt-recovery-").FullName;
    public void Dispose() => Directory.Delete(_root, true);

    private static PptSnapshot Deck(string name, bool show = true) => new()
    {
        State = show ? PptConnectionState.SlideShow : PptConnectionState.Editing,
        Presentation = new(name, name + ".pptx", @"C:\Fixtures\" + name + ".pptx", true, 2, 960, 540, "PowerPoint.Application"),
        Slide = new(256, 1, "1", false, false, 0),
        WindowHandle = 1,
        ShowPosition = 1,
    };

    private static InkStroke Stroke()
    {
        var ink = new InkStroke(new StrokeAttributes { TaperKind = TaperKind.None });
        ink.AddPoint(0, 0);
        ink.AddPoint(12, 34);
        ink.Complete();
        return ink;
    }

    private static PptInkArchive Archive(PptSnapshot deck, InkStroke ink)
        => new(deck.Presentation, 1, 1, new[] { new PptStoredSlide(256, 1, new[] { ink }) }, false, 256, 2);

    private static void Apply(PptInkSession session, PptSnapshot snapshot) =>
        typeof(PptInkSession).GetMethod("ProcessTransition", BindingFlags.NonPublic | BindingFlags.Instance)!
            .Invoke(session, new object[] { snapshot });

    private static PptPresentationNotice Offer(PptInkSession session, PptSnapshot snapshot, PptPresentationInfo details = null)
    {
        PptPresentationNotice result = null;
        void Received(PptPresentationNotice notice) => result = notice;
        session.PresentationNotice += Received;
        var live = new PptPresentationDetails(details ?? snapshot.Presentation, new[] { snapshot.Slide }, null);
        typeof(PptInkSession).GetMethod("OfferPresentationNotice", BindingFlags.NonPublic | BindingFlags.Instance)!
            .Invoke(session, new object[] { snapshot, live });
        session.PresentationNotice -= Received;
        return result;
    }

    [Fact]
    public void DirectShowSwitchDoesNotReplaceIncomingInkWhenSlideIdsAreEqual()
    {
        var first = Deck("First");
        var second = Deck("Second");
        var store = new PptInkFileStore(_root);
        var a = Stroke();
        var b = Stroke();
        store.Save(Archive(first, a));
        store.Save(Archive(second, b));
        using var interop = new PptInteropService();
        using var session = new PptInkSession(interop, store);
        IReadOnlyList<InkStroke> shown = Array.Empty<InkStroke>();
        session.ApplyCurrentInk = ink => shown = ink;
        session.CaptureCurrentInk = () => shown;
        Apply(session, first);
        Assert.Equal(a.Id, Assert.Single(shown).Id);
        Apply(session, second);
        Assert.Equal(b.Id, Assert.Single(shown).Id);
        Apply(session, first);
        Assert.Equal(a.Id, Assert.Single(shown).Id);
    }

    [Fact]
    public void SwitchingDetachingAndReattachingInvalidateOldAnswersButAProxyRefreshDoesNot()
    {
        var first = Deck("First");
        var second = Deck("Second");
        using var interop = new PptInteropService();
        using var session = new PptInkSession(interop);
        Apply(session, first);
        var notice = Offer(session, first);
        Assert.True(session.IsCurrentNotice(notice));
        Assert.False(session.IsCurrentNotice(notice with { }));
        Assert.Null(Offer(session, first, second.Presentation));
        Apply(session, first with { Presentation = first.Presentation with { Identity = "new-proxy" } });
        Assert.True(session.IsCurrentNotice(notice));
        Apply(session, second);
        Assert.False(session.TryClearPresentationInk(notice, _root));
        Apply(session, first);
        Assert.False(session.IsCurrentNotice(notice));
        var next = Offer(session, first);
        Apply(session, PptSnapshot.Detached);
        Apply(session, first);
        Assert.False(session.IsCurrentNotice(next));
        Assert.False(session.TryClearPresentationInk(next, _root));
        Assert.Empty(Directory.EnumerateFileSystemEntries(_root));
    }

    [Fact]
    public void PendingStrokesAreRecoverableEvenWhenDrawnAfterTheFirstBackup()
    {
        var deck = Deck("Live");
        var store = new PptInkFileStore(_root);
        var a = Stroke();
        var b = Stroke();
        store.Save(Archive(deck, a));
        using var interop = new PptInteropService();
        using var session = new PptInkSession(interop, store);
        IReadOnlyList<InkStroke> shown = Array.Empty<InkStroke>();
        session.ApplyCurrentInk = strokes => shown = strokes;
        session.CaptureCurrentInk = () => shown;
        Apply(session, deck);
        var notice = Offer(session, deck);
        var backup = SlideInkMigrator.Backup(store.GetPresentationDirectory(deck.Presentation));
        Assert.False(session.TryClearPresentationInk(notice, _root));
        Assert.False(session.TryClearPresentationInk(notice, null));
        shown = new[] { a, b };
        Assert.True(session.TryClearPresentationInk(notice, backup));
        Assert.Empty(shown);
        Assert.False(session.TryClearPresentationInk(notice, backup));
        Assert.Empty(store.TryLoadSlide(deck.Presentation, 256));
        Assert.Equal(a.Id, Assert.Single(InkFileStore.Load(Path.Combine(backup, "slide-256.icink"))).Id);
        var saved = new PptInkFileStore(Assert.Single(Directory.GetDirectories(backup, "Session-*")));
        Assert.Equal(new[] { a.Id, b.Id }, saved.TryLoadSlide(deck.Presentation, 256).Select(s => s.Id));
    }

    [Fact]
    public void SaveAsToAnotherFolderWithTheSameComIdentityDoesNotReuseInkOrAConfirmation()
    {
        var first = Deck("Lesson");
        var second = first with
        {
            Presentation = first.Presentation with { FullName = @"D:\Math\Lesson.pptx" }
        };
        var store = new PptInkFileStore(_root);
        var a = Stroke();
        var b = Stroke();
        store.Save(Archive(first, a));
        store.Save(Archive(second, b));
        using var interop = new PptInteropService();
        using var session = new PptInkSession(interop, store);
        IReadOnlyList<InkStroke> shown = Array.Empty<InkStroke>();
        session.ApplyCurrentInk = ink => shown = ink;
        session.CaptureCurrentInk = () => shown;
        Apply(session, first);
        var notice = Offer(session, first);
        var backup = SlideInkMigrator.Backup(store.GetPresentationDirectory(first.Presentation));
        Apply(session, second);
        Assert.False(session.IsCurrentNotice(notice));
        Assert.False(session.TryClearPresentationInk(notice, backup));
        Assert.Equal(b.Id, Assert.Single(shown).Id);
        Apply(session, first);
        Assert.Equal(a.Id, Assert.Single(shown).Id);
    }

    [Fact]
    public void LiveInsertionWithUnchangedSlideIdKeepsEditsAndUntouchedDeferredPages()
    {
        var before = Deck("Class");
        var after = before with { Presentation = before.Presentation with { SlideCount = 3 } };
        var store = new PptInkFileStore(_root);
        var untouched = Stroke();
        var changed = Stroke();
        store.Save(new PptInkArchive(before.Presentation, 1, 1, new[]
        {
            new PptStoredSlide(256, 1, new[] { Stroke() }),
            new PptStoredSlide(257, 2, new[] { untouched })
        }, false, 256, 2));
        using var interop = new PptInteropService();
        using var session = new PptInkSession(interop, store);
        IReadOnlyList<InkStroke> shown = Array.Empty<InkStroke>();
        session.ApplyCurrentInk = ink => shown = ink;
        session.CaptureCurrentInk = () => shown;
        Apply(session, before);
        var notice = Offer(session, before);
        shown = new[] { changed };
        Apply(session, after);
        Assert.False(session.IsCurrentNotice(notice));
        Assert.Equal(changed.Id, Assert.Single(shown).Id);
        Assert.Equal(3, session.CreateIndexArchive().Presentation.SlideCount);
        Assert.Equal(untouched.Id, Assert.Single(session.CaptureSlideInk(257)).Id);
        session.Save();
        Assert.Equal(changed.Id, Assert.Single(store.TryLoadSlide(after.Presentation, 256)).Id);
        Assert.Equal(untouched.Id, Assert.Single(store.TryLoadSlide(after.Presentation, 257)).Id);
    }

    [Fact]
    public void UnsavedPresentationsWithEqualNamesAndDimensionsNeedTheSameComIdentity()
    {
        var saved = Deck("Lesson");
        var first = saved with { Presentation = saved.Presentation with { HasSavedPath = false, FullName = "Lesson.pptx" } };
        var second = first with { Presentation = first.Presentation with { Identity = "another" } };
        using var interop = new PptInteropService();
        using var session = new PptInkSession(interop);
        Apply(session, first);
        var notice = Offer(session, first);
        Assert.True(session.IsCurrentNotice(notice));
        Apply(session, second);
        Assert.False(session.IsCurrentNotice(notice));
        Apply(session, first);
        notice = Offer(session, first);
        Apply(session, saved);
        Assert.False(session.IsCurrentNotice(notice));
    }

    private string FlatArchive(PptSnapshot deck, InkStroke ink)
    {
        var helper = new PptInkFileStore(Path.Combine(_root, "fixture"));
        helper.Save(Archive(deck, ink));
        var legacy = Path.Combine(_root, "Auto Saved - Presentations", deck.Presentation.Name + "_2");
        Directory.CreateDirectory(legacy);
        foreach (string file in Directory.EnumerateFiles(helper.GetPresentationDirectory(deck.Presentation)))
            File.Copy(file, Path.Combine(legacy, Path.GetFileName(file)));
        return legacy;
    }

    // Simulate a WinUI dispatcher. The COM adapter and the final directory publish must
    // remain on this thread while the directory copy itself runs in the thread pool.
    private sealed class TestDispatcher : SynchronizationContext, IDisposable
    {
        private readonly System.Collections.Concurrent.BlockingCollection<Action> _queue = new();
        public override void Post(SendOrPostCallback callback, object state) => _queue.Add(() => callback(state));
        public Task<bool> Run(Func<Task<bool>> start)
        {
            var previous = Current;
            try
            {
                SetSynchronizationContext(this);
                var result = start();
                while (!result.IsCompleted)
                {
                    if (!_queue.TryTake(out var callback, TimeSpan.FromSeconds(10)))
                        throw new TimeoutException("Staged import did not post a completion");
                    callback();
                }
                return result;
            }
            finally { SetSynchronizationContext(previous); }
        }
        public void Dispose() => _queue.Dispose();
    }

    [Fact]
    public async Task FlatArchiveWaitsForConsentAndCanStillBeImportedAfterChoosingLater()
    {
        var deck = Deck("Algebra");
        var ink = Stroke();
        var original = FlatArchive(deck, ink);
        var store = new PptInkFileStore(_root);
        using var interop = new PptInteropService();
        using var dispatcher = new TestDispatcher();
        IReadOnlyList<InkStroke> shown = Array.Empty<InkStroke>();
        using (var later = new PptInkSession(interop, store))
        {
            Apply(later, deck);
            var pending = Offer(later, deck);
            Assert.Equal(original, Assert.Single(pending.LegacyDirectories));
            Assert.Empty(later.CaptureSlideInk(256));
            later.Save();
        }
        Assert.False(Directory.Exists(store.GetPresentationDirectory(deck.Presentation)));
        using var session = new PptInkSession(interop, store);
        session.ApplyCurrentInk = strokes => shown = strokes;
        session.CaptureCurrentInk = () => shown;
        Apply(session, deck);
        var notice = Offer(session, deck);
        Assert.Equal(original, Assert.Single(notice.LegacyDirectories));
        Assert.Empty(shown);
        Assert.False(await session.TryImportLegacyPresentationAsync(notice, _root));
        Assert.True(await dispatcher.Run(() => session.TryImportLegacyPresentationAsync(notice, original)));
        Assert.Equal(ink.Id, Assert.Single(shown).Id);
        Assert.False(session.IsCurrentNotice(notice));
        Assert.Equal(ink.Id, Assert.Single(InkFileStore.Load(Path.Combine(original, "slide-256.icink"))).Id);
        Assert.Empty(store.FindLegacyDirectories(deck.Presentation));
        Assert.Equal(ink.Id, Assert.Single(store.TryLoadSlide(deck.Presentation, 256)).Id);
    }

    [Fact]
    public async Task NewInkWhileCopyingBlocksThePublishAndLiveInputAlsoBlocksClearing()
    {
        var deck = Deck("Edited");
        var original = FlatArchive(deck, Stroke());
        var store = new PptInkFileStore(_root);
        using var interop = new PptInteropService();
        using var session = new PptInkSession(interop, store);
        using var dispatcher = new TestDispatcher();
        Apply(session, deck);
        var notice = Offer(session, deck);
        var recent = Stroke();
        int captures = 0;
        session.CaptureCurrentInk = () => ++captures == 1 ? Array.Empty<InkStroke>() : new[] { recent };
        session.InkInteractionActive = () => true;
        Assert.False(await session.TryImportLegacyPresentationAsync(notice, original));
        Assert.Equal(0, captures);
        session.InkInteractionActive = () => false;
        Assert.False(await dispatcher.Run(() => session.TryImportLegacyPresentationAsync(notice, original)));
        Assert.Equal(2, captures);
        Assert.False(Directory.Exists(store.GetPresentationDirectory(deck.Presentation)));
        Assert.True(Directory.Exists(original));
        session.Save();
        var backup = SlideInkMigrator.Backup(store.GetPresentationDirectory(deck.Presentation));
        session.InkInteractionActive = () => true;
        Assert.False(session.TryClearPresentationInk(notice, backup));
        Assert.Equal(recent.Id, Assert.Single(store.TryLoadSlide(deck.Presentation, 256)).Id);
    }

    private sealed class UnwritableStore : IPptInkStore
    {
        public int Attempts { get; private set; }
        public PptInkArchive Load(PptPresentationInfo presentation) => null;
        public void Save(PptInkArchive archive)
        {
            Attempts++;
            throw new IOException("Simulated write failure");
        }
    }

    [Fact]
    public void FailedClearDoesNotAcknowledgeSuccessOrDropLiveInk()
    {
        var deck = Deck("FullDisk");
        var store = new UnwritableStore();
        using var interop = new PptInteropService();
        using var session = new PptInkSession(interop, store);
        IReadOnlyList<InkStroke> shown = Array.Empty<InkStroke>();
        session.ApplyCurrentInk = strokes => shown = strokes;
        session.CaptureCurrentInk = () => shown;
        Apply(session, deck);
        var notice = Offer(session, deck);
        var ink = Stroke();
        shown = new[] { ink };
        Assert.False(session.TryClearPresentationInk(notice, _root));
        Assert.Equal(1, store.Attempts);
        Assert.Equal(ink.Id, Assert.Single(shown).Id);
        Assert.Equal(ink.Id, Assert.Single(session.CaptureSlideInk(256)).Id);
        session.InkManagedExternally = () => true;
        Assert.False(session.TryClearPresentationInk(notice, _root));
        Assert.Equal(1, store.Attempts);
    }

    [Fact]
    public void RecoveryInEditModeNeverClearsDesktopStrokesAndMappingMismatchTriggersReview()
    {
        var deck = Deck("NotPresenting", false);
        using var interop = new PptInteropService();
        using var session = new PptInkSession(interop);
        int applications = 0;
        session.ApplyCurrentInk = _ => applications++;
        Apply(session, deck);
        var notice = Offer(session, deck);
        Assert.False(notice.NeedsInkRecovery);
        Assert.True((notice with { OfferInkMappingReview = true }).NeedsInkRecovery);
        Assert.True((notice with { ResumeIndexDegraded = true }).NeedsInkRecovery);
        Assert.True((notice with { LegacyInkFilesDetected = true }).NeedsInkRecovery);
        session.ClearPresentationInk();
        Assert.Equal(0, applications);
    }
}
