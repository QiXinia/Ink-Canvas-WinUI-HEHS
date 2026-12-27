using System.Numerics;
using InkCanvas.Core.Localization;
using InkCanvas.Features.Board.AiObjects;
using InkCanvas.Ink;
using InkCanvas.Ink.Rendering;
using Microsoft.Graphics.Canvas;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace InkCanvas.Modules.InfiniteBoard;

internal sealed partial class InfiniteBoardWindow
{
    private ISelectionElement EditableSelection => Controller.SelectedElements.Count == 1 && Controller.Selection.Count == 0
        ? Controller.SelectedElements[0] : null;
    private static readonly string[] NoteColors = ["#FFFFECB0", "#FFD6EFD9", "#FFD8E7FF", "#FFFFDAE4"];

    private async Task EditSelectionAsync()
    {
        switch (EditableSelection)
        {
            case BoardTextObject text: await EditTextAsync(text.BackgroundColor is not null, text); break;
            case BoardFormulaObject formula: await EditFormulaAsync(formula); break;
        }
    }

    private async Task EditTextAsync(bool note, BoardTextObject existing = null)
    {
        if (!CanChangeCanvas) return;
        var draft = existing?.Copy() ?? new BoardTextObject
        {
            Source = "manual", FontSize = 22, Width = note ? 264 : 360,
            Color = IsDarkPaper && !note ? "#FFF5F6FA" : "#FF202024",
        };
        var text = new TextBox
        {
            Header = Loc.T("modules.infinite.objects.content"), Text = draft.Content, AcceptsReturn = true, TextWrapping = TextWrapping.Wrap,
            MinHeight = 120, MaxHeight = 280, MaxLength = 20_000,
        };
        var fontSize = new NumberBox { Header = Loc.T("modules.infinite.objects.fontSize"), Value = draft.FontSize, Minimum = 8, Maximum = 400, SpinButtonPlacementMode = NumberBoxSpinButtonPlacementMode.Compact };
        var editor = new StackPanel { Spacing = 10, Children = { text, fontSize } };
        ComboBox colors = null;
        if (note)
        {
            string[] names = [Loc.T("modules.infinite.objects.colorYellow"), Loc.T("modules.infinite.objects.colorGreen"), Loc.T("modules.infinite.objects.colorBlue"), Loc.T("modules.infinite.objects.colorPink")];
            colors = new ComboBox { Header = Loc.T("modules.infinite.objects.noteColor"), ItemsSource = names, SelectedIndex = Math.Max(0, Array.IndexOf(NoteColors, draft.BackgroundColor)) };
            editor.Children.Add(colors);
        }
        string name = note ? Loc.T("modules.infinite.command.stickyNote") : Loc.T("modules.infinite.command.textBox");
        var dialog = CreateEditor(Loc.T(existing is null ? "modules.infinite.objects.insertTitle" : "modules.infinite.objects.editTitle", name), editor);
        dialog.IsPrimaryButtonEnabled = !string.IsNullOrWhiteSpace(text.Text) || !string.IsNullOrWhiteSpace(draft.Title);
        text.TextChanged += (_, _) => dialog.IsPrimaryButtonEnabled = !string.IsNullOrWhiteSpace(text.Text) || !string.IsNullOrWhiteSpace(draft.Title);
        if (!await ShowEditorAsync(dialog)) return;
        try
        {
            draft.Content = text.Text.ReplaceLineEndings("\n");
            if (double.IsFinite(fontSize.Value)) draft.FontSize = fontSize.Value;
            if (colors is not null)
                draft.BackgroundColor = NoteColors[Math.Clamp(colors.SelectedIndex, 0, NoteColors.Length - 1)];
            float padding = note ? Math.Min(AiTextSceneRenderer.CardPadding, draft.Width / 4) : 0;
            using var layout = AiTextLayoutBuilder.Build(CanvasDevice.GetSharedDevice(), AiTextRenderSpec.From(draft), draft.Width - padding * 2);
            draft.Height = Math.Max(note ? 124 : 36, (layout?.TotalHeight ?? 0) + padding * 2 + 3);
            if (existing is null)
            {
                if (!TryObjectCenter(out var center)) return;
                draft.Left = -draft.Width / 2;
                draft.Top = -draft.Height / 2;
                draft.TransformMatrix = [1, 0, 0, 1, center.X, center.Y];
                Controller.Tool = InkTool.Select;
                _board.AddNativeBoardObjects(new[] { draft }, Array.Empty<BoardFormulaObject>(), Loc.T("modules.infinite.objects.insertTitle", name));
            }
            else _board.UpdateAiObject(existing, next =>
            {
                next.Content = draft.Content; next.FontSize = draft.FontSize;
                next.BackgroundColor = draft.BackgroundColor; next.Height = draft.Height;
            }, Loc.T("modules.infinite.objects.editTitle", name));
        }
        catch (Exception ex) { Error(Loc.T("modules.infinite.objects.saveFailed", name), ex); }
    }

