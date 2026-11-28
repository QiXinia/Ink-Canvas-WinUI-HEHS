using InkCanvas.Core.Ink;
using InkCanvas.Features.Ppt;
using InkCanvas.Platform.Interop;
using InkCanvas.Platform.System;
using System.Runtime.InteropServices;

namespace InkCanvas.App.Services;

public sealed partial class ShellController
{
    private (string Deck, int Slide, nint Window) _videoRegionSlide;
    private IReadOnlyList<Rect> _slideVideoRegions = [];
    private ScreenRect _videoRegionViewport;
    private long _videoRegionRefreshAt;

    internal void UpdatePptVideoRegions(PptSnapshot snapshot, nint foregroundWindow)
    {
        if (Services.OverlayInk.HasActiveInteraction) return;
        if (!Services.Settings.PowerPoint.VideoClickThrough || _board is not null || DocumentActive || Overlay.ClickThrough
            || snapshot?.IsSlideShowRunning != true || snapshot.Presentation is not { } deck || snapshot.Slide is not { } slide
            || snapshot.WindowHandle == 0 || !IsForegroundSlideShow(snapshot.WindowHandle, foregroundWindow))
        {
            _videoRegionViewport = default;
            Overlay.Window.SetInputExclusions([]);
            return;
        }
        var key = (deck.Identity, slide.SlideId, snapshot.WindowHandle);
        var viewport = WindowChrome.GetClientBounds(snapshot.WindowHandle);
        if (viewport.Width <= 0 || viewport.Height <= 0 || deck.SlideWidth <= 0 || deck.SlideHeight <= 0)
        {
            _videoRegionViewport = default;
            Overlay.Window.SetInputExclusions([]);
            return;
        }
        long time = Environment.TickCount64;
        bool differentSlide = key != _videoRegionSlide;
        if (differentSlide || time >= _videoRegionRefreshAt)
        {
            _videoRegionSlide = key;
            var regions = Services.Ppt.GetSlideVideoRegions(slide.SlideId);
            _videoRegionRefreshAt = time + 3500;
            if (differentSlide || !_slideVideoRegions.SequenceEqual(regions)) _videoRegionViewport = default;
            _slideVideoRegions = regions;
        }
        if (_videoRegionViewport == viewport) return;
        _videoRegionViewport = viewport;
        double scale = Math.Min(viewport.Width / deck.SlideWidth, viewport.Height / deck.SlideHeight);
        double left = viewport.X + (viewport.Width - deck.SlideWidth * scale) / 2;
        double top = viewport.Y + (viewport.Height - deck.SlideHeight * scale) / 2;
        var holes = new List<ScreenRect>(_slideVideoRegions.Count);
        foreach (var region in _slideVideoRegions)
        {
            double x = left + Math.Clamp(region.Left, 0, deck.SlideWidth) * scale;
            double y = top + Math.Clamp(region.Top, 0, deck.SlideHeight) * scale;
            double right = left + Math.Clamp(region.Right, 0, deck.SlideWidth) * scale;
            double bottom = top + Math.Clamp(region.Bottom, 0, deck.SlideHeight) * scale;
            if (right - x < 4 || bottom - y < 4) continue;
            holes.Add(new((int)x, (int)y, (int)Math.Ceiling(right) - (int)x, (int)Math.Ceiling(bottom) - (int)y));
        }
        Overlay.Window.SetInputExclusions(holes.ToArray());
    }

    private static bool IsForegroundSlideShow(nint show, nint foreground)
    {
        if (foreground == 0) return false;
        if (foreground == show) return true;
        nint root = GetAncestor(show, 2);
        return root != 0 && GetAncestor(foreground, 2) == root;
    }

    [DllImport("user32.dll")] private static extern nint GetAncestor(nint window, uint flags);
}
