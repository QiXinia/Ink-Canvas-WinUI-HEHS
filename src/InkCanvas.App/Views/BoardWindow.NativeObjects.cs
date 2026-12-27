using System.Numerics;
using InkCanvas.Core.AiAssistant;
using InkCanvas.Core.Ink;
using InkCanvas.Core.Localization;
using InkCanvas.Features.AiAssistant;
using InkCanvas.Features.Board;
using InkCanvas.Features.Board.AiObjects;
using InkCanvas.Ink;
using InkCanvas.Ink.Rendering;
using InkCanvas.Controls.Theming;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace InkCanvas.App.Views;

public sealed partial class BoardWindow
{
    private bool _boardPlanOpen;

    internal async Task<string> PreviewBoardPlanAsync(AssistantBoardPlan plan, string instruction,
        Func<bool> targetIsCurrent, CancellationToken cancellationToken)
    {
        if (_boardPlanOpen || _editingAiCard || _contentRoot.XamlRoot is null)
            return Loc.T("board.plan.dialogBusy");

        var page = CurrentController;
        var documentId = _services.Board.DocumentId;
        var originalSelection = page.Selection.ToArray();
        var originalElements = page.SelectedElements.ToArray();
        int layer = page.ActiveInkLayer;
        var originalStrokes = page.Document.Strokes.Where(stroke => stroke.InkLayerIndex == layer).ToArray();
        var replaceable = page.HasSelection ? originalSelection : originalStrokes;
        bool changed = false;
        void OnInkChanged() => changed = true;
        bool CanWrite() => !cancellationToken.IsCancellationRequested && !_closed && AppWindow.IsVisible
            && targetIsCurrent() && documentId == _services.Board.DocumentId && ReferenceEquals(page, CurrentController)
            && !changed && page.ActiveInkLayer == layer && page.Selection.SequenceEqual(originalSelection) && page.SelectedElements.SequenceEqual(originalElements)
            && !page.HasActiveInteraction && page.Playback is null;

        _boardPlanOpen = true;
        page.Document.Changed += OnInkChanged;
        _board.NativeObjectsChanged += OnInkChanged;
        try
        {
            var options = new StackPanel { Spacing = 10 };
            if (plan.NeedsReview || plan.Warnings.Count > 0 || plan.Blocks.Any(block => block.Confidence < AssistantBoardPlan.ReviewThreshold))
                options.Children.Add(new InfoBar { IsOpen = true, IsClosable = false, Severity = InfoBarSeverity.Warning,
                    Title = Loc.T("board.plan.reviewTitle"), Message = string.Join("　", plan.Warnings) });
            foreach (string note in plan.Notes) options.Children.Add(Wrapped(note));

            var compare = new Grid { ColumnSpacing = 16 };
            compare.ColumnDefinitions.Add(new() { Width = new GridLength(1, GridUnitType.Star) });
            compare.ColumnDefinitions.Add(new() { Width = new GridLength(1, GridUnitType.Star) });
            var originals = new StackPanel { Spacing = 6 };
            originals.Children.Add(new TextBlock { Text = Loc.T("board.plan.originalsTitle"), FontWeight = Microsoft.UI.Text.FontWeights.SemiBold });
            originals.Children.Add(Wrapped(plan.Originals.Count > 0 ? string.Join("\n", plan.Originals) : Loc.T("board.plan.noOriginals")));
            var results = new StackPanel { Spacing = 8 };
            results.Children.Add(new TextBlock { Text = Loc.T("board.plan.resultsTitle"), FontWeight = Microsoft.UI.Text.FontWeights.SemiBold });
            var choices = new List<(AssistantBoardBlock Block, CheckBox Box)>();
            foreach (var block in plan.Blocks)
            {
                string body = block.Kind == "formula" ? block.Latex : string.IsNullOrWhiteSpace(block.Text)
                    ? string.Join("\n", block.Lines) : block.Text;
                string title = string.Join("\n", new[] { block.Title, body }.Where(value => !string.IsNullOrWhiteSpace(value)));
                if (block.Confidence < AssistantBoardPlan.ReviewThreshold) title = Loc.T("board.plan.reviewItemFormat", title);
                var box = new CheckBox { Content = Wrapped(title), IsChecked = true };
                results.Children.Add(box);
                choices.Add((block, box));
            }
            Grid.SetColumn(results, 1);
            compare.Children.Add(originals);
            compare.Children.Add(results);
            options.Children.Add(compare);
            var replace = new CheckBox
            {
                Content = page.HasSelection
                    ? Loc.T("board.plan.replaceSelectionFormat", replaceable.Length)
                    : Loc.T("board.plan.replacePageFormat", replaceable.Length),
                IsEnabled = replaceable.Length > 0 && plan.Originals.Count > 0,
            };
            options.Children.Add(replace);

            var dialog = new ContentDialog
            {
                XamlRoot = _contentRoot.XamlRoot,
                Title = _isSideBoard ? Loc.T("board.plan.previewSideBoardTitle") : Loc.T("board.plan.previewAiTitle"),
                Content = new ScrollViewer { MaxHeight = 440, Content = options },
                PrimaryButtonText = Loc.T("board.plan.writeToCurrentPage"),
                SecondaryButtonText = Loc.T("board.plan.writeToNewPage"),
                CloseButtonText = Loc.T("board.common.cancel"),
                DefaultButton = ContentDialogButton.Primary,
            };
            using var registration = cancellationToken.Register(() => DispatcherQueue.TryEnqueue(() => dialog.Hide()));
            Activate();
            LocalizedTypography.Apply(dialog);
            var decision = await dialog.ShowAsync();
            cancellationToken.ThrowIfCancellationRequested();
            if (decision == ContentDialogResult.None) return Loc.T("board.plan.cancelled");
            if (!CanWrite()) return Loc.T("board.plan.changed");

            var selected = plan.SelectBlocks(choices.Where(choice => choice.Box.IsChecked == true).Select(choice => choice.Block.Id).ToArray());
            var created = BoardPlanWriter.Create(selected, instruction);
            if (!created.Success) return created.Error;
            bool newPage = decision == ContentDialogResult.Secondary;
            var removed = !newPage && replace.IsChecked == true ? replaceable : Array.Empty<InkStroke>();
            var ignore = removed.ToHashSet();
            Rect occupied = Rect.Empty;
            if (!newPage)
                foreach (var item in page.DrawingObjects)
                {
                    if (item.Stroke is { } stroke && ignore.Contains(stroke)) continue;
                    occupied = occupied.Union(item.Stroke?.Bounds ?? item.Element?.Bounds ?? Rect.Empty);
                }

            if (!Matrix3x2.Invert(page.ViewTransform, out var inverse)) return Loc.T("board.plan.invalidViewport");
            var start = Vector2.Transform(Vector2.Zero, inverse);
            var end = Vector2.Transform(new((float)_surfaceHost.ActualWidth,
                (float)Math.Max(0, _surfaceHost.ActualHeight - _dock.ActualHeight)), inverse);
            var viewport = new AssistantRect(start.X, start.Y, end.X, end.Y);
            var sizes = created.OrderedElements.Select(item => new BoardCardSize(item.Bounds.Width, item.Bounds.Height)).ToArray();
            var layout = BoardContentLayoutPlanner.Plan(
                occupied.IsEmpty ? default : new AssistantRect(occupied.Left, occupied.Top, occupied.Right, occupied.Bottom), sizes, viewport);
            if (!layout.IsComplete) return layout.Message;
            if (layout.NeedsShrink)
            {
                if (!await ConfirmAsync(Loc.T("board.plan.shrinkTitle"), layout.Message)) return Loc.T("board.plan.cancelled");
                cancellationToken.ThrowIfCancellationRequested();
                if (!CanWrite()) return Loc.T("board.plan.changed");
            }

            string group = Guid.NewGuid().ToString("N");
            string color = _board.Background is BoardBackground.Black or BoardBackground.Green ? "#FFF3F4F6" : "#FF202024";
            for (int i = 0; i < created.OrderedElements.Count; i++)
            {
                var placement = layout.Placements[i];
                switch (created.OrderedElements[i])
                {
                    case BoardTextObject text:
                        text.Left = (float)placement.Left; text.Top = (float)placement.Top;
                        text.Width = (float)placement.Width; text.Height = (float)placement.Height;
                        text.FontSize *= layout.Scale; text.GroupId = group; text.Color = color;
                        break;
                    case BoardFormulaObject formula:
                        formula.Left = (float)placement.Left; formula.Top = (float)placement.Top;
                        formula.Width = (float)placement.Width; formula.Height = (float)placement.Height;
                        formula.FontSize *= layout.Scale; formula.GroupId = group; formula.Color = color;
                        break;
                }
            }

            if (newPage)
            {
                if (!_board.InsertPageAfterCurrent()) return Loc.T("board.plan.cannotAddPage");
                CurrentController.ViewTransform = page.ViewTransform;
            }
            if (_board.WriteNativeBoardObjects(created.Texts, created.Formulas, removed))
                return Loc.T("board.plan.written", created.Texts.Count, created.Formulas.Count);
            if (newPage) _board.RemoveCurrentPage();
            return Loc.T("board.plan.writeFailed");
        }
        finally
        {
            page.Document.Changed -= OnInkChanged;
            _board.NativeObjectsChanged -= OnInkChanged;
            _boardPlanOpen = false;
        }

        static TextBlock Wrapped(string text) => new() { Text = text, TextWrapping = TextWrapping.Wrap };
    }

