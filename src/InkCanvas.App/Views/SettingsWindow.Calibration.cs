using InkCanvas.App.Services;
using InkCanvas.Core.Input;
using InkCanvas.Core.Localization;
using InkCanvas.Platform.System;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Shapes;
using InkCanvas.Platform.Windows;
using InkCanvas.Controls.Theming;

namespace InkCanvas.App.Views;

public sealed partial class SettingsWindow
{
    private async Task CalibrateTouchAsync()
    {
        bool nibMode = S.Startup.IsEnableNibMode, quadIr = S.Advanced.IsQuadIR;
        var screen = ScreenService.FromWindow(WindowChrome.GetHwnd(this));
        var display = screen.TouchCalibrationDisplay;
        var physical = ScreenService.PhysicalCentimetersPerDip(screen);
        if (string.IsNullOrEmpty(display.Device)) return;

        const int count = TouchCalibration.SamplesPerContactType;
        string instruction = nibMode ? Loc.T("dialogs.calibration.nibInstruction", count) : Loc.T("dialogs.calibration.fingerInstruction", count);
        var message = new TextBlock { Text = instruction, TextWrapping = TextWrapping.Wrap };
        var readout = new TextBlock { Text = Loc.T("dialogs.calibration.waiting"), TextWrapping = TextWrapping.Wrap, MinHeight = 42 };
        var contactDisplay = new Canvas { IsHitTestVisible = false };
        var outlines = new Dictionary<uint, (Rectangle Box, string Description)>();
        var writingStroke = new SolidColorBrush(Microsoft.UI.Colors.DodgerBlue);
        var palmStroke = new SolidColorBrush(Microsoft.UI.Colors.OrangeRed);
        var invalidStroke = new SolidColorBrush(Microsoft.UI.Colors.Gray);
        var dashed = new DoubleCollection { 3, 2 };
        var fingers = new List<double>(count);
        var palms = new List<double>(count);
        var contacts = new HashSet<uint>();
        double peak = 0, threshold = 0;
        bool valid = false;
        var target = new Border
        {
            Height = 180, MinWidth = 280, CornerRadius = new CornerRadius(8),
            Background = new SolidColorBrush(Windows.UI.Color.FromArgb(40, 0, 103, 192)),
            Child = new Grid
            {
                Children =
                {
                    new TextBlock
                    {
                        Text = Loc.T("dialogs.calibration.area"), HorizontalAlignment = HorizontalAlignment.Center,
                        VerticalAlignment = VerticalAlignment.Center
                    },
                    contactDisplay
                }
            }
        };
        bool Matches(TouchCalibration profile) => profile?.Matches(display, nibMode, quadIr) == true;
        var existing = S.Advanced.TouchCalibrations ?? [];
        var dialog = new ContentDialog
        {
            Title = Loc.T("dialogs.calibration.title"), PrimaryButtonText = Loc.T("dialogs.calibration.apply"), CloseButtonText = Loc.T("dialogs.calibration.cancel"),
            SecondaryButtonText = existing.Any(Matches) ? Loc.T("dialogs.calibration.restore") : "",
            IsPrimaryButtonEnabled = false, XamlRoot = ((FrameworkElement)Content).XamlRoot,
            Content = new StackPanel { Spacing = 12, Children = { message, target, readout } }
        };

        bool refreshQueued = false;
        void RefreshReadout()
        {
            if (refreshQueued) return;
            refreshQueued = DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, () =>
            {
                refreshQueued = false;
                readout.Text = outlines.Count == 0 ? Loc.T("dialogs.calibration.waiting") : string.Join("\n", outlines.Values.Take(4).Select(item => item.Description));
            });
        }

