using InkCanvas.App.Services;
using InkCanvas.Core.Input;
using InkCanvas.Platform.System;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Shapes;
using InkCanvas.Platform.Windows;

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
        string writing = nibMode ? "用平时书写的触摸笔" : "用单根手指";
        string instruction = $"请{writing}轻触区域 {count} 次，每次完全抬起。";
        var message = new TextBlock { Text = instruction, TextWrapping = TextWrapping.Wrap };
        var readout = new TextBlock { Text = "等待触点。", TextWrapping = TextWrapping.Wrap, MinHeight = 42 };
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
                        Text = "触摸校准区域", HorizontalAlignment = HorizontalAlignment.Center,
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
            Title = "手掌橡皮校准", PrimaryButtonText = "应用校准", CloseButtonText = "取消",
            SecondaryButtonText = existing.Any(Matches) ? "恢复手动阈值" : "",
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
                readout.Text = outlines.Count == 0 ? "等待触点。" : string.Join("\n", outlines.Values.Take(4).Select(item => item.Description));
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
            string state = !measured ? "接触尺寸无效" : intent switch
            {
                _ when mode == PalmTouchMode.Off => "掌触策略关闭",
                TouchIntent.EraseByPoint or TouchIntent.EraseByStroke when mode == PalmTouchMode.Reject => "手掌已过滤",
                TouchIntent.EraseByPoint => "面积擦",
                TouchIntent.EraseByStroke => "整笔擦",
                TouchIntent.GestureOnly => "手势",
                TouchIntent.Ignore => "已过滤",
                _ => "书写"
            };
            string area = physical is { } size ? $"（约 {rect.Width * rect.Height * size.Width * size.Height:0.00} cm²）" : "";
            item.Description = measured
                ? $"触点 {id} · {rect.Width:0.0} × {rect.Height:0.0} DIP · {rect.Width * rect.Height:0} DIP²{area} · 长宽比 {Math.Max(rect.Width, rect.Height) / Math.Min(rect.Width, rect.Height):0.00} · {state}"
                : $"触点 {id} · {state}";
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
                message.Text = "本次接触尺寸无效，请在当前屏幕上保持单点接触后重试。";
                return;
            }
            if (fingers.Count < count) fingers.Add(peak);
            else palms.Add(peak);
            if (fingers.Count < count)
                message.Text = $"已采集 {fingers.Count}/{count} 次书写触摸。{instruction}";
            else if (palms.Count < count)
                message.Text = $"请用手掌轻压区域并抬起。已采集 {palms.Count}/{count} 次。";
            else
            {
                threshold = TouchCalibration.FindThreshold(fingers, palms);
                dialog.IsPrimaryButtonEnabled = threshold > 0;
                if (threshold > 0)
                    message.Text = $"校准完成，手掌面积擦的接触宽度阈值为 {threshold:0.0} DIP。";
                else
                {
                    fingers.Clear();
                    palms.Clear();
                    message.Text = $"书写与手掌接触尺寸过于接近。{instruction}";
                }
            }
        }
        target.PointerReleased += (_, args) => Finish(args, true);
        target.PointerCanceled += (_, args) => Finish(args, false);
        target.PointerCaptureLost += (_, args) => Finish(args, false);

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
