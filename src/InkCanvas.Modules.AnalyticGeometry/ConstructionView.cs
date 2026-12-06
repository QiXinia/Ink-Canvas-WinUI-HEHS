using System.Numerics;
using System.Globalization;
using InkCanvas.AnalyticGeometry.Construction;
using InkCanvas.Controls.Controls;
using InkCanvas.Core.Localization;
using Microsoft.Graphics.Canvas;
using Microsoft.Graphics.Canvas.Geometry;
using Microsoft.Graphics.Canvas.Text;
using Microsoft.Graphics.Canvas.UI.Xaml;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Windows.UI;
using Windows.Storage.Streams;

namespace InkCanvas.Modules.AnalyticGeometry;

/// <summary>Native Win2D GeoGebra-style geometry view with crisp major/minor grid, axes arrowheads, and cached geometry.</summary>
public sealed partial class ConstructionView : UserControl, IDisposable
{
    private sealed record Drawing(ConstructionObject Object, GeometryValue Value, CanvasGeometry Lines,
        CanvasGeometry Fill, Vector2[] Points, Windows.Foundation.Rect? HitBounds, Windows.Foundation.Rect? FillBounds);
    private readonly CanvasControl _canvas = new() { ClearColor = Microsoft.UI.Colors.White };
    private readonly Canvas _widgets = new();
    private readonly Dictionary<string, FrameworkElement> _controls = new();
    private readonly Dictionary<string, Grid> _controlHosts = new();
    private readonly Dictionary<string, Button> _controlGrips = new();
    private ConstructionTypography _typography = ConstructionTypography.Default;
    private readonly CanvasTextFormat _font = new() { FontFamily = "Segoe UI", FontSize = ConstructionTypography.Default.AxisSize };
    private readonly CanvasTextFormat _labelFont = new() { FontFamily = "Cambria Math", FontSize = ConstructionTypography.Default.LabelSize };
    private readonly CanvasTextFormat _textFont = new() { FontFamily = "Cambria Math", FontSize = ConstructionTypography.Default.TextSize };
    private readonly List<Drawing> _drawings = new();
    private readonly Dictionary<string, Queue<GeoVector>> _traces = new();
    private readonly Dictionary<byte[], CanvasBitmap> _images = new();
    private readonly HashSet<byte[]> _pendingImages = new();
    private HashSet<byte[]> _imageData = new();
    private ConstructionSnapshot _state = new();
    private ConstructionEvaluation _evaluation;
    private GeometryProjection _projection;
    private string _dragging;
    private uint _dragPointerId;
    private bool _pointDragged;
    private Vector2 _pressed;
    private GeoVector _dragOrigin;
    private GeoVector _pendingPoint;
    private string _pendingPointLabel;
    private string _draggingPath;
    private GeometryValue _dragAttachment;
    private bool _draggingInRegion;
    private bool _pointMoveQueued;
    private string _dragControlLabel;
    private Vector2 _dragControlOffset;
    private uint _dragControlPointer;
    private string _hoveredLabel;
    private readonly HashSet<uint> _pointers = new();
    private bool _multiplePointers;
    private float _pointHitRadius = 11;
    private bool _dirty = true, _disposed;
    private string _cameraSignature;
    public string SelectedLabel { get; set; }
    public bool ConstructionToolActive { get; set; }
    internal bool IsSecondary { get; init; }
    internal bool IsSpatial { get; init; }
    internal int ProtocolStep { get; private set; } = int.MaxValue;
    internal event Action Interacted;
    internal sealed record ObjectPick(string Label, GeometryValue Value, int Output = 0, bool Inside = false)
    {
        public string Reference => Output == 0 ? Label : $"ConstructionOutput({Label},{Output})";
    }

    internal Func<ObjectPick, bool> AcceptToolObject { get; set; }
    private readonly HashSet<string> _toolHighlights = new(StringComparer.Ordinal);
    private GeoVector[] _toolMarkers = [];

    internal void ShowToolSelection(IEnumerable<string> highlights, GeoVector[] markers)
    {
        _toolHighlights.Clear();
        _toolHighlights.UnionWith(highlights);
        _toolMarkers = markers;
        _canvas.Invalidate();
    }
    public bool MoveAlongZAxis { get; set; }
    private GeoVector WorkPlaneNormal => NormalTo(_state.WorkPlane);
    internal static GeoVector NormalTo(GeometryWorkPlane plane) => plane switch
    {
        GeometryWorkPlane.XZ => new(0, 1, 0),
        GeometryWorkPlane.YZ => new(1, 0, 0),
        _ => new(0, 0, 1),
    };
    internal event Action<GeoVector, ObjectPick> Clicked;
    internal event Action<Vector2> GraphicsContextRequested;
    internal Func<GeoVector, GeometryValue> ToolPreview { get; set; }
    private Vector2? _previewPointer;
    public event Action<string, GeoVector> PointMoved;
    public event Action<ConstructionSnapshot> ViewChanged;
    public event Action GestureStarted;
    public event Action GestureEnded;
    public event Action<string, string> ControlChanged;
    public event Action<string> ControlClicked;
    public event Action<string> SelectionRequested;
    public event Action<string, string> ObjectEventTriggered;
    public event Action<string, string, IReadOnlyDictionary<string, double>> ClientEventTriggered;
    public bool TrackClientPointer { get; set; }
    internal ConstructionTypography Typography => _typography;

    internal void SetTypography(ConstructionTypography typography)
    {
        _typography = typography;
        _font.FontSize = typography.AxisSize;
        _labelFont.FontSize = typography.LabelSize;
        _textFont.FontSize = typography.TextSize;
        _canvas.Invalidate();
    }

    public ConstructionView()
    {
        IsTabStop = true;
        GotFocus += (_, _) => Interacted?.Invoke();
        Content = new Grid { Children = { _canvas, _widgets } };
        _canvas.Draw += Draw;
        SizeChanged += (_, _) => InvalidateGeometry();
        ManipulationMode = ManipulationModes.TranslateX | ManipulationModes.TranslateY | ManipulationModes.Scale;
        ManipulationStarted += (_, _) => GestureStarted?.Invoke();
        ManipulationDelta += (_, args) =>
        {
            if (_dragging is not null || ActualWidth < 1 || ActualHeight < 1) return;
            double scale = Math.Clamp(args.Delta.Scale, .5, 2);
            var delta = args.Delta.Translation;
            if (_state.ThreeDimensional && Math.Abs(scale - 1) < .001)
                SetView(_state with { Yaw = _state.Yaw + delta.X * .008, Pitch = Math.Clamp(_state.Pitch + delta.Y * .008, -Math.PI / 2, Math.PI / 2) });
            else
            {
                double units = Math.Max((_state.XMax - _state.XMin) / ActualWidth, (_state.YMax - _state.YMin) / ActualHeight);
                double dx = delta.X * units;
                double dy = delta.Y * units;
                SetView(Zoom(_state with { XMin = _state.XMin - dx, XMax = _state.XMax - dx, YMin = _state.YMin + dy, YMax = _state.YMax + dy },
                    scale, new((float)args.Position.X, (float)args.Position.Y)));
            }
            args.Handled = true;
        };
        ManipulationCompleted += (_, _) => GestureEnded?.Invoke();
        PointerPressed += Pressed;
        PointerMoved += Moved;
        PointerReleased += Released;
        PointerExited += (_, _) => { UpdateHovered(null); _previewPointer = null; InvalidateOverlay(); };
        RightTapped += (_, args) =>
        {
            if (_disposed || _projection is null) return;
            Focus(FocusState.Pointer);
            var position = args.GetPosition(this);
            GraphicsContextRequested?.Invoke(new((float)position.X, (float)position.Y));
            args.Handled = true;
        };
        Holding += (_, args) =>
        {
            if (args.HoldingState == Microsoft.UI.Input.HoldingState.Started && _pointers.Count == 1)
                _multiplePointers = true;
        };
        PointerCanceled += (_, args) => ClearPointer(args);
        PointerCaptureLost += (_, args) => ClearPointer(args);
        PointerWheelChanged += (_, args) =>
        {
            Interacted?.Invoke();
            var point = args.GetCurrentPoint(this);
            GestureStarted?.Invoke();
            SetView(Zoom(_state, Math.Pow(1.15, point.Properties.MouseWheelDelta / 120d), new((float)point.Position.X, (float)point.Position.Y)));
            GestureEnded?.Invoke();
            args.Handled = true;
        };
    }

