using System.Numerics;
using System.Runtime.InteropServices;
using InkCanvas.Ink;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media;

namespace InkCanvas.Controls.Controls;

/// <summary>DirectManipulation input for a WinUI canvas with its own view matrix.</summary>
public sealed class PrecisionTouchpad : IDisposable
{
    private const uint PointerHitTest = 0x0250, Touchpad = 5;
    private const uint ViewportOptions = 0x02 | 0x08 | 0x10;
    private const uint Configuration = 0x01 | 0x02 | 0x04 | 0x10 | 0x20 | 0x80;
    private static readonly Guid ManagerClass = new("54E211B6-3650-4F75-8334-FA359598E1C5");
    private static int _nextSubclass;
    private readonly Window _window;
    private readonly FrameworkElement _surface;
    private readonly Func<InkController> _getController;
    private readonly float _minimum, _maximum;
    private readonly nint _hwnd;
    private readonly nuint _subclassId = (nuint)Interlocked.Increment(ref _nextSubclass);
    private readonly SubclassProc _callback;
    private readonly HashSet<nint> _hooks = [];
    private IManager _manager;
    private IViewport _viewport;
    private IContent _content;
    private IUpdateManager _update;
    private NativeRect _viewportRect;
    private InkController _controller;
    private Matrix3x2 _lastNative;
    private Matrix3x2 _lastView;
    private Vector2 _origin, _anchor;
    private float _dpi;
    private long _contactAt;
    private bool _active, _moved, _disposed;

    public PrecisionTouchpad(Window window, FrameworkElement surface, Func<InkController> getController, float minimum, float maximum)
    {
        _window = window;
        _surface = surface;
        _getController = getController;
        _minimum = minimum;
        _maximum = maximum;
        _hwnd = WinRT.Interop.WindowNative.GetWindowHandle(window);
        _callback = ProcessMessage;
        _surface.Loaded += Loaded;
        _window.Activated += Activated;
        if (_surface.IsLoaded) Initialize();
    }

    public bool IsActive => _active;

    private void Loaded(object sender, RoutedEventArgs args) => Initialize();

    private void Activated(object sender, WindowActivatedEventArgs args)
    {
        if (args.WindowActivationState == WindowActivationState.Deactivated) End(stop: true);
        else Initialize();
    }

    private void Initialize()
    {
        if (_disposed || !_surface.IsLoaded) return;
        try
        {
            if (_manager is null)
            {
                _manager = (IManager)Activator.CreateInstance(Type.GetTypeFromCLSID(ManagerClass, throwOnError: true)!);
                var iid = typeof(IUpdateManager).GUID;
                Check(_manager.GetUpdateManager(in iid, out _update));
                iid = typeof(IViewport).GUID;
                Check(_manager.CreateViewport(0, _hwnd, in iid, out _viewport));
                Check(_viewport.SetViewportOptions(ViewportOptions));
                Check(_viewport.ActivateConfiguration(Configuration));
                iid = typeof(IContent).GUID;
                Check(_viewport.GetPrimaryContent(in iid, out _content));
                Check(_manager.Activate(_hwnd));
            }
            Hook(_hwnd);
            EnumChildWindows(_hwnd, (child, _) => { Hook(child); return true; }, 0);
        }
        catch (Exception ex) when (ex is COMException or InvalidCastException or TypeLoadException)
        {
            ReleaseNative();
            InkCanvas.Core.Diagnostics.FileLog.WriteLogToFile("DirectManipulation: " + ex.Message, InkCanvas.Core.Diagnostics.LogType.Error);
        }
    }

    private void Hook(nint window)
    {
        if (!_hooks.Contains(window) && SetWindowSubclass(window, _callback, _subclassId, 0)) _hooks.Add(window);
    }

    private nint ProcessMessage(nint window, uint message, nuint wParam, nint lParam, nuint id, nuint data)
    {
        if (message == 0x0082)
        {
            RemoveWindowSubclass(window, _callback, _subclassId);
            _hooks.Remove(window);
        }
        if (message == PointerHitTest && _viewport is not null)
        {
            uint pointer = (uint)(wParam & 0xffff);
            if (GetPointerType(pointer, out uint type) && type == Touchpad)
            {
                try { if (TryContact(pointer)) return 0; }
                catch (Exception ex) when (ex is COMException or InvalidOperationException) { End(stop: true); }
            }
        }
        return DefSubclassProc(window, message, wParam, lParam);
    }

