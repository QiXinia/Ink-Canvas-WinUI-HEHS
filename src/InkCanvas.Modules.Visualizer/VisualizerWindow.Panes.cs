using System.Numerics;
using InkCanvas.Controls.Controls;
using InkCanvas.Core.Input;
using InkCanvas.Core.Ink;
using InkCanvas.Core.Localization;
using InkCanvas.Ink;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using Microsoft.UI.Xaml.Input;
using Windows.Storage;

namespace InkCanvas.Modules.Visualizer;

internal sealed partial class VisualizerWindow
{
    private sealed class FrameItem : IDisposable
    {
        public FrameItem(VisualizerWindow owner, string name)
        {
            Name = name;
            Ink = new InkController();
            owner._host.ConfigureController(Ink);
            Ink.ConfigureGestures(zoom: true, translate: true, rotate: false);
            Ink.PanZoomEnabled = Ink.TouchGesturesEnabled = true;
            Ink.MultiTouchEnabled = Ink.GesturesTargetSelection = Ink.RecognizeShapes = Ink.ReconnectTouchEnabled = false;
            Ink.PalmMode = PalmTouchMode.Off;
            Ink.EraserMode = InkEraserMode.Area;
            Ink.ConfigurePenColors(InkColor.Red, new InkColor(255, 255, 212, 45));
            Ink.Tool = InkTool.Pan;
        }

        public string Name { get; }
        public Guid Id { get; set; } = Guid.NewGuid();
        public InkController Ink { get; }
        public StorageFile OriginalFile { get; set; }
        public ScanImage Original { get; set; }
        public ScanImage Corrected { get; set; }
        public ScanImage Rendered { get; set; }
        public ScanProjection? Projection { get; set; }
        public Vector2[] Corners { get; set; }
        public ScanLook Look { get; set; }
        public Vector2 LiveSize { get; set; }
        public Vector2 Size => Rendered is null ? LiveSize : new(Rendered.Width, Rendered.Height);
        public SoftwareBitmapSource Bitmap { get; set; }
        public SoftwareBitmapSource Thumbnail { get; set; }
        public int Turns { get; set; }
        public bool FlipX { get; set; }
        public bool FlipY { get; set; }
        public float Fit { get; set; }
        public Vector2 Viewport { get; set; }
        public Vector2 ViewSize { get; set; }
        public float Zoom => Fit > 0 ? MathF.Sqrt(MathF.Abs(Ink.ViewTransform.GetDeterminant())) / Fit : 1;

        public Matrix3x2 Orientation
        {
            get
            {
                var rotate = Turns switch
                {
                    1 => new Matrix3x2(0, 1, -1, 0, 0, 0),
                    2 => Matrix3x2.CreateScale(-1),
                    3 => new Matrix3x2(0, -1, 1, 0, 0, 0),
                    _ => Matrix3x2.Identity
                };
                return rotate * Matrix3x2.CreateScale(FlipX ? -1 : 1, FlipY ? -1 : 1);
            }
        }

        public Vector2 OrientedSize(Vector2 size) => Turns % 2 == 0 ? size : new(size.Y, size.X);
        public void Dispose() => Ink.Dispose();
    }

    private sealed class Pane : IDisposable
    {
        private readonly VisualizerWindow _owner;
        private readonly Image _image = new() { Stretch = Stretch.Fill, Visibility = Visibility.Collapsed };
        private readonly Canvas _media = new() { IsHitTestVisible = false };
        private readonly MatrixTransform _transform = new();
        private readonly InkSurface _ink = new() { CacheZoomLevels = true, Background = Brush(0, 0, 0, 0) };
        private readonly RectangleGeometry _clip = new();
        private readonly Border _outline = new() { IsHitTestVisible = false };
        private readonly TextBlock _tag = new() { FontSize = 13, Foreground = Brush(234, 241, 250) };
        private readonly Border _tagPanel;
        private readonly Button _empty;
        public Pane(VisualizerWindow owner, int index)
        {
            _owner = owner;
            Index = index;
            Root.Clip = _clip;
            AutomationProperties.SetName(_ink, Loc.T("modules.other.visualizer.panes.annotationArea"));
            _media.RenderTransform = _transform;
            _media.Children.Add(_image);
            Root.Children.Add(_media);
            Root.Children.Add(_ink);
            Root.Children.Add(_outline);
            _tagPanel = Capsule(_tag, new Thickness(10, 5, 10, 5), 8);
            _tagPanel.Margin = new Thickness(10, 48, 10, 0);
            _tagPanel.HorizontalAlignment = HorizontalAlignment.Left;
            _tagPanel.VerticalAlignment = VerticalAlignment.Top;
            _tagPanel.IsHitTestVisible = false;
            Root.Children.Add(_tagPanel);
            _empty = owner.MakeTextButton(Loc.T("modules.other.visualizer.panes.chooseMedia", index + 1), () =>
                owner.Change(() => { owner.SelectPane(index); owner.SetGallery(true); }));
            _empty.HorizontalAlignment = HorizontalAlignment.Center;
            _empty.VerticalAlignment = VerticalAlignment.Center;
            Root.Children.Add(_empty);
            Root.SizeChanged += (_, args) =>
            {
                _clip.Rect = new(0, 0, args.NewSize.Width, args.NewSize.Height);
                Fit();
            };
            _ink.InputStarting += _ => owner.SelectPane(Index);
            _ink.InputBegan += () =>
            {
                owner.SelectPane(Index);
                if (ReferenceEquals(owner.Controller, Item?.Ink)) owner.InputBegan?.Invoke();
            };
            _ink.InputStarted += _ => Contact = true;
            _ink.InputEnded += () => Contact = false;
            _ink.PointerWheelChanged += Wheel;
            _ink.InterceptPointerPressed = _ => owner._busy || owner._correction is not null
                || owner._panes.Any(pane => pane != this && pane.Contact);
        }

