using System.Text;
using System.Xml.Linq;
using InkCanvas.AnalyticGeometry.Algebra;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Windows.System;

namespace InkCanvas.Modules.AnalyticGeometry;

internal sealed class MathFormulaEditor : UserControl
{
    private readonly RichEditBox _editor;
    private readonly TextBox _fallback;
    private RichEditBox _fragment;
    private string _expression = "", _markup;
    private bool _reading, _writing;

    public bool UsesRichEdit => _editor is not null;
    public event Action Submitted;
    internal event Action TextEdited;
    internal Func<VirtualKey, bool> HandleCompletionKey { get; set; }

    public MathFormulaEditor(string placeholder, string name)
    {
        try
        {
            var editor = new RichEditBox
            {
                FontSize = 20, MinHeight = 48, MaxHeight = 158, Padding = new Thickness(10, 7, 10, 7),
                PlaceholderText = placeholder, AcceptsReturn = false, IsSpellCheckEnabled = false,
                MaxLength = 4096,
                IsTextPredictionEnabled = false, PreventKeyboardDisplayOnProgrammaticFocus = true,
            };
            editor.TextDocument.SetMathMode(RichEditMathMode.MathOnly);
            editor.TextChanged += (_, _) =>
            {
                if (_writing) return;
                _reading = true;
                TextEdited?.Invoke();
            };
            editor.AddHandler(KeyDownEvent, new KeyEventHandler(EditorKeyDown), true);
            AutomationProperties.SetName(editor, name);
            Content = _editor = editor;
        }
        catch (Exception error) when (error is UnauthorizedAccessException or System.Runtime.InteropServices.COMException
            or NotImplementedException or InvalidOperationException or ArgumentException)
        {
            _fallback = new TextBox { PlaceholderText = placeholder, MinHeight = 48, MaxLength = 4096, TextWrapping = TextWrapping.Wrap };
            _fallback.KeyDown += EditorKeyDown;
            _fallback.TextChanged += (_, _) => { if (!_writing) TextEdited?.Invoke(); };
            AutomationProperties.SetName(_fallback, name);
            Content = _fallback;
        }
    }

    public string Text
    {
        get
        {
            if (_fallback is not null) return _fallback.Text;
            ReadNative();
            return _expression;
        }
        set => SetExpression(value);
    }

    public string MathML
    {
        get { ReadNative(); return _markup; }
    }

    public bool FocusInput() => ((Control)_editor ?? _fallback).Focus(FocusState.Programmatic);
    internal bool IsCaretAtEnd
    {
        get
        {
            if (_fallback is not null) return _fallback.SelectionLength == 0 && _fallback.SelectionStart == _fallback.Text.Length;
            var document = _editor.TextDocument;
            var selection = document.Selection;
            var end = document.GetRange(0, 0);
            end.EndOf(TextRangeUnit.Story, false);
            return selection.StartPosition == selection.EndPosition && selection.EndPosition >= end.EndPosition - 1;
        }
    }

    internal void ApplyCompletion(string expression)
    {
        SetExpression(expression);
        FocusInput();
        if (_fallback is null) SelectPlaceholder();
        else if (expression.IndexOf('□') is int index && index >= 0) _fallback.Select(index, 1);
    }

    public void SetExpression(string value, string markup = null)
    {
        value ??= "";
        if (_fallback is not null)
        {
            _writing = true;
            try { _fallback.Text = value; _fallback.SelectionStart = value.Length; }
            finally { _writing = false; }
            return;
        }
        _writing = true;
        try
        {
            markup = markup is null ? TryCreateMarkup(value) : PrepareMarkup(markup);
            if (value.Length == 0) _editor.TextDocument.SetText(TextSetOptions.None, "");
            else _editor.TextDocument.SetMathML(markup ?? LinearMarkup(value));
            _editor.TextDocument.Selection.EndOf(TextRangeUnit.Story, false);
            _expression = value;
            _markup = markup;
            _reading = false;
        }
        finally { _writing = false; }
    }

