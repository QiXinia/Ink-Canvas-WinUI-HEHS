using InkCanvas.Platform.Interop;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using System.Runtime.InteropServices;
using Windows.Graphics;
using WinRT.Interop;
using InkCanvas.Platform.System;
using InkCanvas.Controls.Controls;

namespace InkCanvas.App.Services;

/// <summary>
/// Native frames for application windows and borderless chrome for floating tools.
/// </summary>
public static class WindowChrome
{
    public static IntPtr GetHwnd(Window window) => WindowNative.GetWindowHandle(window);

    internal static void SetOwner(Window window, Window owner)
    {
        if (owner is not null) SetWindowLongPtr(GetHwnd(window), -8 /* GWLP_HWNDPARENT */, GetHwnd(owner));
    }

    [DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW")]
    private static extern nint SetWindowLongPtr(nint window, int index, nint value);

    private sealed class Placement
    {
        public int Kind; // 0 = physical px, 1 = DIP rect, 2 = DIP centre-on-primary
        public double X, Y, W, H;
    }

    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<Window, Placement> Placements = new();
    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<Window, ClippedWindowFrame> ClippedFrames = new();
    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<Window, List<Action>> DragCancellations = new();
    private readonly record struct SurfaceRect(double Left, double Top, double Right, double Bottom,
        double TopLeft, double TopRight, double BottomRight, double BottomLeft);

    public static void MakeBorderless(Window window, bool topmost = true, bool resizable = false, bool noActivate = false)
    {
        var appWindow = window.AppWindow;
        if (appWindow.Presenter is OverlappedPresenter)
        {
            // Configure before attachment so WinUI applies one native frame change.
            var presenter = OverlappedPresenter.Create();
            presenter.SetBorderAndTitleBar(false, false);
            presenter.IsResizable = resizable;
            presenter.IsMaximizable = resizable;
            presenter.IsMinimizable = resizable;
            presenter.IsAlwaysOnTop = topmost;
            appWindow.SetPresenter(presenter);
        }
        // No system backdrop: these windows paint their own tokenised surface.
        window.SystemBackdrop = null;
        SetRoundedCorners(window);
        if (noActivate)
        {
            var activation = new Platform.Windows.NonActivatingWindow(GetHwnd(window));
            var content = (FrameworkElement)window.Content;
            // Inherited by controls in the XAML island. Pointer interaction must not request focus.
            content.AllowFocusOnInteraction = false;
            content.Loaded += (_, _) => activation.RefreshChildren();
            window.Closed += (_, _) => activation.Dispose();
        }
        // Constructors place windows before the HWND exists, so GetDpiForWindow returns 0 and
        // DIP placements land at scale 1 (clipped content on 125%/150% monitors). Re-apply the
        // recorded DIP placement once, on first activation, when the monitor DPI is known.
        bool closed = false, initialPlacementApplied = false;
        window.Closed += (_, _) =>
        {
            closed = true;
            Core.Diagnostics.FileLog.WriteLogToFile($"window Closed: {window.Title}");
        };
        void ApplyInitialPlacement()
        {
            if (closed) return;
            if (!initialPlacementApplied && Placements.TryGetValue(window, out _))
            {
                initialPlacementApplied = true;
                // MoveAndResize throws ArgumentException inside the Activated callback itself;
                // defer one dispatcher tick so the window finishes activating first.
                window.DispatcherQueue.TryEnqueue(() =>
                {
                    // Re-read the CURRENT record: the shell may have placed the window explicitly
                    // (PlaceAboveBar etc.) between activation and this tick; re-applying the stale
                    // constructor placement would snap popups back to (100,100).
                    if (closed || !Placements.TryGetValue(window, out var cur)) return;
                    if (cur.Kind == 1) PlaceDip(window, cur.X, cur.Y, cur.W, cur.H);
                    else if (cur.Kind == 2) CenterOnPrimary(window, (int)cur.W, (int)cur.H);
                    // Kind 0 = explicit physical placement already applied by the caller.
                });
            }
        }
        window.Activated += (_, args) => { if (args.WindowActivationState != WindowActivationState.Deactivated) ApplyInitialPlacement(); };
        if (window.Content is FrameworkElement root) root.Loaded += (_, _) => ApplyInitialPlacement();
    }

    public static void ShowWithoutActivation(Window window)
    {
        window.AppWindow.Show(activateWindow: false);
        EnsureAbove(window);
    }

    public static void MakeStandard(Window window, int widthDip = 1000, int heightDip = 700, bool resizable = true, bool topmost = true)
    {
        bool wasClipped = ClippedFrames.TryGetValue(window, out var clippedFrame);
        if (wasClipped)
        {
            clippedFrame.Dispose();
            ClippedFrames.Remove(window);
        }
        window.ExtendsContentIntoTitleBar = false;
        if (window.AppWindow.Presenter is OverlappedPresenter presenter)
        {
            presenter.SetBorderAndTitleBar(true, true);
            presenter.IsResizable = resizable;
            presenter.IsMaximizable = resizable;
            presenter.IsMinimizable = true;
            presenter.IsAlwaysOnTop = topmost;
        }
        var hwnd = GetHwnd(window);
        if (wasClipped)
        {
            // The presenter may restore only WS_BORDER after a manually cleared native frame.
            int style = NativeMethods.GetWindowLongW(hwnd, NativeMethods.GWL_STYLE);
            NativeMethods.SetWindowLongW(hwnd, NativeMethods.GWL_STYLE, style | 0x00C00000 /* WS_CAPTION */);
            NativeMethods.SetWindowPos(hwnd, IntPtr.Zero, 0, 0, 0, 0,
                NativeMethods.SWP_NOMOVE | NativeMethods.SWP_NOSIZE | NativeMethods.SWP_NOACTIVATE
                | 0x0004 /* SWP_NOZORDER */ | 0x0020 /* SWP_FRAMECHANGED */);
        }
        SetWindowRgn(hwnd, IntPtr.Zero, true);
        int preference = 0, policy = 0;
        int border = unchecked((int)0xFFFFFFFF);
        DwmSetWindowAttribute(hwnd, 33, ref preference, sizeof(int));
        DwmSetWindowAttribute(hwnd, 2, ref policy, sizeof(int));
        DwmSetWindowAttribute(hwnd, 34, ref border, sizeof(int));
        int transitions = 0;
        DwmSetWindowAttribute(hwnd, 3, ref transitions, sizeof(int));
        bool placed = false, closed = false;
        window.Closed += (_, _) => closed = true;
        if (window.Content is FrameworkElement root)
        {
            void UpdateCaptionTheme()
            {
                if (closed) return;
                int dark = root.ActualTheme == ElementTheme.Dark ? 1 : 0;
                DwmSetWindowAttribute(hwnd, 20, ref dark, sizeof(int));
            }
            root.ActualThemeChanged += (_, _) => UpdateCaptionTheme();
            root.Loaded += (_, _) => UpdateCaptionTheme();
        }
        void Fit()
        {
            if (placed) return;
            placed = true;
            window.DispatcherQueue.TryEnqueue(() =>
            {
                if (closed) return;
                var work = GetWorkArea(window);
                double dpi = GetDpiScale(window);
                int width = Math.Min(work.Width, (int)Math.Ceiling(widthDip * dpi));
                int height = Math.Min(work.Height, (int)Math.Ceiling(heightDip * dpi));
                Place(window, work.X + (work.Width - width) / 2, work.Y + (work.Height - height) / 2, width, height);
            });
        }
        window.Activated += (_, args) => { if (args.WindowActivationState != WindowActivationState.Deactivated) Fit(); };
    }

    public static void Place(Window window, int x, int y, int width, int height)
    {
        Placements.AddOrUpdate(window, new Placement { Kind = 0, X = x, Y = y, W = width, H = height });
        PlaceCore(window, x, y, width, height);
    }

    /// <summary>Place content-sized chrome using physical client pixels, excluding the native frame.</summary>
    public static void PlaceClient(Window window, int x, int y, int width, int height)
    {
        // Establish the target DPI before WinUI calculates non-client metrics.
        var target = ScreenService.FromRect(new(x, y, width, height));
        MoveToMonitor(window, target);
        // A borderless presenter can retain a few pixels of non-client frame. MoveAndResize
        // sizes the outer HWND, so using a measured XAML size there cuts off the bottom/right.
        var client = window.AppWindow.ClientSize;
        if (client.Width != width || client.Height != height)
            window.AppWindow.ResizeClient(new SizeInt32(width, height));
        var outer = window.AppWindow.Size;
        var hwnd = GetHwnd(window);
        var origin = new NativeMethods.POINT();
        GetWindowRect(hwnd, out var frame);
        ClientToScreen(hwnd, ref origin);
        Place(window, x - (origin.X - frame.Left), y - (origin.Y - frame.Top), outer.Width, outer.Height);
    }

    /// <summary>Actual painted element bounds in physical screen pixels, including Viewbox scaling.</summary>
    public static PointInt32 GetClientPosition(Window window)
    {
        var origin = new NativeMethods.POINT();
        return ClientToScreen(GetHwnd(window), ref origin)
            ? new PointInt32(origin.X, origin.Y) : window.AppWindow.Position;
    }

    /// <summary>Actual painted element bounds in physical screen pixels, including Viewbox scaling.</summary>
    public static RectInt32 GetScreenBounds(Window window, FrameworkElement element)
    {
        var root = (FrameworkElement)window.Content;
        var origin = new NativeMethods.POINT();
        ClientToScreen(GetHwnd(window), ref origin);
        double dpi = root.XamlRoot?.RasterizationScale ?? GetDpiScale(window);
        var bounds = element.TransformToVisual(root).TransformBounds(
            new Windows.Foundation.Rect(0, 0, element.ActualWidth, element.ActualHeight));
        int left = origin.X + (int)Math.Floor(bounds.Left * dpi);
        int top = origin.Y + (int)Math.Floor(bounds.Top * dpi);
        return new RectInt32(left, top, (int)Math.Ceiling(bounds.Right * dpi) + origin.X - left,
            (int)Math.Ceiling(bounds.Bottom * dpi) + origin.Y - top);
    }

    public static RectInt32 GetWorkArea(RectInt32 anchor)
        => DisplayArea.GetFromRect(anchor, DisplayAreaFallback.Nearest).WorkArea;

    public static RectInt32 GetWorkArea(Window window)
        => DisplayArea.GetFromWindowId(window.AppWindow.Id, DisplayAreaFallback.Nearest).WorkArea;

    public static double GetDpiScale(RectInt32 anchor)
        => ScreenService.FromRect(new(anchor.X, anchor.Y, anchor.Width, anchor.Height)).DpiScale;

    public static Platform.System.ScreenRect GetClientBounds(IntPtr hwnd)
    {
        var origin = new NativeMethods.POINT();
        if (hwnd == IntPtr.Zero || !GetClientRect(hwnd, out var bounds) || !ClientToScreen(hwnd, ref origin))
            return ScreenService.FromWindow(hwnd).Bounds;
        return new(origin.X, origin.Y, bounds.Right - bounds.Left, bounds.Bottom - bounds.Top);
    }

    public static void MoveToMonitor(Window window, ScreenInfo target)
    {
        if (ScreenService.FromWindow(GetHwnd(window)).Handle == target.Handle) return;
        window.AppWindow.Move(new PointInt32(target.WorkArea.X, target.WorkArea.Y));
    }

    public static void CenterOnOwner(Window window, Window owner)
    {
        var target = ScreenService.FromWindow(GetHwnd(owner));
        double previousDpi = GetDpiScale(window);
        var size = window.AppWindow.Size;
        MoveToMonitor(window, target);
        int width = (int)Math.Ceiling(size.Width / previousDpi * target.DpiScale);
        int height = (int)Math.Ceiling(size.Height / previousDpi * target.DpiScale);
        var work = target.WorkArea;
        var fit = new ScreenRect(work.X + (work.Width - width) / 2,
            work.Y + (work.Height - height) / 2, width, height).FitInside(work);
        Place(window, fit.X, fit.Y, fit.Width, fit.Height);
    }

    public static void KeepVisible(Window window)
    {
        var pos = window.AppWindow.Position;
        var size = window.AppWindow.Size;
        var rect = new ScreenRect(pos.X, pos.Y, size.Width, size.Height);
        var fit = rect.FitInside(ScreenService.FromRect(rect).WorkArea);
        if (rect != fit) Place(window, fit.X, fit.Y, fit.Width, fit.Height);
    }

    /// <summary>Keep resizing available inside a clipped borderless client surface.</summary>
    public static void EnableClientResize(Window window)
    {
        var root = (FrameworkElement)window.Content;
        var input = Microsoft.UI.Input.InputNonClientPointerSource.GetForWindowId(window.AppWindow.Id);
        var kinds = new[] { Microsoft.UI.Input.NonClientRegionKind.LeftBorder, Microsoft.UI.Input.NonClientRegionKind.RightBorder,
            Microsoft.UI.Input.NonClientRegionKind.TopBorder, Microsoft.UI.Input.NonClientRegionKind.BottomBorder };
        (int Width, int Height, int Grip, bool Maximized) previous = default;
        void Update(object sender, object args)
        {
            if (root.XamlRoot is null) return;
            double dpi = root.XamlRoot.RasterizationScale;
            int width = (int)Math.Round(root.ActualWidth * dpi), height = (int)Math.Round(root.ActualHeight * dpi);
            int grip = (int)Math.Ceiling(7 * dpi);
            bool maximized = window.AppWindow.Presenter is OverlappedPresenter p && p.State == OverlappedPresenterState.Maximized;
            if (width <= 0 || height <= 0 || previous == (width, height, grip, maximized)) return;
            previous = (width, height, grip, maximized);
            if (maximized)
            {
                foreach (var kind in kinds) input.ClearRegionRects(kind);
                return;
            }
            input.SetRegionRects(kinds[0], new[] { new RectInt32(0, 0, grip, height) });
            input.SetRegionRects(kinds[1], new[] { new RectInt32(width - grip, 0, grip, height) });
            input.SetRegionRects(kinds[2], new[] { new RectInt32(0, 0, width, grip) });
            input.SetRegionRects(kinds[3], new[] { new RectInt32(0, height - grip, width, grip) });
        }
        root.LayoutUpdated += Update;
        window.Closed += (_, _) => root.LayoutUpdated -= Update;
    }

    public static PointInt32 GetPopupPosition(RectInt32 anchor, int width, int height, int gap)
    {
        var work = GetWorkArea(anchor);
        int x = Math.Clamp(anchor.X + (anchor.Width - width) / 2,
            work.X, work.X + Math.Max(0, work.Width - width));
        int y = anchor.Y - height - gap;
        if (y < work.Y) y = anchor.Y + anchor.Height + gap;
        return new PointInt32(x, Math.Clamp(y, work.Y, work.Y + Math.Max(0, work.Height - height)));
    }

    public static Action TrackAnchor(Window popup, IntPtr ownerHwnd, Action reanchor)
    {
        var owner = AppWindow.GetFromWindowId(Microsoft.UI.Win32Interop.GetWindowIdFromWindow(ownerHwnd));
        bool detached = false, pending = false;
        void Changed(AppWindow sender, AppWindowChangedEventArgs args)
        {
            if (detached || pending || (!args.DidPositionChange && !args.DidSizeChange) || !popup.AppWindow.IsVisible) return;
            pending = true;
            if (!popup.DispatcherQueue.TryEnqueue(() =>
            {
                pending = false;
                if (!detached && popup.AppWindow.IsVisible) reanchor();
            })) pending = false;
        }
        owner.Changed += Changed;
        return () => { detached = true; owner.Changed -= Changed; };
    }

    /// <summary>
    /// Clip the native window and its acrylic backdrop to the painted XAML cards. A transparent
    /// XAML background alone still leaves acrylic in margins, rounded corners and toolbar gaps.
    /// </summary>
    public static void ClipToSurfaces(Window window, Func<IEnumerable<Border>> getSurfaces)
    {
        (window.SystemBackdrop as ChromeBackdrop)?.TrackSurfaces(getSurfaces);
        var clippedFrame = ClippedFrames.GetValue(window, static current => new ClippedWindowFrame(current));
        clippedFrame.StopSurfaceTracking?.Invoke();
        var root = (FrameworkElement)window.Content;
        var lastRegion = new List<SurfaceRect>();
        var rects = new List<SurfaceRect>();
        bool closed = false, pending = false;
        void Update(object sender, object args)
        {
            (window.SystemBackdrop as ChromeBackdrop)?.TrackSurfaces(getSurfaces);
            if (root.XamlRoot is null) return;
            var hwnd = GetHwnd(window);
            if (!GetWindowRect(hwnd, out var frame)) return;
            var clientOrigin = new NativeMethods.POINT();
            if (!ClientToScreen(hwnd, ref clientOrigin)) return;
            double dpi = root.XamlRoot.RasterizationScale;
            rects.Clear();
            foreach (var surface in getSurfaces())
            {
                if (surface.Visibility != Visibility.Visible || surface.ActualWidth <= 0 || surface.ActualHeight <= 0) continue;
                var bounds = surface.TransformToVisual(root).TransformBounds(
                    new Windows.Foundation.Rect(0, 0, surface.ActualWidth, surface.ActualHeight));
                double scale = bounds.Width / surface.ActualWidth;
                int x = clientOrigin.X - frame.Left, y = clientOrigin.Y - frame.Top;
                rects.Add(new SurfaceRect(x + bounds.Left * dpi, y + bounds.Top * dpi,
                    x + bounds.Right * dpi, y + bounds.Bottom * dpi,
                    surface.CornerRadius.TopLeft * scale * dpi, surface.CornerRadius.TopRight * scale * dpi,
                    surface.CornerRadius.BottomRight * scale * dpi, surface.CornerRadius.BottomLeft * scale * dpi));
            }
            if (rects.Count == 0) return; // wait for the first real layout
            if (System.Runtime.InteropServices.CollectionsMarshal.AsSpan(rects)
                .SequenceEqual(System.Runtime.InteropServices.CollectionsMarshal.AsSpan(lastRegion))) return;
            var region = CreateRectRgn(0, 0, 0, 0);
            if (region == IntPtr.Zero) return;
            try
            {
                foreach (var r in rects)
                {
                    // Match pixel centres to the actual fractional XAML bounds and each corner.
                    // GDI RoundRectRgn rounds radii differently and leaves a one-pixel backdrop
                    // fringe at fractional DPI / Viewbox scales.
                    foreach (var strip in SurfaceStrips(r))
                    {
                        var part = CreateRectRgn(strip.X, strip.Y, strip.X + strip.Width, strip.Y + strip.Height);
                        if (part == IntPtr.Zero) return;
                        try { if (CombineRgn(region, region, part, 2 /* RGN_OR */) == 0) return; }
                        finally { NativeMethods.DeleteObject(part); }
                    }
                }
                if (SetWindowRgn(hwnd, region, true) == 0) return;
                region = IntPtr.Zero; // Windows owns the region after a successful SetWindowRgn.
                (lastRegion, rects) = (rects, lastRegion);
            }
            finally { if (region != IntPtr.Zero) NativeMethods.DeleteObject(region); }
        }
        void OnLayoutUpdated(object sender, object args)
        {
            if (closed || pending || !window.AppWindow.IsVisible) return;
            pending = true;
            window.DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, () =>
            {
                pending = false;
                if (!closed && window.AppWindow.IsVisible) Update(null, null);
            });
        }
        root.LayoutUpdated += OnLayoutUpdated;
        var appWindow = window.AppWindow;
        void OnVisibilityChanged(AppWindow sender, AppWindowChangedEventArgs args)
        {
            if (args.DidVisibilityChange && sender.IsVisible) OnLayoutUpdated(null, null);
        }
        appWindow.Changed += OnVisibilityChanged;
        clippedFrame.StopSurfaceTracking = () =>
        {
            closed = true;
            root.LayoutUpdated -= OnLayoutUpdated;
            appWindow.Changed -= OnVisibilityChanged;
        };
    }

