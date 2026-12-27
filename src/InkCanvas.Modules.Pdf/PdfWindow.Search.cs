using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using InkCanvas.Controls.Lifecycle;
using InkCanvas.Core.Localization;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

namespace InkCanvas.Modules.Pdf;

public sealed partial class PdfWindow
{
    private readonly AutoSuggestBox _sidebarSearch = new()
    {
        PlaceholderText = Loc.T("modules.pdf.search.documentTextName"), QueryIcon = new SymbolIcon(Symbol.Find), Margin = new Thickness(8, 0, 8, 8), MinHeight = 40,
    };
    private readonly Border _floatingSearch = new()
    {
        Width = 360, Padding = new Thickness(8), Margin = new Thickness(12), CornerRadius = new CornerRadius(10),
        BorderThickness = new Thickness(1), HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top,
        Visibility = Visibility.Collapsed,
    };
    private DispatcherQueueTimer _searchDebounce;
    private bool _synchronizingSearch;

    private void ConfigureFloatingSearch()
    {
        var content = new StackPanel { Spacing = 4 };
        var row = new Grid { ColumnSpacing = 2 };
        row.ColumnDefinitions.Add(new() { Width = new GridLength(1, GridUnitType.Star) });
        for (int column = 0; column < 3; column++) row.ColumnDefinitions.Add(new() { Width = GridLength.Auto });
        _search.Margin = new Thickness(0);
        _search.MinHeight = 40;
        row.Children.Add(_search);
        _previousSearch = Command(Loc.T("modules.pdf.search.previousResult"), Symbol.Up, () => NextSearchResult(-1));
        _nextSearch = Command(Loc.T("modules.pdf.search.nextResult"), "\uE70D", () => NextSearchResult(1));
        ToolTipService.SetToolTip(_previousSearch, Loc.T("modules.pdf.search.previousResultShortcut"));
        ToolTipService.SetToolTip(_nextSearch, Loc.T("modules.pdf.search.nextResultShortcut"));
        var close = Command(Loc.T("modules.pdf.search.close"), Symbol.Cancel, CloseSearch);
        Grid.SetColumn(_previousSearch, 1); row.Children.Add(_previousSearch);
        Grid.SetColumn(_nextSearch, 2); row.Children.Add(_nextSearch);
        Grid.SetColumn(close, 3); row.Children.Add(close);
        content.Children.Add(row);
        _searchCount.FontSize = 12;
        _searchCount.Margin = new Thickness(4, 0, 4, 2);
        content.Children.Add(_searchCount);
        _floatingSearch.Child = content;
        Canvas.SetZIndex(_floatingSearch, 10);
        _viewport.Children.Add(_floatingSearch);
        AutomationProperties.SetName(_floatingSearch, Loc.T("modules.pdf.search.floatingBarName"));
        AutomationProperties.SetName(_search, Loc.T("modules.pdf.search.keywordName"));
        AutomationProperties.SetName(_sidebarSearch, Loc.T("modules.pdf.search.sidebarKeywordName"));
        DeferredLayout.Observe(_viewport, () => _floatingSearch.MaxWidth = Math.Max(0, _viewport.ActualWidth - 24));
    }

    private void ConfigureSearchEvents()
    {
        _searchDebounce = DispatcherQueue.CreateTimer();
        _searchDebounce.Interval = TimeSpan.FromMilliseconds(280);
        _searchDebounce.IsRepeating = false;
        _searchDebounce.Tick += async (_, _) => await SearchAsync(_search.Text);
        foreach (var input in new[] { _search, _sidebarSearch })
        {
            input.QuerySubmitted += async (_, _) =>
            {
                if (!_searching && _hits.Count > 0) NextSearchResult(1);
                else await SearchAsync(input.Text);
            };
            input.TextChanged += (_, args) =>
            {
                if (_synchronizingSearch) return;
                _synchronizingSearch = true;
                try
                {
                    string text = input.Text;
                    if (_search.Text != text) _search.Text = text;
                    if (_sidebarSearch.Text != text) _sidebarSearch.Text = text;
                    if (string.IsNullOrWhiteSpace(text)) ClearSearch();
                    else if (args.Reason == AutoSuggestionBoxTextChangeReason.UserInput)
                    {
                        // Invalidate immediately so an older task cannot turn the page during debounce.
                        ClearSearch(pending: true);
                        _searchDebounce.Start();
                    }
                }
                finally { _synchronizingSearch = false; }
            };
        }
        Closed += (_, _) => _searchDebounce.Stop();
    }

    private void OpenSearch()
    {
        _floatingSearch.Visibility = Visibility.Visible;
        DispatcherQueue.TryEnqueue(() => { if (!_closed) _search.Focus(FocusState.Programmatic); });
    }

    private void CloseSearch()
    {
        _floatingSearch.Visibility = Visibility.Collapsed;
        _searchDebounce?.Stop();
        _search.Text = "";
        ClearSearch();
        _ink.Focus(FocusState.Programmatic);
    }
}
