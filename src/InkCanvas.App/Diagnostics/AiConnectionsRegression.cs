using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using InkCanvas.App.Services;
using InkCanvas.App.Views;
using InkCanvas.Controls.Controls;
using InkCanvas.Host.Contracts;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Automation.Provider;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using Windows.Security.Credentials;
using Windows.Storage.Streams;

namespace InkCanvas.App.Diagnostics;

internal static class AiConnectionsRegression
{
    public static async Task Run(string directory)
    {
        Directory.CreateDirectory(directory);
        var checks = new List<object>();
        using var services = new AppServices(Path.Combine(directory, "settings-" + Guid.NewGuid().ToString("N")));
        services.Settings.Startup.IsAutoUpdate = false;
        services.Settings.PowerPoint.PowerPointSupport = false;
        using var shell = new ShellController(services); shell.Start(); shell.StartInClickThrough();
        using var server = new FixtureServer();
        SettingsWindow settings = null;
        Window manager = null;
        string configuration = Path.Combine(services.Store.Directory, "PluginData", "inkcanvas.ai-assistant", "Documents", "Connections", "connections.json");
        try
        {
            Check("connection settings exported by existing assistant plugin", services.Modules.GetExport<IAiConnectionSettings>() is not null);
            Check("assistant plugin registers its settings page", services.ModuleSettings.Pages.Any(page => page.Id == "inkcanvas.ai-assistant.settings"));
            Check("screen tracking plugin registers its settings page", services.ModuleSettings.Pages.Any(page => page.Id == "inkcanvas.screen-tracking.settings"));
            settings = new SettingsWindow(services, shell: shell); settings.Activate(); settings.SelectCategory("AI 助手");
            await Task.Delay(200);
            var settingsRoot = (FrameworkElement)settings.Content;
            Check("plugin navigation has a dedicated group", Descendants(settingsRoot).OfType<NavigationView>().Single().MenuItems
                .OfType<NavigationViewItemHeader>().Any(item => item.Content?.ToString() == "插件设置"));
            Check("AI archive settings live in the assistant page", settings.SearchSettings("AI 存档命名与描述").Single().Category == "AI 助手");
            manager = await OpenManager(settingsRoot);
            var root = (FrameworkElement)manager.Content;
            Check("provider manager opens in a separate window with categorized navigation", Descendants(root).OfType<NavigationView>().Single().MenuItems
                .OfType<NavigationViewItem>().Select(item => item.Content?.ToString()).SequenceEqual(new[] { "供应商", "API 与认证", "模型", "能力设置" }));
            await SaveWindowVisual(manager, "provider-presets.png");
            var supplierSearch = Find<TextBox>(root, "搜索供应商");
            supplierSearch.Text = "OpenAI";
            await Task.Delay(100);
            Check("supplier search filters the preset cards", Descendants(root).OfType<Button>()
                .Count(item => AutomationProperties.GetName(item).StartsWith("使用预设 ", StringComparison.Ordinal)) == 2);
            Invoke(Find<Button>(root, "使用预设 OpenAI · Chat"));
            await Wait(() => Descendants(root).OfType<TextBox>().Any(item => AutomationProperties.GetName(item) == "API 地址"));
            Check("choosing a provider fills its API address", Find<TextBox>(root, "API 地址").Text == "https://api.openai.com/v1");
            var plugin = services.Modules.GetExport<IAiConnectionSettings>().GetType().Assembly;
            foreach (string resource in plugin.GetManifestResourceNames().Where(name => name.StartsWith("InkCanvas.AiIcons.", StringComparison.Ordinal)))
            {
                using var icon = plugin.GetManifestResourceStream(resource);
                using var stream = new InMemoryRandomAccessStream();
                using var output = stream.AsStreamForWrite();
                await icon.CopyToAsync(output); await output.FlushAsync(); stream.Seek(0);
                var image = new SvgImageSource();
                Check("supplier icon decodes " + resource, await image.SetSourceAsync(stream) == SvgImageSourceLoadStatus.Success);
            }
            foreach (int format in new[] { 0, 1, 2, 3 })
            {
                await SelectManagerPage(root, "供应商");
                Invoke(Find<Button>(root, "使用自定义 API 地址"));
                await SelectManagerPage(root, "API 与认证");
                Find<TextBox>(root, "连接名称").Text = "测试连接 " + format;
                Find<TextBox>(root, "API 地址").Text = server.Address + "/gateway/v1";
                Find<ComboBox>(root, "API 格式").SelectedIndex = format;
                Find<PasswordBox>(root, "API Key").Password = FixtureServer.Key;
                await SelectManagerPage(root, "模型");
                int requests = server.ModelRequests;
                Invoke(Find<Button>(root, "获取模型列表"));
                var model = Find<AutoSuggestBox>(root, "模型");
                await Wait(() => server.ModelRequests > requests && Find<Button>(root, "获取模型列表").IsEnabled);
                Check("model list fetched through manager " + format, model.ItemsSource is System.Collections.ICollection { Count: 2 },
                    new { count = (model.ItemsSource as System.Collections.ICollection)?.Count });
                if (format == 0)
                {
                    ListViewItem FirstSuggestion() => VisualTreeHelper.GetOpenPopupsForXamlRoot(model.XamlRoot)
                        .Where(popup => popup.IsOpen).SelectMany(popup => Descendants(popup.Child))
                        .OfType<ListView>().FirstOrDefault(list => list.Items.Count == 2)?.ContainerFromIndex(0) as ListViewItem;
                    for (int poll = 0; poll < 80 && FirstSuggestion() is null; poll++) await Task.Delay(25);
                    var choice = FirstSuggestion();
                    var invoke = choice is not null ? new ListViewItemAutomationPeer(choice).GetPattern(PatternInterface.Invoke) as IInvokeProvider : null;
                    invoke?.Invoke();
                    for (int poll = 0; poll < 40 && model.Text != "another-model"; poll++) await Task.Delay(25);
                    Check("selecting a discovered model fills the full model ID", invoke is not null && model.Text == "another-model",
                        new { listOpen = model.IsSuggestionListOpen, realized = choice is not null, invoked = invoke is not null, model.Text });
                }
                model.IsSuggestionListOpen = false;
                model.Text = "another-model";
                Invoke(Find<Button>(root, "将当前模型加入列表"));
                model.Text = "fixture-model";
                await SelectManagerPage(root, "能力设置");
                await SelectManagerPage(root, "API 与认证");
                Check("moving between categories preserves the API draft " + format, Find<PasswordBox>(root, "API Key").Password == FixtureServer.Key);
                await SelectManagerPage(root, "模型");
                Check("moving between categories preserves selected model " + format, model.Text == "fixture-model");
                Invoke(Find<Button>(root, "保存并使用"));
                Check("connection saved without key in JSON " + format, File.Exists(configuration)
                    && !File.ReadAllText(configuration).Contains(FixtureServer.Key, StringComparison.Ordinal));
                Invoke(Find<Button>(root, "测试连接"));
                await Wait(() => Find<Button>(root, "测试连接").IsEnabled);
                Check("connection test invokes selected API " + format, server.Posts > format * 2);

                var assistant = services.Modules.GetExport<IAiAssistantService>();
                assistant.Review(0, 0, 0, "本地联调内容"); await Task.Delay(70);
                var window = shell.OpenWindows.Single(item => item.GetType().Name == "AssistantWindow");
                var assistantRoot = (FrameworkElement)window.Content;
                var question = Find<TextBox>(assistantRoot, "消息内容"); question.Text = "验证接口 " + format;
                Invoke(Find<Button>(assistantRoot, "发送 (Enter)"));
                var serviceField = assistant.GetType().GetField("_activeTurn", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
                await Wait(() => serviceField.GetValue(assistant) is null);
                Check("assistant normal entry uses configured streaming API " + format, server.Streamed >= format + 1);
                Check("assistant uses touch components", Descendants(assistantRoot).OfType<TouchIconButton>().Any());
                window.Close();
            }
            Check("protocols send correct authentication headers", server.AuthenticatedFormats.Count == 4);
            manager.Close();
            manager = await OpenManager(settingsRoot);
            root = (FrameworkElement)manager.Content;
            await SelectManagerPage(root, "API 与认证");
            bool endpointRestored = Find<TextBox>(root, "API 地址").Text == server.Address + "/gateway/v1";
            await SelectManagerPage(root, "模型");
            Check("saved endpoint and model survive reopening manager", endpointRestored && Find<AutoSuggestBox>(root, "模型").Text == "fixture-model");
            await CheckAssistantModelSwitch();
            await SelectManagerPage(root, "模型");
            foreach (int theme in new[] { 1, 2 })
            {
                WindowChrome.ApplyTheme(manager, theme);
                foreach (int width in new[] { 640, 1150 })
                {
                    manager.AppWindow.Resize(new((int)(width * WindowChrome.GetDpiScale(manager)), 720));
                    await Task.Delay(100);
                    Check("model manager controls stay in content bounds " + theme + " " + width,
                        Find<AutoSuggestBox>(root, "模型").ActualWidth > 100 && Find<Button>(root, "保存并使用").ActualWidth > 80);
                    await SaveWindowVisual(manager, $"connections-{theme}-{width}.png");
                }
            }
            settings.SelectCategory("实验性设置"); await Task.Delay(80);
            root = (FrameworkElement)settings.Content;
            Check("legacy experimental entry opens plugin settings", Descendants(root).OfType<WindowWorkspace>().Single().SelectedPage == "屏幕内容跟随");
            var follow = Find<ToggleSwitch>(root, "启用屏幕内容跟随（实验性）");
            follow.IsOn = true;
            Check("plugin follow controls persist and enable dependencies", services.Store.Load().Experimental.ScreenContentTracking
                && Find<ToggleSwitch>(root, "批注跟随正文滚动").IsEnabled);
            follow.IsOn = false;
            settings.SelectCategory("AI 助手");
            services.Modules.Invoke<IAiAssistantService>(_ => throw new InvalidOperationException("diagnostic plugin failure"));
            await Task.Delay(120);
            root = (FrameworkElement)settings.Content;
            Check("assistant failure removes only its settings page", !services.ModuleSettings.Pages.Any(page => page.Name == "AI 助手")
                && services.ModuleSettings.Pages.Any(page => page.Name == "屏幕内容跟随"));
            Check("assistant failure clears sidebar and search", !Descendants(root).OfType<NavigationViewItem>().Any(item => item.Content?.ToString() == "AI 助手")
                && !settings.SearchSettings("API 连接与模型").Any() && !settings.SearchSettings("AI 存档命名与描述").Any());
            Check("assistant failure closes the manager and returns to an available settings page", !shell.OpenWindows.Contains(manager)
                && Descendants(root).OfType<WindowWorkspace>().Single().SelectedPage is { } page && page != "AI 助手");
        }
        catch (Exception error) { Check("AI connection regression exception", false, error.ToString()); }
        finally
        {
            settings?.Close();
            if (manager is not null && shell.OpenWindows.Contains(manager)) manager.Close();
            if (File.Exists(configuration))
            {
                using var json = JsonDocument.Parse(File.ReadAllText(configuration));
                foreach (var connection in json.RootElement.GetProperty("Connections").EnumerateArray())
                {
                    try { var vault = new PasswordVault(); vault.Remove(vault.Retrieve("InkCanvas.AiConnections", connection.GetProperty("Id").GetString())); }
                    catch (Exception) { }
                }
            }
            await File.WriteAllTextAsync(Path.Combine(directory, "ai-connections.json"), JsonSerializer.Serialize(checks, new JsonSerializerOptions { WriteIndented = true }));
            shell.Dispose(); Application.Current.Exit();
        }
        void Check(string check, bool passed, object detail = null)
        {
            if (!passed) Environment.ExitCode = 1;
            checks.Add(new { check, passed, detail });
        }

        async Task CheckAssistantModelSwitch()
        {
            var assistant = services.Modules.GetExport<IAiAssistantService>();
            assistant.Open();
            var window = shell.OpenWindows.Single(item => item.GetType().Name == "AssistantWindow");
            try
            {
                await Task.Delay(100);
                var picker = Find<DropDownButton>(window.Content, "选择 AI 模型");
                var flyout = (Flyout)picker.Flyout;
                flyout.ShowAt(picker);
                var content = (FrameworkElement)flyout.Content;
                var search = Find<TextBox>(content, "搜索已保存模型");
                var list = Find<ListView>(content, "已保存的 AI 模型");
                await Wait(() => list.ContainerFromIndex(0) is ListViewItem);
                search.Text = "测试连接 0";
                await Wait(() => list.Items.Count == 2);
                await Wait(() => list.ContainerFromIndex(0) is ListViewItem);
                Check("assistant can search two models sharing one connection", list.Items.Count == 2);
                var item = (ListViewItem)list.ContainerFromIndex(0);
                ((IInvokeProvider)new ListViewItemAutomationPeer(item).GetPattern(PatternInterface.Invoke)).Invoke();
                await Wait(() => AutomationProperties.GetItemStatus(picker).Contains("another-model", StringComparison.Ordinal));
                Check("assistant switches model and provider without reopening", AutomationProperties.GetItemStatus(picker).Contains("测试连接 0"));
                int streamed = server.Streamed;
                Find<TextBox>(window.Content, "消息内容").Text = "验证窗口内切换的模型";
                Invoke(Find<Button>(window.Content, "发送 (Enter)"));
                await Wait(() => server.Streamed > streamed);
                Check("next assistant request uses the selected model and endpoint", server.LastStreamedModel == "another-model" && server.LastStreamedFormat == 0);
                using (var state = JsonDocument.Parse(File.ReadAllText(configuration)))
                {
                    var activeId = state.RootElement.GetProperty("ActiveId").GetString();
                    var active = state.RootElement.GetProperty("Connections").EnumerateArray().Single(entry => entry.GetProperty("Id").GetString() == activeId);
                    Check("window selection persists with both saved models", active.GetProperty("Model").GetString() == "another-model"
                        && active.GetProperty("SavedModels").GetArrayLength() == 2);
                }

                flyout.ShowAt(picker);
                await Task.Delay(80);
                Invoke(Find<Button>(content, "添加或管理模型"));
                var opened = shell.OpenWindows.Single(item => item.Title == "供应商与模型管理");
                Check("assistant and settings reuse the separate supplier manager", ReferenceEquals(opened, manager));
                await SelectManagerPage(opened.Content, "供应商");
                Invoke(Find<Button>(opened.Content, "使用自定义 API 地址"));
                await SelectManagerPage(opened.Content, "API 与认证");
                Find<TextBox>(opened.Content, "API 地址").Text = server.Address + "/gateway/v1";
                Find<PasswordBox>(opened.Content, "API Key").Password = FixtureServer.Key;
                await SelectManagerPage(opened.Content, "模型");
                Find<AutoSuggestBox>(opened.Content, "模型").Text = "manual-model";
                Invoke(Find<Button>(opened.Content, "保存并使用"));
                Check("assistant can add and activate a manually entered model without visiting settings",
                    AutomationProperties.GetItemStatus(picker).Contains("manual-model", StringComparison.Ordinal));
            }
            finally { window.Close(); }
        }

        async Task<Window> OpenManager(FrameworkElement entry)
        {
            Invoke(Find<Button>(entry, "管理供应商与模型"));
            await Wait(() => shell.OpenWindows.Any(item => item.Title == "供应商与模型管理"));
            await Task.Delay(100);
            return shell.OpenWindows.Single(item => item.Title == "供应商与模型管理");
        }

        async Task SaveWindowVisual(Window window, string name)
        {
            var frame = (WindowFrame)window.Content;
            var background = frame.Background;
            frame.Background = new SolidColorBrush(frame.ActualTheme == ElementTheme.Dark
                ? Microsoft.UI.Colors.Black : Microsoft.UI.Colors.WhiteSmoke);
            try { await BoardWindowRegression.SaveVisual(frame, Path.Combine(directory, name)); }
            finally { frame.Background = background; }
        }
    }

    private static async Task SelectManagerPage(UIElement root, string page)
    {
        var navigation = Descendants(root).OfType<NavigationView>().Single();
        navigation.SelectedItem = navigation.MenuItems.OfType<NavigationViewItem>().Single(item => Equals(item.Content, page));
        await Task.Delay(80);
    }

    private static async Task Wait(Func<bool> condition)
    {
        for (int poll = 0; poll < 300; poll++) { if (condition()) return; await Task.Delay(20); }
        throw new TimeoutException("AI settings operation timed out.");
    }
    private static T Find<T>(DependencyObject root, string name) where T : DependencyObject
        => Descendants(root).OfType<T>().SingleOrDefault(item => AutomationProperties.GetName(item) == name)
            ?? throw new InvalidOperationException($"Control '{name}' ({typeof(T).Name}) is missing.");
    private static void Invoke(Button button) => ((IInvokeProvider)new ButtonAutomationPeer(button).GetPattern(PatternInterface.Invoke)).Invoke();
    private static IEnumerable<DependencyObject> Descendants(DependencyObject root)
    {
        if (root is null) yield break;
        yield return root;
        for (int index = 0; index < VisualTreeHelper.GetChildrenCount(root); index++)
            foreach (var child in Descendants(VisualTreeHelper.GetChild(root, index))) yield return child;
    }

    private sealed class FixtureServer : IDisposable
    {
        public const string Key = "inkcanvas-local-fixture-key";
        private readonly HttpListener _listener = new();
        public string Address { get; }
        public int Posts, Streamed, ModelRequests;
        public string LastStreamedModel;
        public int LastStreamedFormat;
        public HashSet<int> AuthenticatedFormats { get; } = new();
        public FixtureServer()
        {
            var port = new TcpListener(IPAddress.Loopback, 0); port.Start(); int number = ((IPEndPoint)port.LocalEndpoint).Port; port.Stop();
            Address = "http://127.0.0.1:" + number;
            _listener.Prefixes.Add(Address + "/"); _listener.Start(); _ = Run();
        }
        private async Task Run()
        {
            try
            {
                while (_listener.IsListening)
                {
                    var context = await _listener.GetContextAsync();
                    string path = context.Request.Url.AbsolutePath;
                    string reply;
                    if (context.Request.HttpMethod == "GET")
                    {
                        ModelRequests++;
                        reply = "{\"data\":[{\"id\":\"fixture-model\"},{\"id\":\"another-model\"}]}";
                    }
                    else
                    {
                        Posts++;
                        using var reader = new StreamReader(context.Request.InputStream);
                        using var json = JsonDocument.Parse(await reader.ReadToEndAsync());
                        int format = path.EndsWith("responses", StringComparison.Ordinal) ? 1 : path.EndsWith("messages", StringComparison.Ordinal) ? 2
                            : path.Contains("GenerateContent", StringComparison.OrdinalIgnoreCase) ? 3 : 0;
                        string header = context.Request.Headers[format == 2 ? "x-api-key" : format == 3 ? "x-goog-api-key" : "Authorization"];
                        if (header == (format < 2 ? "Bearer " : "") + Key) AuthenticatedFormats.Add(format);
                        bool streaming = json.RootElement.TryGetProperty("stream", out var stream) && stream.ValueKind == JsonValueKind.True
                            || path.Contains("streamGenerateContent", StringComparison.Ordinal);
                        string answer = "连接成功";
                        object packet = format switch
                        {
                            1 => streaming ? new { type = "response.output_text.delta", delta = answer } : new { output_text = answer },
                            2 => streaming ? new { type = "content_block_delta", delta = new { type = "text_delta", text = answer } }
                                : new { content = new[] { new { type = "text", text = answer } } },
                            3 => new { candidates = new[] { new { content = new { parts = new[] { new { text = answer } } } } } },
                            _ => streaming ? new { choices = new[] { new { delta = new { content = answer } } } }
                                : new { choices = new[] { new { message = new { content = answer } } } },
                        };
                        reply = JsonSerializer.Serialize(packet);
                        if (streaming)
                        {
                            LastStreamedModel = json.RootElement.TryGetProperty("model", out var model) ? model.GetString() : "";
                            LastStreamedFormat = format;
                            Streamed++;
                            string start = format == 2 ? "data: {\"type\":\"content_block_start\",\"index\":0,\"content_block\":{\"type\":\"text\",\"text\":\"\"}}\n\n" : "";
                            if (format == 2) reply = reply.Insert(1, "\"index\":0,");
                            reply = start + "data: " + reply + "\n\ndata: [DONE]\n\n";
                            context.Response.ContentType = "text/event-stream";
                        }
                    }
                    context.Response.ContentType ??= "application/json";
                    byte[] bytes = Encoding.UTF8.GetBytes(reply); context.Response.ContentLength64 = bytes.Length;
                    await context.Response.OutputStream.WriteAsync(bytes); context.Response.Close();
                }
            }
            catch (Exception) when (!_listener.IsListening) { }
        }
        public void Dispose() => _listener.Close();
    }
}