    private async Task EditNativeObjectAsync(ISelectionElement item)
    {
        if (_editingAiCard || _boardPlanOpen || _contentRoot.XamlRoot is null) return;
        var page = CurrentController;
        var documentId = _services.Board.DocumentId;
        var controls = new StackPanel { Spacing = 10 };
        bool preview = item is BoardFormulaObject { Latex.Length: > BoardFormulaObject.MaxEditableLength };
        var body = new TextBox { Header = item is BoardFormulaObject ? Loc.T("board.object.latexHeader") : Loc.T("board.object.text"),
            IsReadOnly = preview, MaxLength = item is BoardFormulaObject ? BoardFormulaObject.MaxEditableLength : 0,
            Text = item is BoardFormulaObject formula ? (preview ? FormulaLayout.SourcePreview(formula.Latex) : formula.Latex) : ((BoardTextObject)item).Content,
            AcceptsReturn = true, TextWrapping = TextWrapping.Wrap, MinHeight = 96, MaxHeight = 260 };
        var font = new TextBox { Header = Loc.T("board.object.font"), Text = item is BoardFormulaObject formulaFont ? formulaFont.FontFamily : ((BoardTextObject)item).FontFamily };
        var size = new NumberBox { Header = Loc.T("board.object.fontSize"), Minimum = 8, Maximum = 400, SpinButtonPlacementMode = NumberBoxSpinButtonPlacementMode.Compact,
            Value = item is BoardFormulaObject formulaSize ? formulaSize.FontSize : ((BoardTextObject)item).FontSize };
        controls.Children.Add(body);
        controls.Children.Add(font);
        controls.Children.Add(size);
        var align = new ComboBox { Header = Loc.T("board.object.alignment"), ItemsSource = new[] { Loc.T("board.object.alignLeft"), Loc.T("board.object.alignCenter"), Loc.T("board.object.alignRight"), Loc.T("board.object.alignJustify") } };
        var aligns = new[] { "left", "center", "right", "justify" };
        if (item is BoardTextObject text)
        {
            align.SelectedIndex = Math.Max(0, Array.IndexOf(aligns, text.Align));
            controls.Children.Add(align);
        }
        var dialog = new ContentDialog
        {
            XamlRoot = _contentRoot.XamlRoot, Title = item is BoardFormulaObject ? Loc.T("board.object.editFormula") : Loc.T("board.object.editText"),
            Content = new ScrollViewer { MaxHeight = 420, Content = controls },
            PrimaryButtonText = Loc.T("board.common.save"), CloseButtonText = Loc.T("board.common.cancel"), DefaultButton = ContentDialogButton.Primary,
        };
        _editingAiCard = true;
        try
        {
            LocalizedTypography.Apply(dialog);
            if (await dialog.ShowAsync() != ContentDialogResult.Primary || _closed || !AppWindow.IsVisible || !ReferenceEquals(page, CurrentController)
                || documentId != _services.Board.DocumentId || !item.IsPresent) return;
            if (string.IsNullOrWhiteSpace(body.Text)) { await ShowMessageAsync(Loc.T("board.object.empty")); return; }
            if (item is BoardTextObject currentText)
                _board.UpdateAiObject(currentText, edit =>
                {
                    edit.Content = body.Text; edit.FontFamily = font.Text; edit.FontSize = size.Value;
                    edit.Align = aligns[Math.Max(0, align.SelectedIndex)];
                }, Loc.T("board.object.editText"));
            else if (item is BoardFormulaObject currentFormula)
                _board.UpdateAiObject(currentFormula, edit =>
                {
                    if (!preview) edit.Latex = body.Text;
                    edit.FontFamily = font.Text; edit.FontSize = size.Value;
                }, Loc.T("board.object.editFormula"));
        }
        finally { _editingAiCard = false; }
    }
}