    public void ZoomIn()
    {
        if (_disposed || ActualWidth < 1 || ActualHeight < 1) return;
        GestureStarted?.Invoke();
        SetView(Zoom(_state, 1.25, new((float)(ActualWidth * 0.5), (float)(ActualHeight * 0.5))));
        GestureEnded?.Invoke();
    }

    public void ZoomOut()
    {
        if (_disposed || ActualWidth < 1 || ActualHeight < 1) return;
        GestureStarted?.Invoke();
        SetView(Zoom(_state, 0.8, new((float)(ActualWidth * 0.5), (float)(ActualHeight * 0.5))));
        GestureEnded?.Invoke();
    }

    public void ResetView()
    {
        if (_disposed) return;
        GestureStarted?.Invoke();
        SetView(_state with { XMin = -10, XMax = 10, YMin = -7.5, YMax = 7.5, Yaw = -.6, Pitch = .65 });
        GestureEnded?.Invoke();
    }

    public void SetConstruction(ConstructionSnapshot state, ConstructionEvaluation evaluation, int protocolStep = int.MaxValue)
    {
        if (ReferenceEquals(_evaluation, evaluation) && ProtocolStep == protocolStep
            && _state == state) return;
        bool imageSourcesChanged = !ReferenceEquals(_state.Objects, state.Objects) || _state.ThreeDimensional != state.ThreeDimensional;
        bool objectsChanged = !ReferenceEquals(_state.Objects, state.Objects)
            || !ReferenceEquals(_evaluation, evaluation) || ProtocolStep != protocolStep
            || _state.ThreeDimensional != state.ThreeDimensional;
        _state = state;
        _evaluation = evaluation;
        ProtocolStep = protocolStep;
        if (imageSourcesChanged) SyncImages(state);
        if (objectsChanged)
        {
            UpdateWidgets();
            var traced = new HashSet<string>(StringComparer.Ordinal);
            foreach (var item in VisibleObjects().Where(item => item.Trace))
            {
                if (!evaluation.Values.TryGetValue(item.Label, out var value) || value.Kind != GeometryKind.Point || !value.Defined) continue;
                traced.Add(item.Label);
                if (!_traces.TryGetValue(item.Label, out var queue)) _traces[item.Label] = queue = new();
                if (queue.Count == 0 || (queue.Last() - value.Origin).Length > 1e-5) queue.Enqueue(value.Origin);
                while (queue.Count > 2048) queue.Dequeue();
            }
            foreach (string label in _traces.Keys.Where(label => !traced.Contains(label)).ToArray()) _traces.Remove(label);
        }
        InvalidateGeometry();
    }

    private void SyncImages(ConstructionSnapshot state)
    {
        _imageData = state.ThreeDimensional ? [] : state.Objects.Select(item => item.Image?.Data).OfType<byte[]>().ToHashSet();
        foreach (var data in _images.Keys.Where(data => !_imageData.Contains(data)).ToArray())
        {
            _images[data]?.Dispose();
            _images.Remove(data);
        }
        foreach (var data in _imageData)
            if (!_images.ContainsKey(data) && _pendingImages.Add(data)) _ = LoadImageAsync(data);
    }

    private async Task LoadImageAsync(byte[] data)
    {
        CanvasBitmap bitmap = null;
        try
        {
            using var memory = new MemoryStream(data, writable: false);
            using var stream = memory.AsRandomAccessStream();
            bitmap = await CanvasBitmap.LoadAsync(_canvas, stream);
        }
        catch (Exception error) { System.Diagnostics.Debug.WriteLine(error.Message); }
        finally { _pendingImages.Remove(data); }
        if (_disposed || !_imageData.Contains(data)) { bitmap?.Dispose(); return; }
        _images[data] = bitmap;
        InvalidateOverlay();
    }

    private void UpdateWidgets()
    {
        int index = 0;
        var retained = new HashSet<string>();
        foreach (var item in VisibleObjects())
        {
            if (!_evaluation.Values.TryGetValue(item.Label, out var value) || !value.Defined) continue;
            string kind = item.ShowSlider && value.Kind == GeometryKind.Scalar
                && double.TryParse(item.Definition, NumberStyles.Float, CultureInfo.InvariantCulture, out _)
                ? "slider" : value.ControlKind;
            if (kind.Length == 0) continue;
            string key = item.Label + ":" + kind;
            retained.Add(key);
            if (!_controls.TryGetValue(key, out var element))
            {
                string label = item.Label;
                switch (kind)
                {
                    case "slider":
                        var slider = new PointerSlider { Header = label, MinHeight = 44, Width = 180 };
                        slider.ValueChanged += (_, _) =>
                        {
                            if (slider.Tag is not true) ControlChanged?.Invoke(label, slider.Value.ToString("G15", CultureInfo.InvariantCulture));
                        };
                        slider.AddHandler(PointerPressedEvent, new PointerEventHandler((_, _) => GestureStarted?.Invoke()), true);
                        slider.AddHandler(PointerReleasedEvent, new PointerEventHandler((_, _) => GestureEnded?.Invoke()), true);
                        slider.AddHandler(PointerCaptureLostEvent, new PointerEventHandler((_, _) => GestureEnded?.Invoke()), true);
                        element = slider; break;
                    case "checkbox":
                        var checkbox = new CheckBox { Content = label, MinHeight = 44 };
                        checkbox.Click += (_, _) => ControlChanged?.Invoke(label, "Checkbox(" + (checkbox.IsChecked == true ? "1" : "0") + ")");
                        element = checkbox; break;
                    case "button":
                        var button = new Button { Content = value.Display, MinHeight = 44 };
                        button.Click += (_, _) => ControlClicked?.Invoke(label); element = button; break;
                    case "input":
                        var input = new TextBox { Header = value.ControlTarget, Text = value.Display, MinHeight = 44, Width = 170 };
                        input.LostFocus += (_, _) => ControlChanged?.Invoke(value.ControlTarget, input.Text);
                        input.KeyDown += (_, args) => { if (args.Key == Windows.System.VirtualKey.Enter) { ControlChanged?.Invoke(value.ControlTarget, input.Text); args.Handled = true; } };
                        element = input; break;
                    case "dropdown":
                        var dropdown = new ComboBox { MinHeight = 44, MinWidth = 140, ItemsSource = value.Options };
                        dropdown.SelectionChanged += (_, _) =>
                        {
                            if (dropdown.Tag is true || dropdown.SelectedIndex < 0) return;
                            if (_evaluation.Values.TryGetValue(label, out var current) && current.ControlKind == "dropdown")
                                ControlChanged?.Invoke(label, "Dropdown(" + current.ControlTarget + "," + (dropdown.SelectedIndex + 1) + ")");
                        };
                        dropdown.DropDownOpened += (_, _) => ClientEventTriggered?.Invoke(label, "OnDropdownOpened", null);
                        dropdown.DropDownClosed += (_, _) => ClientEventTriggered?.Invoke(label, "OnDropdownClosed",
                            new Dictionary<string, double> { ["index"] = dropdown.SelectedIndex });
                        element = dropdown; break;
                    default: continue;
                }
                element.PointerPressed += (_, args) => args.Handled = true;
                element.PointerReleased += (_, args) => args.Handled = true;
                element.ManipulationMode = ManipulationModes.System;
                var grip = new Button { Content = "⋮", Padding = new Thickness(0), MinWidth = 24, MinHeight = 36 };
                AutomationProperties.SetName(grip, Loc.T("modules.geometry.constructionView.dragHandle"));
                grip.AddHandler(PointerPressedEvent, new PointerEventHandler(ControlGripPressed), true);
                grip.AddHandler(PointerMovedEvent, new PointerEventHandler(ControlGripMoved), true);
                grip.AddHandler(PointerReleasedEvent, new PointerEventHandler(ControlGripReleased), true);
                grip.PointerCanceled += (_, args) => FinishControlGrip(args.Pointer.PointerId);
                grip.PointerCaptureLost += (_, args) => FinishControlGrip(args.Pointer.PointerId);
                var controlHost = new Grid { Width = 240, MinHeight = 44 };
                controlHost.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                controlHost.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                controlHost.Children.Add(grip);
                Grid.SetColumn(element, 1);
                controlHost.Children.Add(element);
                _controls[key] = element;
                _controlHosts[key] = controlHost;
                _controlGrips[key] = grip;
                _widgets.Children.Add(controlHost);
            }
            if (element is CheckBox check) check.IsChecked = value.Number != 0;
            if (element is Button action) action.Content = value.Display;
            if (element is PointerSlider numeric && !numeric.IsAdjusting)
            {
                numeric.Tag = true;
                numeric.Minimum = item.SliderMin;
                numeric.Maximum = item.SliderMax;
                numeric.StepFrequency = item.SliderStep;
                numeric.Value = Math.Clamp(value.Number, item.SliderMin, item.SliderMax);
                numeric.Tag = false;
            }
            if (element is TextBox box && box.FocusState == FocusState.Unfocused) box.Text = value.Display;
            if (element is ComboBox combo)
            {
                combo.Tag = true;
                if (!ReferenceEquals(combo.ItemsSource, value.Options)) combo.ItemsSource = value.Options;
                combo.SelectedIndex = value.ControlSelectionIndex;
                combo.Tag = false;
            }
            var host = _controlHosts[key];
            if (_dragControlLabel != item.Label)
            {
                Canvas.SetLeft(host, item.ControlPositionSet ? item.ControlX : 16);
                Canvas.SetTop(host, item.ControlPositionSet ? item.ControlY : 12 + index * 72);
            }
            index++;
        }
        foreach (string key in _controls.Keys.Where(key => !retained.Contains(key)).ToArray())
        {
            _widgets.Children.Remove(_controlHosts[key]);
            _controls.Remove(key);
            _controlHosts.Remove(key);
            _controlGrips.Remove(key);
        }
    }