    private static IEnumerable<RectInt32> SurfaceStrips(SurfaceRect r)
    {
        double maxRadius = Math.Max(0, Math.Min(r.Right - r.Left, r.Bottom - r.Top) / 2);
        double tl = Math.Clamp(r.TopLeft, 0, maxRadius), tr = Math.Clamp(r.TopRight, 0, maxRadius);
        double bl = Math.Clamp(r.BottomLeft, 0, maxRadius), br = Math.Clamp(r.BottomRight, 0, maxRadius);
        RectInt32 pending = default;
        for (int y = (int)Math.Ceiling(r.Top - 0.5); y < (int)Math.Ceiling(r.Bottom - 0.5); y++)
        {
            double cy = y + 0.5;
            double leftInset = Inset(cy, r.Top, r.Bottom, tl, bl);
            double rightInset = Inset(cy, r.Top, r.Bottom, tr, br);
            int left = (int)Math.Ceiling(r.Left + leftInset - 0.5);
            int right = (int)Math.Ceiling(r.Right - rightInset - 0.5);
            if (right <= left) continue;
            if (pending.Height > 0 && pending.X == left && pending.Width == right - left
                && pending.Y + pending.Height == y)
                pending.Height++;
            else
            {
                if (pending.Height > 0) yield return pending;
                pending = new RectInt32(left, y, right - left, 1);
            }
        }
        if (pending.Height > 0) yield return pending;

        static double Inset(double cy, double top, double bottom, double topRadius, double bottomRadius)
        {
            double radius, dy;
            if (topRadius > 0 && cy < top + topRadius)
            { radius = topRadius; dy = top + radius - cy; }
            else if (bottomRadius > 0 && cy > bottom - bottomRadius)
            { radius = bottomRadius; dy = cy - bottom + radius; }
            else return 0;
            return radius - Math.Sqrt(Math.Max(0, radius * radius - dy * dy));
        }
    }