    private async Task EditFormulaAsync(BoardFormulaObject existing = null)
    {
        if (!CanChangeCanvas) return;
        bool preview = existing?.Latex?.Length > BoardFormulaObject.MaxEditableLength;
        var latex = new TextBox
        {
            Header = "LaTeX", IsReadOnly = preview, MaxLength = BoardFormulaObject.MaxEditableLength,
            Text = preview ? FormulaLayout.SourcePreview(existing.Latex) : existing?.Latex ?? "", PlaceholderText = @"\frac{a}{b}",
            AcceptsReturn = true, TextWrapping = TextWrapping.Wrap, MinHeight = 100, MaxHeight = 260,
        };
        var error = new InfoBar { Severity = InfoBarSeverity.Error, IsClosable = false };
        var dialog = CreateEditor(existing is null ? Loc.T("modules.infinite.objects.insertFormula") : Loc.T("modules.infinite.objects.editFormula"),
            new StackPanel { Spacing = 8, Children = { latex, error } });
        dialog.IsPrimaryButtonEnabled = !preview && !string.IsNullOrWhiteSpace(latex.Text);
        latex.TextChanged += (_, _) =>
        {
            error.IsOpen = false;
            dialog.IsPrimaryButtonEnabled = !string.IsNullOrWhiteSpace(latex.Text);
        };
        dialog.PrimaryButtonClick += (sender, args) =>
        {
            if (latex.Text.Length > Core.Latex.LatexToMathML.MaxLatexLength ||
                Core.Latex.LatexToMathML.TryConvert(latex.Text, out _, out string problem)) return;
            args.Cancel = true;
            error.Message = problem;
            error.IsOpen = true;
        };
        if (!await ShowEditorAsync(dialog)) return;
        if (existing is not null)
        {
            _board.UpdateAiObject(existing, next => next.Latex = latex.Text.Trim(), Loc.T("modules.infinite.objects.editFormula"));
            return;
        }
        if (!TryObjectCenter(out var center)) return;
        Controller.Tool = InkTool.Select;
        _board.AddNativeBoardObjects(Array.Empty<BoardTextObject>(), new[] { new BoardFormulaObject
        {
            Latex = latex.Text.Trim(), Source = "manual", Left = -144, Top = -50, TransformMatrix = [1, 0, 0, 1, center.X, center.Y],
            Width = 288, Height = 100, Color = IsDarkPaper ? "#FFF5F6FA" : "#FF202024",
        } }, Loc.T("modules.infinite.objects.insertFormula"));
    }

    private bool TryObjectCenter(out Vector2 center)
    {
        center = default;
        if (!Matrix3x2.Invert(Controller.ViewTransform, out var inverse)) return false;
        center = Vector2.Transform(Controller.ViewCenter, inverse);
        return float.IsFinite(center.X) && float.IsFinite(center.Y);
    }

    private ContentDialog CreateEditor(string title, FrameworkElement content) => new()
    {
        Title = title, Content = content, PrimaryButtonText = Loc.T("modules.infinite.objects.confirm"), CloseButtonText = Loc.T("modules.infinite.objects.cancel"),
        DefaultButton = ContentDialogButton.Primary, XamlRoot = _root.XamlRoot,
    };

    private async Task<bool> ShowEditorAsync(ContentDialog dialog)
    {
        _editing = true;
        try { return await dialog.ShowAsync() == ContentDialogResult.Primary && !_closed; }
        catch (Exception ex) { Error(Loc.T("modules.infinite.objects.editorFailed"), ex); return false; }
        finally { _editing = false; }
    }
}