    private IEnumerable<ConstructionObject> VisibleObjects() => _state.Objects.Take(ProtocolStep).Where(IsVisible);

    private bool IsVisible(ConstructionObject item) => _evaluation.IsVisible(item)
        && (IsSecondary ? item.ShowInSecondaryGraphics : _state.ThreeDimensional ? !item.HideInSpatialGraphics : !item.HideInPrimaryGraphics);

    private void ControlGripPressed(object sender, PointerRoutedEventArgs args)
    {
        string key = _controlGrips.FirstOrDefault(pair => ReferenceEquals(pair.Value, sender)).Key;
        if (key is null || !_controlHosts.TryGetValue(key, out var host)) return;
        _dragControlLabel = key[..key.IndexOf(':')];
        _dragControlPointer = args.Pointer.PointerId;
        var point = args.GetCurrentPoint(_widgets).Position;
        _dragControlOffset = new((float)point.X - (float)Canvas.GetLeft(host), (float)point.Y - (float)Canvas.GetTop(host));
        ((Button)sender).CapturePointer(args.Pointer);
        args.Handled = true;
    }

    private void ControlGripMoved(object sender, PointerRoutedEventArgs args)
    {
        if (_dragControlLabel is null || args.Pointer.PointerId != _dragControlPointer) return;
        string key = _controlHosts.Keys.FirstOrDefault(candidate => candidate.StartsWith(_dragControlLabel + ":", StringComparison.Ordinal));
        if (key is null || !_controlHosts.TryGetValue(key, out var host)) return;
        var point = args.GetCurrentPoint(_widgets).Position;
        Canvas.SetLeft(host, Math.Max(0, point.X - _dragControlOffset.X));
        Canvas.SetTop(host, Math.Max(0, point.Y - _dragControlOffset.Y));
        args.Handled = true;
    }

    private void ControlGripReleased(object sender, PointerRoutedEventArgs args)
    {
        if (_dragControlLabel is null || args.Pointer.PointerId != _dragControlPointer) return;
        string key = _controlHosts.Keys.FirstOrDefault(candidate => candidate.StartsWith(_dragControlLabel + ":", StringComparison.Ordinal));
        string label = _dragControlLabel;
        FinishControlGrip(args.Pointer.PointerId);
        if (key is not null && _controlHosts.TryGetValue(key, out var host))
        {
            double x = Canvas.GetLeft(host), y = Canvas.GetTop(host);
            ControlChanged?.Invoke(label, $"SetControlPosition({x.ToString("G15", CultureInfo.InvariantCulture)},{y.ToString("G15", CultureInfo.InvariantCulture)})");
        }
        args.Handled = true;
    }

    private void FinishControlGrip(uint pointerId)
    {
        if (_dragControlLabel is null || pointerId != _dragControlPointer) return;
        _dragControlLabel = null;
        _dragControlPointer = 0;
    }

    public void InvalidateGeometry()
    {
        if (_disposed) return;
        _dirty = true;
        _projection = new(_state, Math.Max(1, ActualWidth), Math.Max(1, ActualHeight));
        _canvas.Invalidate();
    }

    private void SetView(ConstructionSnapshot state)
    {
        _state = state;
        InvalidateGeometry();
        ViewChanged?.Invoke(state);
    }

    internal void InvalidateOverlay()
    {
        if (!_disposed) _canvas.Invalidate();
    }

    private ConstructionSnapshot Zoom(ConstructionSnapshot state, double scale, Vector2 center)
    {
        double units = Math.Max((state.XMax - state.XMin) / Math.Max(1, ActualWidth), (state.YMax - state.YMin) / Math.Max(1, ActualHeight));
        double x = (state.XMin + state.XMax) / 2 + (center.X - ActualWidth / 2) * units;
        double y = (state.YMin + state.YMax) / 2 - (center.Y - ActualHeight / 2) * units;
        double span = (state.XMax - state.XMin) / scale;
        if (span is < 1e-4 or > 1e6) return state;
        return state with { XMin = x + (state.XMin - x) / scale, XMax = x + (state.XMax - x) / scale,
            YMin = y + (state.YMin - y) / scale, YMax = y + (state.YMax - y) / scale };
    }

    private void Pressed(object sender, PointerRoutedEventArgs args)
    {
        Interacted?.Invoke();
        if (_disposed || _projection is null) return;
        var point = args.GetCurrentPoint(this);
        if (point.Properties.IsRightButtonPressed || point.Properties.IsMiddleButtonPressed) return;
        if (args.Pointer.PointerDeviceType == Microsoft.UI.Input.PointerDeviceType.Mouse && !point.Properties.IsLeftButtonPressed) return;
        _pointHitRadius = args.Pointer.PointerDeviceType == Microsoft.UI.Input.PointerDeviceType.Touch ? 18 : 11;
        Focus(FocusState.Pointer);
        _pointers.Add(args.Pointer.PointerId);
        if (_pointers.Count > 1) { _multiplePointers = true; EndDrag(); EndProbeDrag(); return; }
        _pressed = new((float)point.Position.X, (float)point.Position.Y);
        if (StartProbeDrag(args)) return;
        if (TrackClientPointer)
            ClientEventTriggered?.Invoke("", "OnMouseDown", new Dictionary<string, double> { ["x"] = _pressed.X, ["y"] = _pressed.Y });
        string hit = ConstructionToolActive ? null : HitTest(_pressed);
        if (hit is not null)
        {
            if (SelectedLabel != hit) SelectionRequested?.Invoke(hit);
            SelectedLabel = hit;
            var item = _state.Objects.First(item => item.Label == hit);
            string driver = ConstructionDocument.DynamicPointDriver(item);
            var movable = driver is null ? item : _state.Objects.FirstOrDefault(obj => obj.Label == driver);
            var movableValue = movable is not null ? _evaluation.Values.GetValueOrDefault(movable.Label) : null;
            bool freePoint = movable is { Fixed: false } && ConstructionDocument.IsFreePoint(movable);
            _draggingPath = movableValue is not null && movable is { Fixed: false } ? ConstructionDocument.AttachedPath(movable, movableValue) : null;
            if (!item.Fixed && _evaluation.Values[hit].Kind == GeometryKind.Point
                && (freePoint || _draggingPath is not null))
            {
                _dragging = hit;
                _dragAttachment = movableValue.AttachmentTarget;
                _draggingInRegion = ConstructionDocument.IsRegionPoint(movable);
                _dragPointerId = args.Pointer.PointerId;
                _pointDragged = false;
                _dragOrigin = _evaluation.Values[hit].Origin;
                ManipulationMode = ManipulationModes.None;
                CapturePointer(args.Pointer);
                args.Handled = true;
            }
        }
        _canvas.Invalidate();
    }