    private static void PlaceCore(Window window, int x, int y, int width, int height)
    {
        var current = window.AppWindow;
        if (current.Position.X != x || current.Position.Y != y || current.Size.Width != width || current.Size.Height != height)
            current.MoveAndResize(new RectInt32(x, y, width, height));
    }

    /// <summary>Current monitor scale factor (logical DIPs per physical pixel).</summary>
    public static double GetDpiScale(Window window)
    {
        try
        {
            uint dpi = NativeMethods.GetDpiForWindow(GetHwnd(window));
            return dpi is 0 ? 1.0 : dpi / 96.0;
        }
        catch { return 1.0; }
    }

    /// <summary>
    /// Place a window using XAML logical coordinates. AppWindow expects physical pixels,
    /// therefore convert using that window's own monitor DPI.
    /// </summary>
    public static void PlaceDip(Window window, double xDip, double yDip, double widthDip, double heightDip)
    {
        double scale = GetDpiScale(window);
        PlaceClient(window,
            (int)Math.Round(xDip * scale), (int)Math.Round(yDip * scale),
            (int)Math.Ceiling(widthDip * scale), (int)Math.Ceiling(heightDip * scale));
        // Preserve DIP placement so first activation can reapply it at the settled monitor DPI.
        Placements.AddOrUpdate(window, new Placement { Kind = 1, X = xDip, Y = yDip, W = widthDip, H = heightDip });
    }

