using InkCanvas.Core.Localization;
using InkCanvas.Modules.AiAssistant.Providers;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Markup;

namespace InkCanvas.Modules.AiAssistant;

public sealed partial class AssistantWindow
{
    private readonly DropDownButton _modelPicker = new() { MinHeight = 36, MinWidth = 0,
        HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Left };
    private readonly TextBlock _modelName = new() { Text = Loc.T("modules.ai.models.selectModel"), TextTrimming = TextTrimming.CharacterEllipsis, FontSize = 13 };
    private AiConnectionStore _modelStore;
    private Flyout _modelFlyout;
    private TextBox _modelSearch;
    private ListView _modelList;
    private TextBlock _noModels;

    private sealed record ModelChoice(string ConnectionId, string ConnectionName, AiModel Model)
    {
        public string Title => string.IsNullOrWhiteSpace(Model.Name) ? Model.Id : Model.Name;
        public string Subtitle => Model.Id == Title ? ConnectionName : ConnectionName + " · " + Model.Id;
    }

    internal void ConfigureModelPicker(AiConnectionStore store, Action openManagement)
    {
        _modelStore = store;
        _modelPicker.Content = _modelName;
        AutomationProperties.SetName(_modelPicker, Loc.T("modules.ai.models.selectAiModel"));
        if (store is null)
        {
            _modelName.Text = Loc.T("modules.ai.models.configUnavailable");
            _modelPicker.IsEnabled = false;
            return;
        }

        _modelSearch = new TextBox { PlaceholderText = Loc.T("modules.ai.models.searchPlaceholder"), MaxLength = 100 };
        AutomationProperties.SetName(_modelSearch, Loc.T("modules.ai.models.searchSaved"));
        _modelList = new ListView
        {
            MaxHeight = 264, MinHeight = 0, SelectionMode = ListViewSelectionMode.Single, IsItemClickEnabled = true,
            HorizontalContentAlignment = HorizontalAlignment.Stretch,
            ItemTemplate = (DataTemplate)XamlReader.Load("""
                <DataTemplate xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation">
                    <StackPanel Spacing="1" Margin="0,4">
                        <TextBlock Text="{Binding Title}" TextTrimming="CharacterEllipsis"/>
                        <TextBlock Text="{Binding Subtitle}" FontSize="12" Opacity=".72" TextTrimming="CharacterEllipsis"/>
                    </StackPanel>
                </DataTemplate>
                """),
        };
        AutomationProperties.SetName(_modelList, Loc.T("modules.ai.models.savedModels"));
        _noModels = new TextBlock { Opacity = .78, TextWrapping = TextWrapping.Wrap };
        var manage = new Button { Content = Loc.T("modules.ai.models.manage"), HorizontalAlignment = HorizontalAlignment.Stretch, MinHeight = 40 };
        AutomationProperties.SetName(manage, Loc.T("modules.ai.models.manage"));
        var content = new StackPanel { Width = 284, Spacing = 8, Children = { _modelSearch, _modelList, _noModels, manage } };
        _modelFlyout = new Flyout { Content = content, Placement = Microsoft.UI.Xaml.Controls.Primitives.FlyoutPlacementMode.TopEdgeAlignedLeft };
        _modelPicker.Flyout = _modelFlyout;
        _modelFlyout.Opening += (_, _) =>
        {
            _modelSearch.Text = "";
            RefreshModelChoices();
        };
        _modelFlyout.Opened += (_, _) => _modelSearch.Focus(FocusState.Programmatic);
        _modelSearch.TextChanged += (_, _) => RefreshModelChoices();
        _modelSearch.KeyDown += (_, args) =>
        {
            if (args.Key != Windows.System.VirtualKey.Enter || _modelList.Items.Count != 1 || _modelList.Items[0] is not ModelChoice choice) return;
            ActivateModel(choice);
            args.Handled = true;
        };
        _modelList.ItemClick += (_, args) => { if (args.ClickedItem is ModelChoice choice) ActivateModel(choice); };
        manage.Click += (_, _) => { _modelFlyout.Hide(); openManagement(); };
        store.Changed += OnModelStoreChanged;
        Closed += () => store.Changed -= OnModelStoreChanged;
        RefreshModelChoices();
    }

    private void OnModelStoreChanged()
    {
        if (DispatcherQueue.HasThreadAccess) RefreshModelChoices();
        else DispatcherQueue.TryEnqueue(RefreshModelChoices);
    }

    private void RefreshModelChoices()
    {
        if (_closed) return;
        var state = _modelStore.State;
        string query = _modelSearch.Text.Trim();
        var choices = state.Connections.SelectMany(connection => connection.ModelChoices()
            .Select(model => new ModelChoice(connection.Id, connection.Name, model))).ToArray();
        string selectedId = state.Connections.FirstOrDefault(connection => connection.Id == state.ActiveId)?.Model;
        var active = choices.FirstOrDefault(item => item.ConnectionId == state.ActiveId && item.Model.Id == selectedId);
        string label = active is null ? choices.Length == 0 ? Loc.T("modules.ai.models.addModel") : Loc.T("modules.ai.models.selectModel") : active.Title + " · " + active.ConnectionName;
        _modelName.Text = label;
        AutomationProperties.SetItemStatus(_modelPicker, label);
        SetToolTip(_modelPicker, active is null ? Loc.T("modules.ai.models.addOrSelect") : active.Model.Id + Loc.T("modules.ai.models.switchNote"),
            Microsoft.UI.Xaml.Controls.Primitives.PlacementMode.Top);
        var visible = choices.Where(item => item.Title.Contains(query, StringComparison.OrdinalIgnoreCase)
            || item.Subtitle.Contains(query, StringComparison.OrdinalIgnoreCase)).ToArray();
        _modelList.ItemsSource = visible;
        _modelList.SelectedItem = visible.Contains(active) ? active : null;
        _modelList.Visibility = visible.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        _noModels.Visibility = visible.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        _noModels.Text = choices.Length == 0 ? Loc.T("modules.ai.models.noModels") : Loc.T("modules.ai.models.noMatches");
    }

    private void ActivateModel(ModelChoice choice)
    {
        try
        {
            _modelStore.Activate(choice.ConnectionId, choice.Model.Id);
            ReportError("");
            _modelFlyout.Hide();
            _input.Focus(FocusState.Programmatic);
        }
        catch (Exception error)
        {
            ReportError(error is ArgumentException ? error.Message : Loc.T("modules.ai.models.saveFailed"));
        }
    }

}