    private void Moved(object sender, PointerRoutedEventArgs args)
    {
        if (_probePointer == args.Pointer.PointerId)
        {
            var position = args.GetCurrentPoint(this).Position;
            MoveProbe(new((float)position.X, (float)position.Y));
            args.Handled = true;
            return;
        }
        if (_dragging is null)
        {
            if (_multiplePointers) return;
            var hover = args.GetCurrentPoint(this).Position;
            var pixel = new Vector2((float)hover.X, (float)hover.Y);
            if (ToolPreview is not null)
            {
                _previewPointer = pixel;
                InvalidateOverlay();
            }
            else if (!ConstructionToolActive) UpdateHovered(HitTest(pixel));
            return;
        }
        if (args.Pointer.PointerId != _dragPointerId) return;
        var point = args.GetCurrentPoint(this).Position;
        var screen = new Vector2((float)point.X, (float)point.Y);
        if (!_pointDragged)
        {
            if (Vector2.DistanceSquared(screen, _pressed) < 9) return;
            _pointDragged = true;
            GestureStarted?.Invoke();
            ObjectEventTriggered?.Invoke(_dragging, "OnDragStart");
        }
        try
        {
            GeoVector position;
            var attached = _draggingPath is null ? null : _dragAttachment;
            if (_state.ThreeDimensional && attached is not null && _draggingInRegion
                && TryRegionPosition(screen, attached, out var spatialRegion))
                position = spatialRegion;
            else if (_state.ThreeDimensional && attached is not null && !_draggingInRegion
                && _projection.TryPickPath(screen, attached, out var spatialPath))
                position = spatialPath;
            else if (_state.ThreeDimensional && MoveAlongZAxis)
            {
                var axis = _projection.Project(_dragOrigin + WorkPlaneNormal) - _projection.Project(_dragOrigin);
                double offset = Vector2.Dot(screen - _pressed, axis) / Math.Max(.01f, axis.LengthSquared());
                position = _dragOrigin + WorkPlaneNormal * offset;
            }
            else if (!_state.ThreeDimensional)
                position = _dragOrigin + _projection.Unproject(screen) - _projection.Unproject(_pressed);
            else if (_projection.TryUnprojectOnPlane(screen, _dragOrigin, WorkPlaneNormal, out var next)
                && _projection.TryUnprojectOnPlane(_pressed, _dragOrigin, WorkPlaneNormal, out var start))
                position = _dragOrigin + next - start;
            else return;
            QueuePointMove(_dragging, _draggingPath is null && !MoveAlongZAxis ? CapturePoint(position) : position);
        }
        catch (InvalidOperationException) { }
        args.Handled = true;
    }

    private void Released(object sender, PointerRoutedEventArgs args)
    {
        var position = args.GetCurrentPoint(this).Position;
        var point = new Vector2((float)position.X, (float)position.Y);
        uint pointerId = args.Pointer.PointerId;
        if (!_pointers.Contains(pointerId)) return;
        if (_probePointer == pointerId)
        {
            MoveProbe(point);
            EndProbeDrag();
            ClearPointer(args);
            ReleasePointerCapture(args.Pointer);
            args.Handled = true;
            return;
        }
        bool pointPress = _dragging is not null && pointerId == _dragPointerId;
        string clickedPoint = pointPress ? _dragging : null;
        bool click = pointPress ? !_pointDragged : _dragging is null && Vector2.DistanceSquared(point, _pressed) < 144;
        if (pointPress) EndDrag();
        if (!_multiplePointers && click && _projection is not null)
        {
            try
            {
                if (ConstructionToolActive) PickConstructionAt(point);
                else
                {
                    var hit = clickedPoint is null
                        ? PickObject(point)
                        : new ObjectPick(clickedPoint, _evaluation.Values[clickedPoint]);
                    Clicked?.Invoke(PositionAt(point, hit), hit);
                }
            }
            catch (InvalidOperationException) { }
        }
        _pointers.Remove(args.Pointer.PointerId);
        if (_pointers.Count == 0) _multiplePointers = false;
        ReleasePointerCapture(args.Pointer);
    }

    private void EndDrag()
    {
        if (_dragging is null) return;
        FlushPointMove();
        string label = _dragging;
        bool moved = _pointDragged;
        _dragging = null;
        _draggingPath = null;
        _dragAttachment = null;
        _draggingInRegion = false;
        _dragPointerId = 0;
        _pointDragged = false;
        ManipulationMode = ManipulationModes.TranslateX | ManipulationModes.TranslateY | ManipulationModes.Scale;
        if (moved)
        {
            GestureEnded?.Invoke();
            ObjectEventTriggered?.Invoke(label, "OnDragEnd");
        }
    }

    private void UpdateHovered(string label)
    {
        if (label == _hoveredLabel) return;
        if (_hoveredLabel is not null) ObjectEventTriggered?.Invoke(_hoveredLabel, "OnMouseOut");
        _hoveredLabel = label;
        if (label is not null) ObjectEventTriggered?.Invoke(label, "OnMouseOver");
    }

    private void FlushPointMoveOnFrame(object sender, object args) => FlushPointMove();

    private void QueuePointMove(string label, GeoVector point)
    {
        _pendingPointLabel = label;
        _pendingPoint = point;
        if (_pointMoveQueued) return;
        _pointMoveQueued = true;
        CompositionTarget.Rendering += FlushPointMoveOnFrame;
    }

    private void FlushPointMove()
    {
        if (!_pointMoveQueued) return;
        CompositionTarget.Rendering -= FlushPointMoveOnFrame;
        _pointMoveQueued = false;
        if (_pendingPointLabel is not null && _dragging == _pendingPointLabel) PointMoved?.Invoke(_pendingPointLabel, _pendingPoint);
        _pendingPointLabel = null;
    }

    public bool IsDraggingPoint => _dragging is not null;


    private void ClearPointer(PointerRoutedEventArgs args)
    {
        if (_probePointer == args.Pointer.PointerId) EndProbeDrag();
        if (args.Pointer.PointerId == _dragPointerId) EndDrag();
        _pointers.Remove(args.Pointer.PointerId);
        if (_pointers.Count == 0) _multiplePointers = false;
    }

    private string HitTest(Vector2 point) => PickObject(point)?.Label;

    internal void PickConstructionAt(Vector2 point)
    {
        if (_evaluation is null || _projection is null) return;
        var hit = PickObject(point, AcceptToolObject);
        Clicked?.Invoke(PositionAt(point, hit), hit);
    }

    internal Vector2 Project(GeoVector position) => _projection.Project(position);
    internal GeoVector PositionAt(Vector2 pixel, ObjectPick pick = null)
    {
        if (!_state.ThreeDimensional) return _projection.Unproject(pixel);
        if (pick?.Value.Kind == GeometryKind.Point) return pick.Value.Origin;
        if (pick is not null)
        {
            if (pick.Inside && TryRegionPosition(pixel, pick.Value, out var region)) return region;
            if (_projection.TryPickPath(pixel, pick.Value, out var path)) return path;
        }
        if (_projection.TryUnprojectOnPlane(pixel, WorkPlaneNormal * _state.WorkPlaneOffset, WorkPlaneNormal, out var projected))
            return projected;
        return new(double.NaN, double.NaN, double.NaN);
    }