    /// <summary>
    /// Drag a borderless window from a designated surface. WinUI 3's island WndProc does not run
    /// the native HTCAPTION move loop, and it can stop delivering PointerMoved once a move
    /// repositions the island mid-gesture, so a dispatcher timer polls the native cursor between
    /// press and release and moves the window by the physical-pixel delta (8 DIP tap threshold).
    /// <para>
    /// <paramref name="fromAnywhere"/> (WPF floating-bar feel): presses on buttons also arm the
    /// drag; once the threshold crosses, the surface steals pointer capture so the button's
    /// Click never fires, while a clean tap still clicks normally.
    /// </para>
    /// </summary>
    public static void EnableDragMove(Window window, UIElement dragSurface, Action onDragMoved = null, bool fromAnywhere = false,
        Action onDragCompleted = null, Action<DependencyObject> onTap = null)
    {
        var hwnd = GetHwnd(window);
        var session = new Core.Input.WindowDragSession();
        bool nativePointer = false;
        bool mouseReleased = false;
        IntPtr mouseHook = IntPtr.Zero;
        Microsoft.UI.Xaml.Input.Pointer pointer = null;
        int mouseButton = 0;
        long mouseUp = 0, mouseDown = 0;
        double threshold = 0;
        DependencyObject tapSource = null;
        (int X, int Y) lastPosition = default;
        long releasedAt = 0;
        var timer = window.DispatcherQueue.CreateTimer();
        timer.Interval = TimeSpan.FromMilliseconds(16);
        MouseHookProc observeMouse = (code, message, data) =>
        {
            if (code >= 0 && (message.ToInt64() == mouseUp || message.ToInt64() == mouseDown))
                mouseReleased = true;
            return CallNextHookEx(IntPtr.Zero, code, message, data);
        };

        void Finish(bool complete)
        {
            bool moved = session.End();
            var captured = pointer;
            pointer = null;
            tapSource = null;
            timer.Stop();
            if (mouseHook != IntPtr.Zero)
            {
                UnhookWindowsHookEx(mouseHook);
                mouseHook = IntPtr.Zero;
                GC.KeepAlive(observeMouse);
            }
            if (captured is not null) dragSurface.ReleasePointerCapture(captured);
            if (moved && complete)
            {
                KeepVisible(window);
                onDragCompleted?.Invoke();
            }
        }

        // A nonactivating toolbar can receive a press while Windows denies GetAsyncKeyState
        // access to an elevated foreground window. Observe release for this drag only.
        bool MousePressed() => mouseHook != IntPtr.Zero ? !mouseReleased : NativeMethods.GetAsyncKeyState(mouseButton) < 0;

        bool ReadPosition(out NativeMethods.POINT position)
        {
            if (nativePointer)
            {
                bool found = NativeMethods.GetPointerInfo(pointer.PointerId, out var info);
                position = info.ptPixelLocation;
                return found && (info.pointerFlags & 0x0004 /* POINTER_FLAG_INCONTACT */) != 0;
            }
            return NativeMethods.GetCursorPos(out position);
        }

        NativeMethods.POINT RoutedPosition(Microsoft.UI.Xaml.Input.PointerRoutedEventArgs e)
        {
            var point = e.GetCurrentPoint(null).Position;
            var origin = GetClientPosition(window);
            double dpi = GetDpiScale(window);
            return new() { X = origin.X + (int)Math.Round(point.X * dpi), Y = origin.Y + (int)Math.Round(point.Y * dpi) };
        }

        void Move(NativeMethods.POINT current)
        {
            bool moved = session.IsDragging;
            if (!session.TryMove(current.X, current.Y, Environment.TickCount64, threshold, out var position))
            {
                if (!session.IsPressed) Finish(false);
                return;
            }
            if (!moved)
            {
                // Steal capture from a pressed button so its Click is suppressed for this gesture.
                if (fromAnywhere && pointer is not null) dragSurface.CapturePointer(pointer);
                onDragMoved?.Invoke();
            }
            if (position == lastPosition) return;
            if (NativeMethods.SetWindowPos(hwnd, IntPtr.Zero, position.X, position.Y, 0, 0,
                NativeMethods.SWP_NOSIZE | NativeMethods.SWP_NOACTIVATE | 0x0004 /* SWP_NOZORDER */))
                lastPosition = position;
        }

        // Moving the island can interrupt routed events. Keep tracking its native pointer.
        timer.Tick += (_, _) =>
        {
            if (!session.IsPressed) { timer.Stop(); return; }
            if (pointer.PointerDeviceType != Microsoft.UI.Input.PointerDeviceType.Mouse && !nativePointer) return;
            if ((pointer.PointerDeviceType == Microsoft.UI.Input.PointerDeviceType.Mouse && !MousePressed())
                || !ReadPosition(out var current))
            {
                // A captured tap can still have its routed release queued behind this tick.
                if (tapSource is not null && !session.IsDragging)
                {
                    long now = Environment.TickCount64;
                    if (releasedAt == 0) releasedAt = now;
                    if (now - releasedAt < 120) return;
                }
                Finish(true);
                return;
            }
            releasedAt = 0;
            Move(current);
        };

        void OnPressed(object sender, Microsoft.UI.Xaml.Input.PointerRoutedEventArgs e)
        {
            if (session.IsPressed) return;
            bool mouse = e.Pointer.PointerDeviceType == Microsoft.UI.Input.PointerDeviceType.Mouse;
            var point = e.GetCurrentPoint(dragSurface);
            if (mouse ? point.Properties.PointerUpdateKind != Microsoft.UI.Input.PointerUpdateKind.LeftButtonPressed
                : !point.IsInContact) return;
            bool interactive = HasInteractiveAncestor(e.OriginalSource as DependencyObject, dragSurface);
            if (!fromAnywhere && interactive) return;
            pointer = e.Pointer;
            nativePointer = !mouse && NativeMethods.GetPointerInfo(e.Pointer.PointerId, out _);
            var originCursor = (mouse || nativePointer) && ReadPosition(out var current) ? current : RoutedPosition(e);
            if (!GetWindowRect(hwnd, out var origin)) { Finish(false); return; }
            threshold = 8 * GetDpiScale(window);
            releasedAt = 0;
            lastPosition = (origin.Left, origin.Top);
            if (!interactive && onTap is not null) tapSource = e.OriginalSource as DependencyObject;
            session.Begin(origin.Left, origin.Top, originCursor.X, originCursor.Y, Environment.TickCount64);
            if (mouse)
            {
                bool swapped = NativeMethods.GetSystemMetrics(23 /* SM_SWAPBUTTON */) != 0;
                mouseButton = swapped ? 0x02 : 0x01;
                mouseUp = swapped ? 0x0205 /* WM_RBUTTONUP */ : NativeMethods.WM_LBUTTONUP;
                mouseDown = swapped ? 0x0204 /* WM_RBUTTONDOWN */ : NativeMethods.WM_LBUTTONDOWN;
                mouseReleased = false;
                mouseHook = SetWindowsHookExW(14 /* WH_MOUSE_LL */, observeMouse, IntPtr.Zero, 0);
            }
            if (!interactive) dragSurface.CapturePointer(pointer);
            timer.Start();
        }

        void OnMoved(object sender, Microsoft.UI.Xaml.Input.PointerRoutedEventArgs e)
        {
            if (pointer?.PointerId != e.Pointer.PointerId) return;
            Move((nativePointer || pointer.PointerDeviceType == Microsoft.UI.Input.PointerDeviceType.Mouse)
                && ReadPosition(out var current) ? current : RoutedPosition(e));
            if (session.IsDragging) e.Handled = true;
        }

        void OnReleased(object sender, Microsoft.UI.Xaml.Input.PointerRoutedEventArgs e)
        {
            if (!session.IsPressed || pointer?.PointerId != e.Pointer.PointerId) return;
            if (pointer.PointerDeviceType == Microsoft.UI.Input.PointerDeviceType.Mouse
                && e.GetCurrentPoint(dragSurface).Properties.PointerUpdateKind != Microsoft.UI.Input.PointerUpdateKind.LeftButtonReleased) return;
            Move(RoutedPosition(e));
            var source = session.IsPressed && !session.IsDragging ? tapSource : null;
            if (session.IsDragging) e.Handled = true;
            Finish(true);
            if (source is not null) onTap(source);
        }

        // handledEventsToo so button-handled presses/releases are seen in fromAnywhere mode.
        dragSurface.AddHandler(UIElement.PointerPressedEvent, new Microsoft.UI.Xaml.Input.PointerEventHandler(OnPressed), fromAnywhere);
        dragSurface.AddHandler(UIElement.PointerMovedEvent, new Microsoft.UI.Xaml.Input.PointerEventHandler(OnMoved), true);
        dragSurface.AddHandler(UIElement.PointerReleasedEvent, new Microsoft.UI.Xaml.Input.PointerEventHandler(OnReleased), fromAnywhere);
        dragSurface.PointerCanceled += (_, e) =>
        {
            if (pointer?.PointerId == e.Pointer.PointerId) Finish(false);
        };
        dragSurface.PointerCaptureLost += (_, e) =>
        {
            if (!session.IsPressed || pointer?.PointerId != e.Pointer.PointerId) return;
            // Moving the XAML island can drop capture while the mouse is still dragging.
            // Keep following the native cursor until button-up instead of ending after one step.
            if (pointer.PointerDeviceType == Microsoft.UI.Input.PointerDeviceType.Mouse
                && MousePressed()) return;
            if (nativePointer && ReadPosition(out var contactPosition)) return;
            if (session.IsDragging && pointer.PointerDeviceType != Microsoft.UI.Input.PointerDeviceType.Mouse
                && e.GetCurrentPoint(dragSurface).IsInContact) return;
            Finish(true);
        };
        void Cancel() => Finish(false);
        DragCancellations.GetOrCreateValue(window).Add(Cancel);
        if (dragSurface is FrameworkElement element) element.Unloaded += (_, _) => Cancel();
        window.AppWindow.Changed += (_, args) =>
        {
            if (args.DidVisibilityChange && !window.AppWindow.IsVisible) Cancel();
        };
        window.Closed += (_, _) => { Cancel(); DragCancellations.Remove(window); };
    }