        public int Index { get; }
        public Grid Root { get; } = new() { Background = Brush(18, 18, 18) };
        public FrameItem Item { get; set; }
        public FrameItem Attached { get; private set; }
        public bool Contact { get; private set; }

        public void Detach()
        {
            if (Attached is not null)
            {
                Attached.Ink.ViewChanged -= ViewChanged;
                Attached.Ink.StopViewportMotion();
            }
            _ink.Controller = null;
            _media.Children.Remove(_owner._preview);
            _image.Source = null;
            Attached = null;
            Contact = false;
        }

        public void Present()
        {
            if (Item != Attached)
            {
                Attached = Item;
                _ink.Controller = Item?.Ink;
                if (Item is not null)
                {
                    Item.Ink.ViewChanged += ViewChanged;
                }
            }
            bool live = ReferenceEquals(Item, _owner._live);
            bool video = live && _owner._frozen is null;
            if (video && !_media.Children.Contains(_owner._preview)) _media.Children.Add(_owner._preview);
            if (!video) _media.Children.Remove(_owner._preview);
            _image.Source = video ? null : Item?.Bitmap;
            _image.Visibility = _image.Source is null ? Visibility.Collapsed : Visibility.Visible;
            _ink.IsHitTestVisible = Item?.Size.X > 0;
            _tagPanel.Visibility = _owner._count > 1 && Item is not null ? Visibility.Visible : Visibility.Collapsed;
            _tag.Text = live && _owner._frozen is not null ? Loc.T("modules.other.visualizer.panes.frozen") : Item?.Name;
            _empty.Visibility = Item is null && _owner._count > 1 ? Visibility.Visible : Visibility.Collapsed;
            bool frozen = live && _owner._frozen is not null;
            bool selected = _owner._count > 1 && Index == _owner._selected;
            _outline.BorderBrush = frozen ? Brush(255, 181, 91) : selected ? Brush(102, 184, 255) : Brush(58, 65, 74);
            _outline.BorderThickness = new Thickness(frozen || selected ? 2 : _owner._count > 1 ? 1 : 0);
            Fit();
        }

        public void Fit(bool reset = false)
        {
            var item = Attached;
            if (item is null || item.Size.X <= 0 || item.Size.Y <= 0) return;
            var viewport = new Vector2((float)Root.ActualWidth, (float)Root.ActualHeight);
            if (viewport.X <= 0 || viewport.Y <= 0) return;
            var size = item.Size;
            _image.Width = size.X;
            _image.Height = size.Y;
            if (_media.Children.Contains(_owner._preview))
            {
                _owner._preview.Width = size.X;
                _owner._preview.Height = size.Y;
            }
            bool sizeChanged = size != item.ViewSize;
            if (!reset && !sizeChanged && viewport == item.Viewport && item.Fit > 0)
            {
                ViewChanged(item.Ink.ViewTransform);
                return;
            }
            item.Ink.CommitViewportFrame();
            var center = size / 2;
            float zoom = 1;
            if (!reset && !sizeChanged && item.Fit > 0 && Matrix3x2.Invert(item.Ink.ViewTransform, out var inverse))
            {
                center = Vector2.Transform(item.Viewport / 2, inverse);
                zoom = Math.Clamp(item.Zoom, .5f, 8);
            }
            item.Viewport = viewport;
            item.ViewSize = size;
            var oriented = item.OrientedSize(size);
            float fit = item.Fit = Math.Min(viewport.X / oriented.X, viewport.Y / oriented.Y);
            item.Ink.ConfigureViewScaleLimits(fit * .5f, fit * 8);
            item.Ink.EraserRadius = 18 / fit;
            item.Ink.ConfigurePenWidths(3.5f / fit, 15 / fit);
            var matrix = item.Orientation * Matrix3x2.CreateScale(fit * zoom);
            matrix.Translation = viewport / 2 - Vector2.Transform(center, matrix);
            item.Ink.ViewTransform = matrix;
            _ink.InvalidateDrawing();
        }

        public void Zoom(float factor, Vector2? point = null)
        {
            var item = Attached;
            if (item is null || item.Fit <= 0) return;
            item.Ink.CommitViewportFrame();
            float zoom = item.Zoom;
            factor = Math.Clamp(zoom * factor, .5f, 8) / zoom;
            item.Ink.ViewTransform *= Matrix3x2.CreateScale(factor, point ?? item.Viewport / 2);
            _ink.InvalidateDrawing();
        }

        private void Wheel(object sender, PointerRoutedEventArgs args)
        {
            if (_owner._busy || _owner.Interacting || _owner._correction is not null || Attached is null) return;
            var point = args.GetCurrentPoint(_ink);
            if (point.Properties.MouseWheelDelta == 0) return;
            _owner.SelectPane(Index);
            Zoom(MathF.Pow(1.15f, point.Properties.MouseWheelDelta / 120f),
                new((float)point.Position.X, (float)point.Position.Y));
            args.Handled = true;
        }

        private void ViewChanged(Matrix3x2 transform)
        {
            _transform.Matrix = new Matrix(transform.M11, transform.M12, transform.M21, transform.M22, transform.M31, transform.M32);
            if (_owner._correction is not null) _owner.RefreshCorrectionCorners();
        }

        public void Dispose()
        {
            Detach();
            _ink.Dispose();
        }
    }
}