    private bool TryContact(uint pointer)
    {
        if (_getController() is not { HasActiveInteraction: false, Playback: null } controller ||
            _surface.XamlRoot?.Content is not UIElement root || !GetCursorPos(out var cursor) || !ScreenToClient(_hwnd, ref cursor))
            return false;
        float dpi = (float)_surface.XamlRoot.RasterizationScale;
        var point = new Windows.Foundation.Point(cursor.X / dpi, cursor.Y / dpi);
        var top = VisualTreeHelper.FindElementsInHostCoordinates(point, root).FirstOrDefault();
        for (; top is not null && top != _surface; top = VisualTreeHelper.GetParent(top) as UIElement) { }
        if (top is null) return false;
        if (_active)
        {
            if (ReferenceEquals(controller, _controller)) return _viewport.SetContact(pointer) >= 0;
            End(stop: true);
        }
        if (!GetClientRect(_hwnd, out var rect) || rect.Right <= 0 || rect.Bottom <= 0) return false;
        if (rect != _viewportRect)
        {
            _viewport.Disable();
            if (_viewport.SetViewportRect(in rect) < 0 || _viewport.Enable() < 0) return false;
            _viewportRect = rect;
        }
        var identity = Matrix3x2.Identity;
        if (_content.SyncContentTransform(in identity, 6) < 0) return false;
        _update.Update(0);
        if (_content.GetContentTransform(out _lastNative, 6) < 0) return false;
        if (_viewport.SetContact(pointer) < 0) return false;
        var localOrigin = _surface.TransformToVisual(root).TransformPoint(default);
        _origin = new((float)localOrigin.X, (float)localOrigin.Y);
        _anchor = new Vector2((float)point.X, (float)point.Y) - _origin;
        _dpi = dpi;
        _controller = controller;
        _lastView = controller.ViewTransform;
        _contactAt = Environment.TickCount64;
        _moved = false;
        _active = true;
        CompositionTarget.Rendering += Render;
        return true;
    }

    private void Render(object sender, object args)
    {
        if (!ReferenceEquals(_getController(), _controller) || _controller.HasActiveInteraction ||
            _controller.ViewTransform != _lastView || _surface.XamlRoot?.RasterizationScale != _dpi ||
            _update.Update(0) < 0 || _viewport.GetStatus(out int state) < 0)
        { End(stop: true); return; }

        if (_content.GetContentTransform(out var current, 6) >= 0 && current != _lastNative && Matrix3x2.Invert(_lastNative, out var inverse))
        {
            var delta = inverse * current;
            float factor = delta.M11;
            var offset = delta.Translation / _dpi + _origin * (factor - 1);
            float scale = MathF.Sqrt(MathF.Abs(_lastView.GetDeterminant()));
            if (float.IsFinite(factor) && factor > 0 && float.IsFinite(scale) && scale > 0 &&
                float.IsFinite(offset.X) && float.IsFinite(offset.Y))
            {
                float constrained = Math.Clamp(scale * factor, _minimum, _maximum) / scale;
                offset += _anchor * (factor - constrained);
                _lastView *= Matrix3x2.CreateScale(constrained) * Matrix3x2.CreateTranslation(offset);
                _controller.SetView(_lastView);
                _moved = true;
            }
            _lastNative = current;
        }
        if (state is not (3 or 4) && (_moved || Environment.TickCount64 - _contactAt > 500))
            End(stop: false);
    }

    private void End(bool stop)
    {
        if (!_active) return;
        CompositionTarget.Rendering -= Render;
        _active = false;
        _controller = null;
        if (!stop) return;
        _viewport?.ReleaseAllContacts();
        _viewport?.Stop();
    }

    private void ReleaseNative()
    {
        End(stop: true);
        foreach (var window in _hooks) RemoveWindowSubclass(window, _callback, _subclassId);
        _hooks.Clear();
        _viewport?.Abandon();
        _manager?.Deactivate(_hwnd);
        foreach (var value in new object[] { _content, _viewport, _update, _manager })
            if (value is not null) Marshal.ReleaseComObject(value);
        _content = null; _viewport = null; _update = null; _manager = null;
        _viewportRect = default;
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _surface.Loaded -= Loaded;
        _window.Activated -= Activated;
        ReleaseNative();
    }

    private static void Check(int hr) => Marshal.ThrowExceptionForHR(hr);