    private delegate IntPtr MouseHookProc(int code, IntPtr message, IntPtr data);
    [DllImport("user32.dll")] private static extern IntPtr SetWindowsHookExW(int hook, MouseHookProc callback, IntPtr module, uint thread);
    [DllImport("user32.dll")] private static extern bool UnhookWindowsHookEx(IntPtr hook);
    [DllImport("user32.dll")] private static extern IntPtr CallNextHookEx(IntPtr hook, int code, IntPtr message, IntPtr data);

    internal static void CancelAllDragMoves()
    {
        foreach (var sessions in DragCancellations)
            foreach (var cancel in sessions.Value) cancel();
    }

    private static bool HasInteractiveAncestor(DependencyObject current, DependencyObject boundary)
    {
        while (current is not null)
        {
            if (current is Microsoft.UI.Xaml.Controls.Primitives.ButtonBase
                or Microsoft.UI.Xaml.Controls.TextBox
                or Microsoft.UI.Xaml.Controls.ComboBox
                or Microsoft.UI.Xaml.Controls.Slider
                or Microsoft.UI.Xaml.Controls.ToggleSwitch)
                return true;
            if (ReferenceEquals(current, boundary)) break;
            current = Microsoft.UI.Xaml.Media.VisualTreeHelper.GetParent(current);
        }
        return false;
    }

