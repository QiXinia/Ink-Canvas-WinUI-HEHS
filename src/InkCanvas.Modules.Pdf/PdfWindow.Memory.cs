namespace InkCanvas.Modules.Pdf;

public sealed partial class PdfWindow
{
    internal bool ReleaseInactiveResources() => _idleResources?.ReleaseNow() == true;

    private void ReleaseInactiveRendering()
    {
        EndDragScroll();
        StopScrollMotion();
        ReleaseNavigationPicture();
        _renderCancellation?.Cancel();
        _detailCancellation?.Cancel();
        _detailTimer.Stop();
        _generation++;
        ReleasePagePreviews();
        _detail?.Dispose();
        _detail = null;
        SuspendThumbnails();
        SuspendOrganizerThumbnails(clearCache: true);
        _ink.SuspendRendering();
    }

    private void RestoreRendering()
    {
        if (_closed || _renderingSuspendedForOperation) return;
        _ink.ResumeRendering();
        _paper.Invalidate();
        QueueViewportUpdate();
        QueuePageRendering();
        RefreshThumbnails();
        QueueOrganizerThumbnails();
    }
}
