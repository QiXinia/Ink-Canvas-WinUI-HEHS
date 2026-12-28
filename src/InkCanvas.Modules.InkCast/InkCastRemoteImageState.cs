namespace InkCanvas.Modules.InkCast;

internal sealed class InkCastRemoteImageState(InkCastContent? liveKind)
{
    private bool _ended;
    internal bool IsLive => liveKind.HasValue && !_ended;
    internal bool Discarded { get; private set; }

    internal bool Accepts(InkCastContent kind) => !_ended
        && (liveKind is { } expected ? kind == expected : kind is InkCastContent.Jpeg or InkCastContent.Png or InkCastContent.Pdf);

    internal bool End(bool discard)
    {
        bool changed = IsLive || (discard && !Discarded);
        _ended = true;
        Discarded |= discard;
        return changed;
    }
}