    /// <summary>
    /// Suppress touch/pen contact visuals and press-and-hold right-click feedback on a window
    /// (same set the Win32 overlay suppresses) so classroom touch writes without rings/dots.
    /// </summary>
    public static void SuppressTouchFeedback(Window window)
    {
        var hwnd = GetHwnd(window);
        if (hwnd == IntPtr.Zero) return;
        int disabled = 0;
        uint[] kinds = { 1, 3, 4, 5, 6, 7, 8, 9, 10, 11 };
        foreach (var kind in kinds)
            SetWindowFeedbackSetting(hwnd, kind, 0, sizeof(int), ref disabled);
    }

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern bool SetWindowFeedbackSetting(IntPtr h, uint feedback, uint flags, uint size, ref int configuration);

    /// <summary>0 = follow system, 1 = light, 2 = dark.</summary>
    public static void ApplyTheme(Window window, int theme)
    {
        if (window.Content is not FrameworkElement root) return;
        root.RequestedTheme = theme switch
        {
            1 => ElementTheme.Light,
            2 => ElementTheme.Dark,
            _ => ElementTheme.Default,
        };
        (window.SystemBackdrop as ChromeBackdrop)?.SetTheme(theme);
        var hwnd = GetHwnd(window);
        if ((NativeMethods.GetWindowLongW(hwnd, -16) & 0x00C00000) == 0x00C00000)
        {
            int dark = root.ActualTheme == ElementTheme.Dark ? 1 : 0;
            DwmSetWindowAttribute(hwnd, 20, ref dark, sizeof(int));
        }
    }