    [StructLayout(LayoutKind.Sequential)]
    private readonly record struct NativeRect(int Left, int Top, int Right, int Bottom);
    [StructLayout(LayoutKind.Sequential)]
    private struct NativePoint { public int X, Y; }
    private delegate nint SubclassProc(nint window, uint message, nuint wParam, nint lParam, nuint id, nuint data);
    private delegate bool ChildProc(nint window, nint data);
    [DllImport("comctl32.dll")] private static extern bool SetWindowSubclass(nint hwnd, SubclassProc callback, nuint id, nuint data);
    [DllImport("comctl32.dll")] private static extern bool RemoveWindowSubclass(nint hwnd, SubclassProc callback, nuint id);
    [DllImport("comctl32.dll")] private static extern nint DefSubclassProc(nint hwnd, uint message, nuint wParam, nint lParam);
    [DllImport("user32.dll")] private static extern bool EnumChildWindows(nint window, ChildProc callback, nint data);
    [DllImport("user32.dll")] private static extern bool GetPointerType(uint id, out uint type);
    [DllImport("user32.dll")] private static extern bool GetCursorPos(out NativePoint point);
    [DllImport("user32.dll")] private static extern bool ScreenToClient(nint window, ref NativePoint point);
    [DllImport("user32.dll")] private static extern bool GetClientRect(nint window, out NativeRect rect);

    // ABI order from the Windows SDK directmanipulation.h.
    [ComImport, Guid("FBF5D3B4-70C7-4163-9322-5A6F660D6FBC"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IManager
    {
        [PreserveSig] int Activate(nint hwnd);
        [PreserveSig] int Deactivate(nint hwnd);
        [PreserveSig] int RegisterHitTestTarget(nint hwnd, nint target, uint flags);
        [PreserveSig] int ProcessInput(nint message, out int handled);
        [PreserveSig] int GetUpdateManager(in Guid iid, [MarshalAs(UnmanagedType.Interface)] out IUpdateManager result);
        [PreserveSig] int CreateViewport(nint frameInfo, nint hwnd, in Guid iid, [MarshalAs(UnmanagedType.Interface)] out IViewport result);
    }

    [ComImport, Guid("28B85A3D-60A0-48BD-9BA1-5CE8D9EA3A6D"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IViewport
    {
        [PreserveSig] int Enable();
        [PreserveSig] int Disable();
        [PreserveSig] int SetContact(uint pointer);
        [PreserveSig] int ReleaseContact(uint pointer);
        [PreserveSig] int ReleaseAllContacts();
        [PreserveSig] int GetStatus(out int status);
        [PreserveSig] int GetTag(in Guid iid, out nint value, out uint id);
        [PreserveSig] int SetTag(nint value, uint id);
        [PreserveSig] int GetViewportRect(out NativeRect rect);
        [PreserveSig] int SetViewportRect(in NativeRect rect);
        [PreserveSig] int ZoomToRect(float left, float top, float right, float bottom, int animate);
        [PreserveSig] int SetViewportTransform(in Matrix3x2 matrix, uint count);
        [PreserveSig] int SyncDisplayTransform(in Matrix3x2 matrix, uint count);
        [PreserveSig] int GetPrimaryContent(in Guid iid, [MarshalAs(UnmanagedType.Interface)] out IContent result);
        [PreserveSig] int AddContent(nint content);
        [PreserveSig] int RemoveContent(nint content);
        [PreserveSig] int SetViewportOptions(uint options);
        [PreserveSig] int AddConfiguration(uint config);
        [PreserveSig] int RemoveConfiguration(uint config);
        [PreserveSig] int ActivateConfiguration(uint config);
        [PreserveSig] int SetManualGesture(uint config);
        [PreserveSig] int SetChaining(uint types);
        [PreserveSig] int AddEventHandler(nint window, nint handler, out uint cookie);
        [PreserveSig] int RemoveEventHandler(uint cookie);
        [PreserveSig] int SetInputMode(uint mode);
        [PreserveSig] int SetUpdateMode(uint mode);
        [PreserveSig] int Stop();
        [PreserveSig] int Abandon();
    }

    [ComImport, Guid("B89962CB-3D89-442B-BB58-5098FA0F9F16"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IContent
    {
        [PreserveSig] int GetContentRect(out NativeRect rect);
        [PreserveSig] int SetContentRect(in NativeRect rect);
        [PreserveSig] int GetViewport(in Guid iid, out nint result);
        [PreserveSig] int GetTag(in Guid iid, out nint value, out uint id);
        [PreserveSig] int SetTag(nint value, uint id);
        [PreserveSig] int GetOutputTransform(out Matrix3x2 matrix, uint count);
        [PreserveSig] int GetContentTransform(out Matrix3x2 matrix, uint count);
        [PreserveSig] int SyncContentTransform(in Matrix3x2 matrix, uint count);
    }

    [ComImport, Guid("B0AE62FD-BE34-46E7-9CAA-D361FACBB9CC"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IUpdateManager
    {
        [PreserveSig] int RegisterWaitHandleCallback(nint handle, nint handler, out uint cookie);
        [PreserveSig] int UnregisterWaitHandleCallback(uint cookie);
        [PreserveSig] int Update(nint frameInfo);
    }
}