    internal Vector2 ContextPosition(string label)
    {
        var center = new Vector2((float)ActualWidth / 2, (float)ActualHeight / 2);
        if (_projection is null || _evaluation?.Values.GetValueOrDefault(label) is not { Defined: true } value) return center;
        var pixel = Project(value.TextAnchor ?? (value.Points.Count > 0 ? value.Points[0] : value.Origin));
        return pixel.X >= 0 && pixel.X < ActualWidth && pixel.Y >= 0 && pixel.Y < ActualHeight ? pixel : center;
    }

    internal ObjectPick[] PickObjectsAt(Vector2 point)
        => FindHits(point, points: true, splitOutputs: true).OrderBy(hit => hit.Distance).Select(hit => hit.Object)
            .Concat(FindHits(point, points: false, splitOutputs: true).Select(hit => hit.Object))
            .Concat(FindRegions(point)).DistinctBy(hit => hit.Reference).Take(24).ToArray();

    internal ObjectPick[] PickPathsAt(Vector2 point, Func<ObjectPick, bool> accepts)
        => FindHits(point, points: false, accepts).Select(hit => hit.Object).Take(6).ToArray();

    internal ObjectPick PickObject(Vector2 point, Func<ObjectPick, bool> accepts = null, bool includePoints = true)
        => (includePoints ? PickPointAt(point, accepts) : null)
            ?? FindHits(point, points: false, accepts).FirstOrDefault().Object
            ?? FindRegions(point, accepts).FirstOrDefault();

    internal ObjectPick PickPointAt(Vector2 point, Func<ObjectPick, bool> accepts = null)
    {
        ObjectPick nearest = null;
        float best = float.PositiveInfinity;
        double depth = double.NegativeInfinity;
        foreach (var hit in FindHits(point, points: true, accepts))
        {
            double candidateDepth = _state.ThreeDimensional ? _projection.Depth(hit.Object.Value.Origin) : 0;
            if (hit.Distance > best || hit.Distance == best && (candidateDepth < depth
                || candidateDepth == depth && hit.Object.Label != SelectedLabel)) continue;
            nearest = hit.Object;
            best = hit.Distance;
            depth = candidateDepth;
        }
        return nearest;
    }

    private IEnumerable<(ObjectPick Object, float Distance)> FindHits(Vector2 point, bool points,
        Func<ObjectPick, bool> accepts = null, bool splitOutputs = false)
    {
        if (_evaluation is null || _projection is null) yield break;
        bool cached = !_dirty && !_state.Anaglyph;
        for (int i = (cached ? _drawings.Count : _state.Objects.Count) - 1; i >= 0; i--)
        {
            var drawing = cached ? _drawings[i] : null;
            var item = drawing?.Object ?? _state.Objects[i];
            var value = drawing?.Value ?? _evaluation.Values.GetValueOrDefault(item.Label);
            if (value is not { Defined: true } || !cached && (i >= ProtocolStep || !IsVisible(item))) continue;
            if (item.Image is not null) continue;
            if (drawing is not null && !points && (drawing.HitBounds is not { } bounds
                || !bounds.Contains(new Windows.Foundation.Point(point.X, point.Y)))) continue;
            if (value.Kind == GeometryKind.List && (accepts is not null || splitOutputs))
            {
                for (int output = value.Items.Count - 1; output >= 0; output--)
                {
                    if (Match(item, value.Items[output], null, output + 1) is { } outputHit) yield return outputHit;
                }
            }
            else if (Match(item, value, drawing) is { } hit) yield return hit;
        }

        (ObjectPick Object, float Distance)? Match(ConstructionObject item, GeometryValue value, Drawing drawing, int output = 0)
        {
            if (!value.Defined || points && value.Kind is not (GeometryKind.Point or GeometryKind.List)) return null;
            if (!points && value.Kind == GeometryKind.Point) return null;
            var pick = new ObjectPick(item.Label, value, output);
            if (accepts is not null && !accepts(pick)) return null;
            if (points)
            {
                float best = float.PositiveInfinity;
                if (drawing is not null)
                    foreach (var projected in drawing.Points) best = Math.Min(best, Vector2.DistanceSquared(projected, point));
                else
                    foreach (var position in value.Points) best = Math.Min(best, Vector2.DistanceSquared(Project(position), point));
                float radius = Math.Max(_pointHitRadius, GeometryObjectStyle.Radius(item) + 2);
                return best <= radius * radius ? (pick, best) : null;
            }
            if (drawing is not null) return drawing.Lines.StrokeContainsPoint(point, 20) ? (pick, 0) : null;
            foreach (var path in _projection.Paths(value))
            for (int i = 1; i < path.Length; i++)
            {
                var direction = path[i] - path[i - 1];
                float t = Math.Clamp(Vector2.Dot(point - path[i - 1], direction) / Math.Max(.001f, direction.LengthSquared()), 0, 1);
                if (Vector2.DistanceSquared(path[i - 1] + t * direction, point) < 100) return (pick, 0);
            }
            return null;
        }
    }

    private IEnumerable<ObjectPick> FindRegions(Vector2 point, Func<ObjectPick, bool> accepts = null)
    {
        if (_evaluation is null || _projection is null) yield break;
        if (_state.ThreeDimensional)
        {
            foreach (var hit in FindSpatialRegions(point, accepts).OrderByDescending(hit => hit.Depth)) yield return hit.Pick;
            yield break;
        }
        bool cached = !_dirty && !_state.Anaglyph;
        for (int i = (cached ? _drawings.Count : _state.Objects.Count) - 1; i >= 0; i--)
        {
            var drawing = cached ? _drawings[i] : null;
            var item = drawing?.Object ?? _state.Objects[i];
            if (item.Image is { } image && (_state.ThreeDimensional || image.Background)) continue;
            var region = drawing?.Value ?? _evaluation.Values.GetValueOrDefault(item.Label);
            if (region is not { Defined: true } || !cached && (i >= ProtocolStep || !IsVisible(item))) continue;
            if (item.Image is { } asset && region.ImageCorners is { } corners)
            {
                if (item.Opacity > 0 && accepts is null && Matrix3x2.Invert(asset.Transform(corners, _projection), out var inverse)
                    && (asset.Crop ?? ImageCrop.Full).Contains(Vector2.Transform(point, inverse)))
                    yield return new(item.Label, region, Inside: true);
                continue;
            }
            if (!GeometryPath.IsAttachableRegion(region) && !(accepts is null && region.Kind == GeometryKind.Region)) continue;
            if (accepts is null && (item.Opacity <= 0 || region.Faces.Count == 0 && region.Kind != GeometryKind.Region)) continue;
            var candidate = new ObjectPick(item.Label, region, Inside: true);
            if (accepts is not null && !accepts(candidate)) continue;
            if (drawing?.Fill is { } fill)
            {
                if (fill.FillContainsPoint(point)) yield return candidate;
                continue;
            }
            foreach (var boundary in region.Paths)
            {
                if (boundary.Length < 3) continue;
                bool inside = false;
                var a = _projection.Project(boundary[^1]);
                foreach (var vertex in boundary)
                {
                    var b = _projection.Project(vertex);
                    if ((a.Y > point.Y) != (b.Y > point.Y)
                        && point.X < a.X + (point.Y - a.Y) * (b.X - a.X) / (b.Y - a.Y))
                        inside = !inside;
                    a = b;
                }
                if (inside)
                {
                    yield return candidate;
                    break;
                }
            }
        }
    }

