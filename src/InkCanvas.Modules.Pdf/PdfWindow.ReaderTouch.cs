using System.Numerics;
using System.Runtime.InteropServices;
using InkCanvas.Ink;
using Microsoft.UI.Composition.Interactions;
using Microsoft.UI.Xaml.Hosting;

namespace InkCanvas.Modules.Pdf;

public sealed partial class PdfWindow
{
    private InteractionTracker _readerTracker;
    private VisualInteractionSource _readerSource;
    private bool _readerTouchActive, _readerPictureMoving;
    internal bool UsesNativeReaderTouch => _readerTouchActive;

    private bool CanUseReaderTouch => !_closed && _viewHasLayout && !_organizerOpen && _idleResources.IsActive
        && !IsRegionSelecting && _spacingTool == SpacingTool.None && Controller.Tool == InkTool.Pan
        && (!Controller.TouchGesturesEnabled || Gestures.IsEnableTwoFingerTranslate)
        && !Controller.HasActiveInteraction && Controller.Playback is null;

    private void PrepareReaderTouch()
    {
        if (_readerTracker is not null || !CanUseReaderTouch) return;
        var visual = ElementCompositionPreview.GetElementVisual(_viewport);
        var compositor = visual.Compositor;
        var view = DocumentView;
        float scale = view.M11;
        bool zoom = Controller.TouchGesturesEnabled && Gestures.IsEnableTwoFingerZoom;

        var tracker = _readerTracker = InteractionTracker.CreateWithOwner(compositor, new ReaderTouchOwner(this));
        tracker.MinScale = zoom ? .02f : scale;
        tracker.MaxScale = zoom ? 8 : scale;
        var bounds = ScrollBounds;
        tracker.MinPosition = new(-bounds.Maximum, 0);
        tracker.MaxPosition = new(-bounds.Minimum, 0);
        tracker.TryUpdateScale(scale, Vector3.Zero);
        tracker.TryUpdatePosition(new(-bounds.Clamp(view.Translation), 0));

        if (zoom)
        {
            // Keep gutters in viewport DIPs while the pinch scales the document.
            const string horizontal = "document.X * this.Target.Scale";
            const string vertical = "document.Y * this.Target.Scale + bottom";
            using var minimum = compositor.CreateExpressionAnimation(
                $"Vector3(Min(-16, ({horizontal} - viewport.X) / 2), Min(-16, ({vertical} - viewport.Y) / 2), 0)");
            using var maximum = compositor.CreateExpressionAnimation(
                $"Vector3({horizontal} + 32 <= viewport.X ? ({horizontal} - viewport.X) / 2 : {horizontal} + 16 - viewport.X, "
                + $"{vertical} + 32 <= viewport.Y ? ({vertical} - viewport.Y) / 2 : {vertical} + 16 - viewport.Y, 0)");
            foreach (var animation in new[] { minimum, maximum })
            {
                animation.SetVector2Parameter("document", new(_layout.Width, _layout.Height));
                animation.SetVector2Parameter("viewport", ViewportSize);
                animation.SetScalarParameter("bottom", DocumentBottomPadding);
            }
            tracker.StartAnimation("MinPosition", minimum);
            tracker.StartAnimation("MaxPosition", maximum);
        }

        _readerSource = VisualInteractionSource.Create(visual);
        _readerSource.PositionXSourceMode = _readerSource.PositionYSourceMode = InteractionSourceMode.EnabledWithInertia;
        _readerSource.ScaleSourceMode = zoom ? InteractionSourceMode.EnabledWithoutInertia : InteractionSourceMode.Disabled;
        tracker.InteractionSources.Add(_readerSource);
    }

    private bool RedirectReaderTouch(Microsoft.UI.Input.PointerPoint contact)
    {
        if (!CanUseReaderTouch || _readerTracker is null) return false;
        try
        {
            _readerSource.TryRedirectForManipulation(contact);
            return true;
        }
        catch (COMException ex) when (ex.HResult == unchecked((int)0x80070005))
        {
            // A canceled or no longer active contact cannot be redirected.
            if (_readerTouchActive) return true;
            StopReaderTouch();
            return false;
        }
    }