    /// <summary>
    /// Re-assert topmost without activating. Both the overlay and the chrome are topmost, so
    /// this keeps the chrome above the ink surface without stealing focus from a slideshow.
    /// </summary>
    public static void EnsureAbove(Window window, IntPtr overlay = default)
    {
        if (window?.AppWindow is not { } appWindow || !appWindow.IsVisible) return;
        if (appWindow.Presenter is OverlappedPresenter { IsAlwaysOnTop: false }) return;
        var hwnd = GetHwnd(window);
        if (hwnd == IntPtr.Zero || !NativeMethods.IsWindowVisible(hwnd)) return;
        if (overlay != IntPtr.Zero)
        {
            if (!NativeMethods.IsWindowVisible(overlay)) return;
            // Preserve popups (especially IME candidates) above our chrome. Only repair Z
            // order when the overlay actually covers this window, never raise it every poll.
            if (!IsAbove(overlay, hwnd)) return;
        }
        NativeMethods.SetWindowPos(hwnd, NativeMethods.HWND_TOPMOST, 0, 0, 0, 0,
            NativeMethods.SWP_NOMOVE | NativeMethods.SWP_NOSIZE | NativeMethods.SWP_NOACTIVATE);
    }

    internal static void PlaceImmediatelyAbove(Window window, nint surface)
    {
        var handle = GetHwnd(window);
        if (surface == 0 || !NativeMethods.IsWindowVisible(surface) || !IsAbove(surface, handle)) return;

        // Insert just above the surface so an already-visible dialog or IME stays in front.
        var previous = NativeMethods.GetWindow(surface, 3 /* GW_HWNDPREV */);
        NativeMethods.SetWindowPos(handle, previous == 0 ? NativeMethods.HWND_TOPMOST : previous, 0, 0, 0, 0,
            NativeMethods.SWP_NOMOVE | NativeMethods.SWP_NOSIZE | NativeMethods.SWP_NOACTIVATE);
    }