    public void EnterKey(string key)
    {
        FocusInput();
        if (key == FormulaKeyboard.ConfirmKey)
        {
            if (HandleCompletionKey?.Invoke(VirtualKey.Enter) == true) return;
            Submitted?.Invoke();
            return;
        }
        if (_fallback is not null)
        {
            if (key == "⇥")
            {
                int next = _fallback.Text.IndexOf('□', _fallback.SelectionStart + _fallback.SelectionLength);
                if (next < 0) next = _fallback.Text.IndexOf('□');
                if (next >= 0) _fallback.Select(next, 1);
                return;
            }
            var edit = FormulaEditing.Apply(_fallback.Text, _fallback.SelectionStart, _fallback.SelectionLength, key);
            _fallback.Text = edit.Text;
            _fallback.Select(edit.SelectionStart, edit.SelectionLength);
            return;
        }

        var selection = _editor.TextDocument.Selection;
        switch (key)
        {
            case "⇥": SelectPlaceholder(); return;
            case "←": selection.MoveLeft(TextRangeUnit.Character, 1, false); return;
            case "→": selection.MoveRight(TextRangeUnit.Character, 1, false); return;
            case "⌫": selection.Delete(TextRangeUnit.Character, -1); _reading = true; return;
        }
        bool exponent = key is "上标" or "x^n" or "^" or "下标" or "_" or "平方" or "x²" or "立方" or "x³";
        if (exponent
            && selection.StartPosition == selection.EndPosition)
        {
            var before = selection.GetClone();
            before.MoveStart(TextRangeUnit.Character, -1);
            var atom = before.Text?.Normalize(NormalizationForm.FormKC);
            if (atom?.Length == 1 && char.IsLetterOrDigit(atom[0]))
            {
                bool numeric = char.IsAsciiDigit(atom[0]);
                int startOfAtom = before.StartPosition;
                while (before.MoveStart(TextRangeUnit.Character, -1) != 0)
                {
                    var preceding = before.Text?.Normalize(NormalizationForm.FormKC);
                    if (preceding is null || !preceding.All(numeric ? char.IsAsciiDigit : char.IsLetter)) break;
                    startOfAtom = before.StartPosition;
                }
                selection.SetRange(startOfAtom, before.EndPosition);
            }
        }

        var empty = FormulaEditing.Apply("", 0, 0, key);
        string selected = exponent || empty.SelectionLength > 0 ? ReadSelection(selection) : "";
        if (selected == "□") selected = "";
        if (exponent && selected.Length == 0) selected = "□";
        string fragment = FormulaEditing.Apply(selected, 0, selected.Length, key).Text;
        string markup = fragment.Length > 1 ? TryCreateMarkup(fragment) : null;
        if (markup is null)
        {
            // TypeText opens the native math zone when the editor starts empty.
            selection.TypeText(fragment);
            _reading = true;
            return;
        }

        // Copy the formatted range without the source paragraph mark. This keeps the
        // parent fraction, radical or matrix intact when inserting into one of its slots.
        var fragmentDocument = FragmentDocument();
        fragmentDocument.SetMathML(markup);
        var source = fragmentDocument.GetRange(0, int.MaxValue);
        source.MoveEnd(TextRangeUnit.Character, -1);
        int start = selection.StartPosition;
        selection.FormattedText = source;
        selection.Collapse(false);
        _reading = true;
        if (fragment.Contains('□')) SelectPlaceholder(start);
    }

    private string ReadSelection(ITextSelection selection)
    {
        var text = selection.Text ?? "";
        if (text.IndexOfAny(['\uFDD0', '\uFDEE', '\uFDEF']) < 0) return text.Normalize(NormalizationForm.FormKC);
        var fragment = FragmentDocument();
        fragment.SetText(TextSetOptions.None, "");
        fragment.GetRange(0, 0).FormattedText = selection;
        fragment.GetMathML(out string markup);
        return MathMarkup.ToExpression(markup);
    }

    private RichEditTextDocument FragmentDocument()
    {
        if (_fragment is not null) return _fragment.TextDocument;
        _fragment = new RichEditBox();
        _fragment.TextDocument.SetMathMode(RichEditMathMode.MathOnly);
        return _fragment.TextDocument;
    }

    private bool SelectPlaceholder(int? start = null)
    {
        var selection = _editor.TextDocument.Selection;
        int from = start ?? selection.EndPosition;
        var search = _editor.TextDocument.GetRange(from, from);
        if (search.FindText("□", int.MaxValue, FindOptions.None) == 0)
        {
            search.SetRange(0, 0);
            if (search.FindText("□", int.MaxValue, FindOptions.None) == 0) return false;
        }
        selection.SetRange(search.StartPosition, search.EndPosition);
        return true;
    }

    private void EditorKeyDown(object sender, KeyRoutedEventArgs args)
    {
        if (HandleCompletionKey?.Invoke(args.Key) == true) { args.Handled = true; return; }
        if (args.Key == VirtualKey.Tab && UsesRichEdit && SelectPlaceholder()) args.Handled = true;
        if (args.Key != VirtualKey.Enter) return;
        Submitted?.Invoke();
        args.Handled = true;
    }

    private void ReadNative()
    {
        if (!_reading || _editor is null) return;
        _reading = false;
        _editor.TextDocument.GetMathML(out string markup);
        _markup = string.IsNullOrWhiteSpace(markup) ? null : markup;
        try { _expression = _markup is null ? "" : MathMarkup.ToExpression(_markup); }
        catch (Exception error) when (error is FormatException or ArgumentException or System.Xml.XmlException)
        {
            _expression = _editor.TextDocument.GetRange(0, int.MaxValue).Text?.TrimEnd() ?? "";
            _markup = null;
        }
    }

    private static string TryCreateMarkup(string expression)
    {
        try { return PrepareMarkup(MathMarkup.ToMathML(expression)); }
        catch (FormatException) { return null; }
    }

    private static string PrepareMarkup(string markup)
    {
        if (!markup.Contains("mfrac", StringComparison.Ordinal) && !markup.Contains("msup", StringComparison.Ordinal)
            && !markup.Contains("msub", StringComparison.Ordinal)) return markup;
        var xml = XElement.Parse(markup);
        var math = xml.Name.Namespace;
        foreach (var structure in xml.Descendants().Where(node => node.Name.LocalName is "mfrac" or "msup" or "msub").ToArray())
        {
            foreach (var argument in structure.Elements(math + "mfenced").ToArray())
            {
                if ((string)argument.Attribute("open") is not (null or "(") || (string)argument.Attribute("close") is not (null or ")")
                    || argument.Elements().Count() != 1) continue;
                var content = argument.Elements().Single();
                if (structure.Name.LocalName == "mfrac" || argument != structure.Elements().First()
                    || content.Name.LocalName is "mi" or "mn")
                    argument.ReplaceWith(content);
            }
        }
        return xml.ToString(SaveOptions.DisableFormatting);
    }

    private static string LinearMarkup(string text)
    {
        XNamespace math = "http://www.w3.org/1998/Math/MathML";
        return new XElement(math + "math", new XElement(math + "mtext", text)).ToString(SaveOptions.DisableFormatting);
    }
}