    private void ReaderTouchChanged(InteractionTracker tracker, Vector3 position, float scale)
    {
        if (tracker != _readerTracker || !_readerTouchActive) return;
        // Native overpan and overzoom affect the displayed picture only.
        scale = Math.Clamp(scale, .02f, 8);
        var bounds = GetScrollBounds(scale);
        var document = Matrix3x2.CreateScale(scale) * Matrix3x2.CreateTranslation(bounds.Clamp(new(-position.X, -position.Y)));
        var view = _layout.PageView(_pageIndex, document);
        if (view == Controller.ViewTransform) return;
        Controller.ViewTransform = view;
        Controller.NotifyElementsChanged();
    }

    private void StartReaderPictureMotion()
    {
        if (_readerPictureMoving) return;
        var compositor = _pictureRoot.Compositor;
        const string ratio = "tracker.Scale / snapshot.Zoom";
        using var scale = compositor.CreateExpressionAnimation($"Vector3({ratio}, {ratio}, 1)");
        using var offset = compositor.CreateExpressionAnimation(
            $"Vector3(-tracker.Position.X - snapshot.Origin.X * ({ratio}), -tracker.Position.Y - snapshot.Origin.Y * ({ratio}), 0)");
        scale.SetReferenceParameter("tracker", _readerTracker);
        scale.SetReferenceParameter("snapshot", _pictureRoot.Properties);
        offset.SetReferenceParameter("tracker", _readerTracker);
        offset.SetReferenceParameter("snapshot", _pictureRoot.Properties);
        _pictureRoot.TransformMatrix = Matrix4x4.Identity;
        _pictureRoot.StartAnimation("Scale", scale);
        _pictureRoot.StartAnimation("Offset", offset);
        _readerPictureMoving = true;
    }

    private void StopReaderTouch()
    {
        if (_readerTracker is not { } tracker) return;
        _readerTracker = null;
        if (_readerPictureMoving)
        {
            _pictureRoot.StopAnimation("Scale");
            _pictureRoot.StopAnimation("Offset");
            _pictureRoot.Scale = Vector3.One;
            _pictureRoot.Offset = Vector3.Zero;
            _readerPictureMoving = false;
        }
        tracker.InteractionSources.Remove(_readerSource);
        _readerSource.Dispose();
        _readerSource = null;
        tracker.Dispose();
        if (_readerTouchActive)
        {
            _readerTouchActive = false;
            EndNavigationPicture();
        }
        QueueViewportUpdate();
    }

    private sealed class ReaderTouchOwner(PdfWindow window) : IInteractionTrackerOwner
    {
        private readonly Microsoft.UI.Dispatching.DispatcherQueue _dispatcher = window.DispatcherQueue;

        public void InteractingStateEntered(InteractionTracker sender, InteractionTrackerInteractingStateEnteredArgs args)
            => Dispatch(() =>
            {
                if (sender != window._readerTracker) return;
                window._readerTouchActive = true;
                window.QueueViewportUpdate();
            });

        public void ValuesChanged(InteractionTracker sender, InteractionTrackerValuesChangedArgs args)
        {
            var position = args.Position;
            float scale = args.Scale;
            Dispatch(() => window.ReaderTouchChanged(sender, position, scale));
        }

        public void IdleStateEntered(InteractionTracker sender, InteractionTrackerIdleStateEnteredArgs args)
        {
            if (args.RequestId != 0) return;
            Dispatch(() =>
            {
                if (sender != window._readerTracker || !window._readerTouchActive) return;
                window.StopReaderTouch();
                window.UpdateActivePage();
            });
        }

        public void InertiaStateEntered(InteractionTracker sender, InteractionTrackerInertiaStateEnteredArgs args) { }
        public void CustomAnimationStateEntered(InteractionTracker sender, InteractionTrackerCustomAnimationStateEnteredArgs args) { }
        public void RequestIgnored(InteractionTracker sender, InteractionTrackerRequestIgnoredArgs args) { }

        private void Dispatch(Action callback)
        {
            if (window._closed) return;
            if (_dispatcher.HasThreadAccess) callback();
            else _dispatcher.TryEnqueue(() => callback());
        }
    }
}