    private IEnumerable<(ObjectPick Pick, double Depth)> FindSpatialRegions(Vector2 point, Func<ObjectPick, bool> accepts)
    {
        bool cached = !_dirty && !_state.Anaglyph;
        var pixel = new Windows.Foundation.Point(point.X, point.Y);
        for (int index = (cached ? _drawings.Count : _state.Objects.Count) - 1; index >= 0; index--)
        {
            var drawing = cached ? _drawings[index] : null;
            var item = drawing?.Object ?? _state.Objects[index];
            var value = drawing?.Value ?? _evaluation.Values.GetValueOrDefault(item.Label);
            if (value is not { Defined: true } || !cached && (index >= ProtocolStep || !IsVisible(item))
                || accepts is null && item.Opacity <= 0 || value.Faces.Count == 0 && value.Kind != GeometryKind.Circle) continue;
            var pick = new ObjectPick(item.Label, value, Inside: true);
            if (accepts is not null && !accepts(pick)) continue;
            if (drawing?.FillBounds is { } bounds && !bounds.Contains(pixel)) continue;
            if (drawing?.Fill is { } fill && !fill.FillContainsPoint(point)) continue;
            if (TryRegionPosition(point, value, out var position)) yield return (pick, _projection.Depth(position));
        }
    }

    private bool TryRegionPosition(Vector2 point, GeometryValue value, out GeoVector position)
    {
        if (value.Kind == GeometryKind.Circle && _projection.TryUnprojectOnPlane(point, value.Origin, value.Normal, out position))
            return (position - value.Origin).Length <= value.Radius;
        return _projection.TryPickFace(point, value.Faces, out position);
    }

    private void Rebuild(CanvasControl sender)
    {
        string camera = $"{ActualWidth},{ActualHeight},{_state.XMin},{_state.XMax},{_state.YMin},{_state.YMax},{_state.Yaw},{_state.Pitch},{_state.ThreeDimensional},{_state.Perspective},{_state.Oblique},{_state.Anaglyph}";
        bool sameCamera = camera == _cameraSignature;
        _cameraSignature = camera;
        bool stereo = _state.ThreeDimensional && _state.Anaglyph;
        RebuildDrawings(sender, _drawings, stereo ? new GeometryProjection(_state, ActualWidth, ActualHeight, -1) : _projection, sameCamera);
        RebuildDrawings(sender, _rightEye, stereo ? new GeometryProjection(_state, ActualWidth, ActualHeight, 1) : null, sameCamera);
        _dirty = false;
    }

    private readonly List<Drawing> _rightEye = new();

    private void RebuildDrawings(CanvasControl sender, List<Drawing> drawings, GeometryProjection projection, bool sameCamera)
    {
        var previous = drawings.ToDictionary(drawing => drawing.Object.Label);
        drawings.Clear();
        if (_evaluation is null || projection is null)
        {
            foreach (var drawing in previous.Values) { drawing.Lines?.Dispose(); drawing.Fill?.Dispose(); }
            return;
        }
        foreach (var item in VisibleObjects())
        {
            if (!_evaluation.Values.TryGetValue(item.Label, out var value) || !value.Defined) continue;
            if (sameCamera && previous.TryGetValue(item.Label, out var cached) && ReferenceEquals(cached.Value, value))
            {
                drawings.Add(cached with { Object = item }); previous.Remove(item.Label); continue;
            }
            if (value.Paths.Count == 0 && value.Faces.Count == 0 && value.Kind is not (GeometryKind.Line or GeometryKind.Ray))
            {
                var points = value.Points.Select(projection.Project).Where(Valid).ToArray();
                if (points.Length > 0 || value.TextAnchor is not null) drawings.Add(new(item, value, null, null, points, null, null));
                continue;
            }

            using var lineBuilder = new CanvasPathBuilder(sender);
            bool hasLines = false;
            var paths = projection.Paths(value).ToArray();
            foreach (var path in paths)
            {
                lineBuilder.BeginFigure(path[0]);
                foreach (var point in path.Skip(1)) lineBuilder.AddLine(point);
                lineBuilder.EndFigure(CanvasFigureLoop.Open);
                hasLines = true;
            }
            using var fillBuilder = new CanvasPathBuilder(sender);
            fillBuilder.SetFilledRegionDetermination(CanvasFilledRegionDetermination.Winding);
            bool hasFill = false;
            foreach (var face in value.Faces)
            {
                var a = projection.Project(face.A);
                var b = projection.Project(face.B);
                var c = projection.Project(face.C);
                if (!Valid(a) || !Valid(b) || !Valid(c)) continue;
                if ((b.X - a.X) * (c.Y - a.Y) - (b.Y - a.Y) * (c.X - a.X) < 0) (b, c) = (c, b);
                fillBuilder.BeginFigure(a); fillBuilder.AddLine(b); fillBuilder.AddLine(c);
                fillBuilder.EndFigure(CanvasFigureLoop.Closed);
                hasFill = true;
            }
            if (value.Kind == GeometryKind.Region && !hasFill)
            foreach (var path in paths)
            {
                fillBuilder.BeginFigure(path[0]);
                foreach (var point in path.Skip(1)) fillBuilder.AddLine(point);
                fillBuilder.EndFigure(CanvasFigureLoop.Closed);
                hasFill = true;
            }
            var lines = hasLines ? CanvasGeometry.CreatePath(lineBuilder) : null;
            var hitBounds = lines?.ComputeStrokeBounds(20);
            var fill = hasFill ? CanvasGeometry.CreatePath(fillBuilder) : null;
            drawings.Add(new(item, value, lines, fill,
                value.Points.Select(projection.Project).Where(Valid).ToArray(), hitBounds, projection.IsSpatial ? fill?.ComputeBounds() : null));
        }
        foreach (var drawing in previous.Values) { drawing.Lines?.Dispose(); drawing.Fill?.Dispose(); }
    }

    private static bool Valid(Vector2 point) => float.IsFinite(point.X) && float.IsFinite(point.Y)
        && Math.Abs(point.X) < 1e7 && Math.Abs(point.Y) < 1e7;

    private readonly Dictionary<GeometryLineStyle, CanvasStrokeStyle> _lineStyles = new();
    private readonly Dictionary<GeometryPointStyle, CanvasGeometry> _markerShapes = new();

    private void DrawLineStyle(CanvasDrawingSession ds, CanvasGeometry lines, Color color, float width, GeometryLineStyle style)
    {
        if (style == GeometryLineStyle.Solid)
        {
            ds.DrawGeometry(lines, color, width);
            return;
        }
        if (!_lineStyles.TryGetValue(style, out var stroke))
        {
            stroke = new() { CustomDashStyle = GeometryObjectStyle.Dashes(style).ToArray(), DashCap = CanvasCapStyle.Round };
            _lineStyles.Add(style, stroke);
        }
        ds.DrawGeometry(lines, color, width, stroke);
    }

    private void DrawPointStyle(CanvasDrawingSession ds, Drawing drawing, Vector2 point, Color color, float radius, bool outline)
    {
        var style = drawing.Object.PointStyle;
        if (style is GeometryPointStyle.Dot or GeometryPointStyle.PlainDot)
        {
            ds.FillCircle(point, radius, color);
            if (outline && style == GeometryPointStyle.Dot) ds.DrawCircle(point, radius, Microsoft.UI.Colors.White, 1.4f);
        }
        else if (style == GeometryPointStyle.Ring) ds.DrawCircle(point, radius, color, 1.6f);
        else if (GeometryObjectStyle.FilledMarker(style))
        {
            if (!_markerShapes.TryGetValue(style, out var shape))
            {
                shape = CanvasGeometry.CreatePolygon(ds, GeometryObjectStyle.MarkerPaths(style, Vector2.Zero, 1)[0]);
                _markerShapes.Add(style, shape);
            }
            var transform = ds.Transform;
            ds.Transform = Matrix3x2.CreateScale(radius) * Matrix3x2.CreateTranslation(point) * transform;
            try { ds.FillGeometry(shape, color); }
            finally { ds.Transform = transform; }
        }
        else
        {
            foreach (var path in GeometryObjectStyle.MarkerPaths(style, point, radius))
            for (int index = 1; index < path.Length; index++) ds.DrawLine(path[index - 1], path[index], color, 1.6f);
        }
    }