    internal static bool IsAbove(nint window, nint reference)
    {
        for (var above = NativeMethods.GetWindow(reference, 3 /* GW_HWNDPREV */);
             above != 0; above = NativeMethods.GetWindow(above, 3))
            if (above == window) return true;
        return false;
    }

    public static void CenterOnPrimary(Window window, int widthDip, int heightDip)
    {
        Placements.AddOrUpdate(window, new Placement { Kind = 2, W = widthDip, H = heightDip });
        double scale = GetDpiScale(window);
        var work = Platform.System.ScreenService.WorkArea;
        int widthPx = (int)Math.Ceiling(widthDip * scale);
        int heightPx = (int)Math.Ceiling(heightDip * scale);
        PlaceCore(window, work.X + (work.Width - widthPx) / 2,
                      work.Y + (work.Height - heightPx) / 2, widthPx, heightPx);
    }

    /// <summary>
    /// Configure rounded borderless content without extending a glass frame into XAML.
    /// Card-shaped tools install ClippedWindowFrame when their native region is attached.
    /// </summary>
    public static void SetRoundedCorners(Window window)
    {
        var hwnd = GetHwnd(window);
        if (hwnd == IntPtr.Zero) return;
        int preference = 2; // DWMWCP_ROUND
        int policy = 1;     // DWMNCRP_DISABLED: XAML owns the entire borderless client surface.
        int borderColor = unchecked((int)0xFFFFFFFE); // DWMWA_COLOR_NONE: no rectangular white halo
        DwmSetWindowAttribute(hwnd, 33 /* DWMWA_WINDOW_CORNER_PREFERENCE */, ref preference, sizeof(int));
        DwmSetWindowAttribute(hwnd, 2 /* DWMWA_NCRENDERING_POLICY */, ref policy, sizeof(int));
        DwmSetWindowAttribute(hwnd, 34 /* DWMWA_BORDER_COLOR */, ref borderColor, sizeof(int));
    }

    [System.Runtime.InteropServices.DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);

    [DllImport("user32.dll")] private static extern bool GetWindowRect(IntPtr hwnd, out NativeMethods.RECT rect);
    [DllImport("user32.dll")] private static extern bool GetClientRect(IntPtr hwnd, out NativeMethods.RECT rect);
    [DllImport("user32.dll")] private static extern bool ClientToScreen(IntPtr hwnd, ref NativeMethods.POINT point);
    [DllImport("user32.dll")] private static extern int SetWindowRgn(IntPtr hwnd, IntPtr region, bool redraw);
    [DllImport("gdi32.dll")] private static extern IntPtr CreateRectRgn(int left, int top, int right, int bottom);
    [DllImport("gdi32.dll")] private static extern int CombineRgn(IntPtr destination, IntPtr first, IntPtr second, int mode);
}