        void ShowContact(PointerRoutedEventArgs args)
        {
            uint id = args.Pointer.PointerId;
            if (!outlines.TryGetValue(id, out var item))
            {
                if (outlines.Count >= 12) return;
                item.Box = new Rectangle { StrokeThickness = 2 };
                contactDisplay.Children.Add(item.Box);
            }
            var point = args.GetCurrentPoint(target);
            var rect = point.Properties.ContactRect;
            bool measured = TouchCalibration.TryMeasure(rect.Width, rect.Height, quadIr, out _);
            var sample = new OverlayPointer(id, (float)point.Position.X, (float)point.Position.Y, .5f,
                (float)rect.Width, (float)rect.Height, OverlayPointerKind.Touch, (uint)(point.Timestamp / 1000)) { TouchDisplay = display };
            var intent = measured ? _services.OverlayInk.Palm.ClassifyPalm(sample).Intent : TouchIntent.Ignore;
            bool erases = intent is TouchIntent.EraseByPoint or TouchIntent.EraseByStroke;
            var mode = _services.OverlayInk.PalmMode;
            item.Box.Width = measured ? Math.Clamp(rect.Width, 4, 180) : 8;
            item.Box.Height = measured ? Math.Clamp(rect.Height, 4, 180) : 8;
            Canvas.SetLeft(item.Box, point.Position.X - item.Box.Width / 2);
            Canvas.SetTop(item.Box, point.Position.Y - item.Box.Height / 2);
            item.Box.Stroke = !measured ? invalidStroke : erases ? palmStroke : writingStroke;
            item.Box.StrokeDashArray = erases && mode is not (PalmTouchMode.Reject or PalmTouchMode.Off) ? null : dashed;
            string state = !measured ? Loc.T("dialogs.calibration.state.invalid") : intent switch
            {
                _ when mode == PalmTouchMode.Off => Loc.T("dialogs.calibration.state.palmOff"),
                TouchIntent.EraseByPoint or TouchIntent.EraseByStroke when mode == PalmTouchMode.Reject => Loc.T("dialogs.calibration.state.filtered"),
                TouchIntent.EraseByPoint => Loc.T("dialogs.calibration.state.areaErase"),
                TouchIntent.EraseByStroke => Loc.T("dialogs.calibration.state.strokeErase"),
                TouchIntent.GestureOnly => Loc.T("dialogs.calibration.state.gesture"),
                TouchIntent.Ignore => Loc.T("dialogs.calibration.state.ignored"),
                _ => Loc.T("dialogs.calibration.state.writing")
            };
            string area = physical is { } size ? Loc.T("dialogs.calibration.areaSuffix", (rect.Width * rect.Height * size.Width * size.Height).ToString("0.00")) : "";
            item.Description = measured
                ? Loc.T("dialogs.calibration.contactMeasured", id, rect.Width.ToString("0.0"), rect.Height.ToString("0.0"),
                    (rect.Width * rect.Height).ToString("0"), area,
                    (Math.Max(rect.Width, rect.Height) / Math.Min(rect.Width, rect.Height)).ToString("0.00"), state)
                : Loc.T("dialogs.calibration.contact", id, state);
            outlines[id] = item;
            RefreshReadout();
        }

        void CaptureSize(PointerRoutedEventArgs args)
        {
            var rect = args.GetCurrentPoint(target).Properties.ContactRect;
            if (TouchCalibration.TryMeasure(rect.Width, rect.Height, quadIr, out var size))
                peak = Math.Max(peak, size);
        }

        target.PointerPressed += (_, args) =>
        {
            if (args.Pointer.PointerDeviceType != Microsoft.UI.Input.PointerDeviceType.Touch) return;
            uint id = args.Pointer.PointerId;
            if (!contacts.Add(id)) return;
            bool captured = target.CapturePointer(args.Pointer);
            if (captured) ShowContact(args);
            if (contacts.Count == 1)
            {
                peak = 0;
                valid = captured && ScreenService.FromPointer(id).TouchCalibrationDisplay == display
                    && target.XamlRoot.RasterizationScale == display.DpiScale;
                if (valid) CaptureSize(args);
            }
            else valid = false;
            if (!captured) contacts.Remove(id);
            args.Handled = true;
        };
        target.PointerMoved += (_, args) =>
        {
            if (!contacts.Contains(args.Pointer.PointerId)) return;
            ShowContact(args);
            if (valid && threshold <= 0) CaptureSize(args);
        };
        void Finish(PointerRoutedEventArgs args, bool released)
        {
            if (outlines.Remove(args.Pointer.PointerId, out var item))
            {
                contactDisplay.Children.Remove(item.Box);
                RefreshReadout();
            }
            if (!contacts.Remove(args.Pointer.PointerId) || contacts.Count != 0 || threshold > 0) return;
            if (!released || !valid || peak <= 0)
            {
                message.Text = Loc.T("dialogs.calibration.invalid");
                return;
            }
            if (fingers.Count < count) fingers.Add(peak);
            else palms.Add(peak);
            if (fingers.Count < count)
                message.Text = Loc.T("dialogs.calibration.writingProgress", fingers.Count, count, instruction);
            else if (palms.Count < count)
                message.Text = Loc.T("dialogs.calibration.palmProgress", palms.Count, count);
            else
            {
                threshold = TouchCalibration.FindThreshold(fingers, palms);
                dialog.IsPrimaryButtonEnabled = threshold > 0;
                if (threshold > 0)
                    message.Text = Loc.T("dialogs.calibration.complete", threshold.ToString("0.0"));
                else
                {
                    fingers.Clear();
                    palms.Clear();
                    message.Text = Loc.T("dialogs.calibration.tooClose", instruction);
                }
            }
        }
        target.PointerReleased += (_, args) => Finish(args, true);
        target.PointerCanceled += (_, args) => Finish(args, false);
        target.PointerCaptureLost += (_, args) => Finish(args, false);

        LocalizedTypography.Apply(dialog);
        var result = await dialog.ShowAsync();
        if (result == ContentDialogResult.Primary && threshold > 0)
            S.Advanced.TouchCalibrations = existing.Where(profile => !Matches(profile))
                .Append(new(display, nibMode, quadIr, threshold)).TakeLast(32).ToArray();
        else if (result == ContentDialogResult.Secondary)
            S.Advanced.TouchCalibrations = existing.Where(profile => !Matches(profile)).ToArray();
        else return;
        Commit();
    }
}