    private void Draw(CanvasControl sender, CanvasDrawEventArgs args)
    {
        if (_disposed || ActualWidth < 2 || ActualHeight < 2) return;
        if (_dirty) Rebuild(sender);
        var ds = args.DrawingSession;
        foreach (var drawing in _drawings)
            if (drawing.Object.Image?.Background == true) DrawImage(drawing);
        DrawGrid(ds);
        if (_state.ThreeDimensional && _state.Anaglyph)
        {
            ds.Blend = CanvasBlend.Min;
            try
            {
                DrawEye(ds, _drawings, Color.FromArgb(255, 255, 0, 0));
                DrawEye(ds, _rightEye, Color.FromArgb(255, 0, _state.AnaglyphBlue ? (byte)0 : (byte)255, 255));
            }
            finally { ds.Blend = CanvasBlend.SourceOver; }
            foreach (var drawing in _drawings)
                DrawLabel(drawing, Microsoft.UI.Colors.Black);
            return;
        }
        foreach (var drawing in _drawings)
        {
            var color = DrawingColor(drawing);
            if (drawing.Object.Image is { Background: false })
            {
                DrawImage(drawing);
                continue;
            }
            if (drawing.Object.Image is not null) continue;
            if (drawing.Fill is not null)
                ds.FillGeometry(drawing.Fill, Color.FromArgb((byte)(255 * Math.Clamp(drawing.Object.Opacity, 0, 1)), color.R, color.G, color.B));
            if (_traces.TryGetValue(drawing.Object.Label, out var trace))
                foreach (var point in trace) ds.FillCircle(_projection.Project(point), 1.5f, color);
            if (drawing.Lines is not null)
            {
                if (drawing.Object.Label == SelectedLabel || _toolHighlights.Contains(drawing.Object.Label))
                    ds.DrawGeometry(drawing.Lines, Color.FromArgb(64, color.R, color.G, color.B), (float)drawing.Object.LineWidth + 7);
                DrawLineStyle(ds, drawing.Lines, color, (float)drawing.Object.LineWidth, drawing.Object.LineStyle);
            }
            if (drawing.Value.Kind is not (GeometryKind.Point or GeometryKind.List)) DrawMarkers(drawing, color);
        }
        foreach (var drawing in _drawings)
        {
            if (drawing.Value.Kind is GeometryKind.Point or GeometryKind.List && drawing.Object.Label != SelectedLabel)
                DrawMarkers(drawing, DrawingColor(drawing));
        }
        foreach (var drawing in _drawings)
        {
            if (drawing.Value.Kind is GeometryKind.Point or GeometryKind.List && drawing.Object.Label == SelectedLabel)
                DrawMarkers(drawing, DrawingColor(drawing));
        }
        foreach (var drawing in _drawings)
            DrawLabel(drawing, DrawingColor(drawing));
        DrawFunctionProbe(ds);
        if (ConstructionToolActive && _previewPointer is { } pointer && ToolPreview is not null)
        {
            try
            {
                var position = PositionAt(pointer);
                if (position.Finite && ToolPreview(position) is { } preview)
                {
                    var ink = Color.FromArgb(152, 34, 105, 222);
                    foreach (var path in _projection.Paths(preview))
                    for (int i = 1; i < path.Length; i++)
                        ds.DrawLine(path[i - 1], path[i], ink, 1.6f);
                }
            }
            catch (InvalidOperationException) { }
        }
        foreach (var marker in _toolMarkers)
        {
            var center = _projection.Project(marker);
            if (!Valid(center)) continue;
            ds.FillCircle(center, 6, Color.FromArgb(255, 34, 105, 222));
            ds.DrawCircle(center, 6, Microsoft.UI.Colors.White, 1.6f);
        }

        void DrawImage(Drawing drawing)
        {
            if (_state.ThreeDimensional || drawing.Value.ImageCorners is not { } corners || drawing.Object.Image is not { } asset
                || !_images.TryGetValue(asset.Data, out var bitmap) || bitmap is null) return;
            var matrix = asset.Transform(corners, _projection);
            var crop = asset.Crop ?? ImageCrop.Full;
            var oldTransform = ds.Transform;
            ds.Transform = matrix * oldTransform;
            try
            {
                var region = new Windows.Foundation.Rect(crop.X, crop.Y, crop.Width, crop.Height);
                var source = new Windows.Foundation.Rect(crop.X * bitmap.Bounds.Width, crop.Y * bitmap.Bounds.Height,
                    crop.Width * bitmap.Bounds.Width, crop.Height * bitmap.Bounds.Height);
                ds.DrawImage(bitmap, region, source, (float)drawing.Object.Opacity);
            }
            finally { ds.Transform = oldTransform; }
            if (drawing.Object.Label == SelectedLabel && !asset.Background)
            {
                var start = Vector2.Transform(new((float)crop.X, (float)crop.Y), matrix);
                var upper = Vector2.Transform(new((float)(crop.X + crop.Width), (float)crop.Y), matrix);
                var right = Vector2.Transform(new((float)(crop.X + crop.Width), (float)(crop.Y + crop.Height)), matrix);
                var bottom = Vector2.Transform(new((float)crop.X, (float)(crop.Y + crop.Height)), matrix);
                var color = DrawingColor(drawing);
                ds.DrawLine(start, upper, color, 2);
                ds.DrawLine(upper, right, color, 2);
                ds.DrawLine(right, bottom, color, 2);
                ds.DrawLine(bottom, start, color, 2);
            }
        }

        void DrawMarkers(Drawing drawing, Color color)
        {
            float radius = GeometryObjectStyle.Radius(drawing.Object);
            foreach (var point in drawing.Points)
            {
                if (drawing.Object.Label == SelectedLabel || _toolHighlights.Contains(drawing.Object.Label))
                    ds.FillCircle(point, radius + 6.2f, Color.FromArgb(56, color.R, color.G, color.B));
                DrawPointStyle(ds, drawing, point, color, radius, outline: true);
            }
        }

        void DrawLabel(Drawing drawing, Color color)
        {
            if (_typography.GetText(drawing.Object, drawing.Value, _projection) is { } label && Valid(label.Position))
                ds.DrawText(label.Text, label.Position, color, drawing.Value.TextAnchor is null ? _labelFont : _textFont);
        }
    }

    private static Color DrawingColor(Drawing drawing)
    {
        uint color = drawing.Object.Color;
        return Color.FromArgb(255, (byte)(color >> 16), (byte)(color >> 8), (byte)color);
    }

    private void DrawEye(CanvasDrawingSession ds, List<Drawing> drawings, Color color)
    {
        foreach (var drawing in drawings)
        {
            if (drawing.Object.Image is not null) continue;
            if (drawing.Fill is not null)
            {
                double opacity = drawing.Object.Opacity;
                byte tint = (byte)Math.Round(255 * (1 - opacity));
                ds.FillGeometry(drawing.Fill, Color.FromArgb(255, color.R == 0 ? tint : color.R,
                    color.G == 0 ? tint : color.G, color.B == 0 ? tint : color.B));
            }
            if (drawing.Lines is not null)
                DrawLineStyle(ds, drawing.Lines, color, (float)drawing.Object.LineWidth + (drawing.Object.Label == SelectedLabel ? 2 : 0),
                    drawing.Object.LineStyle);
            foreach (var point in drawing.Points)
                DrawPointStyle(ds, drawing, point, color, GeometryObjectStyle.Radius(drawing.Object)
                    + (drawing.Object.Label == SelectedLabel ? 2 : 0), outline: false);
        }
    }

    internal GeoVector CapturePoint(GeoVector position)
    {
        if (_projection is null || !position.Finite || _state.PointCapture == GeometryPointCapture.Off
            || _state.PointCapture == GeometryPointCapture.Automatic && !_state.Axes && !_state.Grid) return position;
        double step = _state.ThreeDimensional
            ? ConstructionTypography.TickStep((_state.XMax - _state.XMin) / 2)
            : PlanarGridStep() / (_state.PolarGrid ? 1 : 5);
        double Snap(double value) => Math.Round(value / step) * step;
        GeoVector candidate;
        if (!_state.ThreeDimensional && _state.PolarGrid)
        {
            double radius = Snap(position.Length);
            double angularStep = Math.Tau / 24;
            double angle = Math.Round(Math.Atan2(position.Y, position.X) / angularStep) * angularStep;
            candidate = new(radius * Math.Cos(angle), radius * Math.Sin(angle), position.Z);
        }
        else if (!_state.ThreeDimensional) candidate = new(Snap(position.X), Snap(position.Y), position.Z);
        else candidate = _state.WorkPlane switch
        {
            GeometryWorkPlane.XZ => new(Snap(position.X), position.Y, Snap(position.Z)),
            GeometryWorkPlane.YZ => new(position.X, Snap(position.Y), Snap(position.Z)),
            _ => new(Snap(position.X), Snap(position.Y), position.Z),
        };
        if (!candidate.Finite) return position;
        if (_state.PointCapture == GeometryPointCapture.FixedToGrid) return candidate;
        float threshold = (float)Math.Min(9, step * _projection.Scale * .22);
        return Vector2.DistanceSquared(_projection.Project(candidate), _projection.Project(position)) <= threshold * threshold
            ? candidate : position;
    }

    private double PlanarGridStep() => ConstructionTypography.TickStep(
        Math.Max(_state.XMax - _state.XMin, _state.YMax - _state.YMin));

    private static IEnumerable<double> GridValues(double minimum, double maximum, double step)
    {
        if (!(step > 0) || !double.IsFinite(minimum + maximum + step)) yield break;
        double firstIndex = Math.Ceiling(minimum / step);
        for (int index = 0; index < 256; index++)
        {
            double value = (firstIndex + index) * step;
            if (value > maximum || !double.IsFinite(value)) yield break;
            yield return value;
        }
    }

    private void DrawGrid(CanvasDrawingSession ds)
    {
        if (_projection is null) return;
        var majorGrid = Color.FromArgb(255, 224, 229, 237);
        var minorGrid = Color.FromArgb(255, 241, 244, 249);
        var axisColor = Color.FromArgb(255, 71, 85, 105);
        var labelColor = Color.FromArgb(255, 100, 116, 139);
        float w = (float)ActualWidth;
        float h = (float)ActualHeight;

        if (_state.ThreeDimensional)
        {
            var u = WorkPlaneNormal.X == 0 ? new GeoVector(1, 0, 0) : new GeoVector(0, 1, 0);
            var v = WorkPlaneNormal.X == 0 && WorkPlaneNormal.Y == 0 ? new GeoVector(0, 1, 0) : new GeoVector(0, 0, 1);
            var offset = WorkPlaneNormal * _state.WorkPlaneOffset;
            double spacing = ConstructionTypography.TickStep((_state.XMax - _state.XMin) / 2);
            double extent = 10 * spacing;
            if (_state.Grid)
            for (int i = -10; i <= 10; i++)
            {
                var c = i % 5 == 0 ? majorGrid : minorGrid;
                var first = offset + u * (i * spacing);
                var second = offset + v * (i * spacing);
                ds.DrawLine(_projection.Project(first - v * extent), _projection.Project(first + v * extent), c);
                ds.DrawLine(_projection.Project(second - u * extent), _projection.Project(second + u * extent), c);
            }
            if (_state.Axes)
            {
                var origin = _projection.Project(default);
                DrawAxis(new(1, 0, 0), "X", Microsoft.UI.Colors.IndianRed);
                DrawAxis(new(0, 1, 0), "Y", Microsoft.UI.Colors.SeaGreen);
                DrawAxis(new(0, 0, 1), "Z", Microsoft.UI.Colors.RoyalBlue);
                void DrawAxis(GeoVector direction, string name, Color color)
                {
                    var end = _projection.Project(direction * (8 * spacing));
                    ds.DrawLine(origin, end, color, 1.8f);
                    ds.DrawText(name, end + new Vector2(4, -_typography.AxisSize), color, _font);
                }
            }
            return;
        }

        var topLeft = _projection.Unproject(Vector2.Zero);
        var bottomRight = _projection.Unproject(new(w, h));
        double step = PlanarGridStep();
        var origin2D = _projection.Project(default);

        if (_state.PolarGrid && _state.Grid)
        {
            float scale = (float)_projection.Scale;
            var nearest = new GeoVector(Math.Clamp(0, topLeft.X, bottomRight.X), Math.Clamp(0, bottomRight.Y, topLeft.Y));
            double limit = new GeoVector(Math.Max(Math.Abs(topLeft.X), Math.Abs(bottomRight.X)),
                Math.Max(Math.Abs(topLeft.Y), Math.Abs(bottomRight.Y))).Length;
            foreach (double radius in GridValues(Math.Max(step, nearest.Length), limit, step))
                ds.DrawCircle(origin2D, (float)(radius * scale), majorGrid);
            for (int i = 0; i < 24; i++)
            { double angle = i * Math.Tau / 24; ds.DrawLine(origin2D, _projection.Project(new(limit * Math.Cos(angle), limit * Math.Sin(angle))), i % 2 == 0 ? majorGrid : minorGrid); }
        }
        else if (_state.Grid)
        {
            // Minor gridlines (5 subdivisions, GeoGebra-style)
            double minorStep = step / 5.0;
            foreach (double x in GridValues(topLeft.X, bottomRight.X, minorStep))
            {
                float px = _projection.Project(new(x, 0)).X;
                ds.DrawLine(px, 0, px, h, minorGrid, 0.8f);
            }
            foreach (double y in GridValues(bottomRight.Y, topLeft.Y, minorStep))
            {
                float py = _projection.Project(new(0, y)).Y;
                ds.DrawLine(0, py, w, py, minorGrid, 0.8f);
            }
            // Major gridlines
            foreach (double x in GridValues(topLeft.X, bottomRight.X, step))
            {
                float px = _projection.Project(new(x, 0)).X;
                ds.DrawLine(px, 0, px, h, majorGrid, 1.0f);
            }
            foreach (double y in GridValues(bottomRight.Y, topLeft.Y, step))
            {
                float py = _projection.Project(new(0, y)).Y;
                ds.DrawLine(0, py, w, py, majorGrid, 1.0f);
            }
        }

        if (_state.Axes)
        {
            // Axes lines
            if (origin2D.X >= 0 && origin2D.X <= w)
            {
                ds.DrawLine(origin2D.X, 6, origin2D.X, h, axisColor, 1.5f);
                // Y-axis arrowhead
                ds.DrawLine(origin2D.X, 4, origin2D.X - 5, 13, axisColor, 1.5f);
                ds.DrawLine(origin2D.X, 4, origin2D.X + 5, 13, axisColor, 1.5f);
            }
            if (origin2D.Y >= 0 && origin2D.Y <= h)
            {
                ds.DrawLine(0, origin2D.Y, w - 6, origin2D.Y, axisColor, 1.5f);
                // X-axis arrowhead
                ds.DrawLine(w - 4, origin2D.Y, w - 13, origin2D.Y - 5, axisColor, 1.5f);
                ds.DrawLine(w - 4, origin2D.Y, w - 13, origin2D.Y + 5, axisColor, 1.5f);
            }

            foreach (var label in _typography.AxisLabels(_state, _projection, w, h))
            {
                if (label.Tick is { } tick)
                {
                    var half = label.Horizontal ? new Vector2(0, 3) : new Vector2(3, 0);
                    ds.DrawLine(tick - half, tick + half, axisColor, 1.2f);
                }
                ds.DrawText(label.Text, label.Position, labelColor, _font);
            }
        }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        CompositionTarget.Rendering -= FlushPointMoveOnFrame;
        _pointMoveQueued = false;
        foreach (var drawing in _drawings.Concat(_rightEye)) { drawing.Lines?.Dispose(); drawing.Fill?.Dispose(); }
        foreach (var image in _images.Values) image?.Dispose();
        foreach (var stroke in _lineStyles.Values) stroke.Dispose();
        foreach (var shape in _markerShapes.Values) shape.Dispose();
        _images.Clear();
        _rightEye.Clear();
        _drawings.Clear(); _traces.Clear(); _controls.Clear(); _controlHosts.Clear(); _controlGrips.Clear(); _font.Dispose(); _labelFont.Dispose(); _textFont.Dispose();
        _canvas.Draw -= Draw; _canvas.RemoveFromVisualTree(); Content = null;
    }
}
