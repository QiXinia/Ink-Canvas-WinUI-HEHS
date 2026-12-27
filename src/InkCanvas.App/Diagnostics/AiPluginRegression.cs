using System.Net;
using System.Net.Sockets;
using System.Reflection;
using System.Runtime.InteropServices.WindowsRuntime;
using System.Text;
using System.Text.Json;
using InkCanvas.App.Services;
using InkCanvas.Controls.Controls;
using InkCanvas.Host.Contracts;
using InkCanvas.Platform.System;
using Microsoft.UI.Composition.SystemBackdrops;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Automation.Provider;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Documents;
using Microsoft.UI.Xaml.Media;

namespace InkCanvas.App.Diagnostics;

internal static class AiPluginRegression
{
    public static async Task Run(string directory)
    {
        Directory.CreateDirectory(directory);
        var checks = new List<object>();
        using var trace = new StreamWriter(Path.Combine(directory, "ai-plugin-progress.log")) { AutoFlush = true };
        using var server = new FixtureServer();
        using var scratch = new DiagnosticWorkspace();
        string settingsDirectory = scratch.Settings;
        string connectionDirectory = Path.Combine(settingsDirectory, "PluginData", "inkcanvas.ai-assistant", "Documents", "Connections");
        Directory.CreateDirectory(connectionDirectory);
        string id = Guid.NewGuid().ToString("N");
        await File.WriteAllTextAsync(Path.Combine(connectionDirectory, "connections.json"), JsonSerializer.Serialize(new
        { ActiveId = id, Connections = new[] { new { Id = id, Name = "本机验收", BaseUrl = server.Address, Model = "fixture", Format = "ChatCompletions", Reasoning = "unsupported" } } }));
        using var services = new AppServices(settingsDirectory);
        services.Settings.Startup.IsAutoUpdate = false; services.Settings.PowerPoint.PowerPointSupport = false;
        bool disabled = Environment.GetCommandLineArgs().Contains("--without-ai");
        if (disabled) services.ExtensionPreferences.DisabledModules.Add("inkcanvas.ai-assistant");
        using var shell = new ShellController(services); shell.Start(); shell.StartInClickThrough();
        try
        {
            var assistant = services.Modules.GetExport<IAiAssistantService>();
            Check("optional plugin availability", (assistant is not null) == !disabled);
            shell.OpenAiAssistant();
            if (disabled)
            {
                Check("disabled plugin opens no conversation window", !shell.OpenWindows.Any(window => window.GetType().Name == "AssistantWindow"));
                Check("disabled plugin assembly stays unloaded", !AppDomain.CurrentDomain.GetAssemblies().Any(assembly => assembly.GetName().Name == "InkCanvas.Modules.AiAssistant"));
                return;
            }
            await Task.Delay(150);
            var window = shell.OpenWindows.Single(window => window.GetType().Name == "AssistantWindow");
            var frame = (WindowFrame)window.Content;
            var material = window.SystemBackdrop;
            Check("native assistant frame uses Mica", window.Title == "AI 助手" && material is MicaBackdrop { Kind: MicaKind.Base });
            Check("empty chat makes no inference request", server.Posts == 0);
            await Wait(() => Conversation(frame).ItemsPanelRoot is not null);
            Check("virtual list is the scroll owner", Conversation(frame).ItemsPanelRoot is ItemsStackPanel);
            Check("removed solve controls and notices", !Descendants(frame).OfType<Button>().Any(button => new[] { "贴回白板", "讲解方式", "Agent 能力" }.Contains(AutomationProperties.GetName(button)))
                && !Descendants(frame).OfType<InfoBar>().Any());
            var input = Descendants(frame).OfType<TextBox>().Single(text => AutomationProperties.GetName(text) == "消息内容");
            await CheckWindowModes(window, frame, input);
            shell.ToggleBoard();
            await SelectWindowAction(frame, "停靠左侧");
            var boardWindow = shell.MainBoardWindow;
            var canvasBounds = WindowChrome.GetClientBounds(WindowChrome.GetHwnd(boardWindow));
            var dock = WindowBounds(window);
            if (boardWindow.AppWindow.Presenter.Kind == AppWindowPresenterKind.FullScreen)
                Check("full-screen board docking uses the whole canvas height", dock.X >= canvasBounds.X
                    && dock.X - canvasBounds.X <= 24 * WindowChrome.GetDpiScale(window)
                    && dock.Y - canvasBounds.Y <= 24 * WindowChrome.GetDpiScale(window)
                    && canvasBounds.Y + canvasBounds.Height - dock.Y - dock.Height <= 24 * WindowChrome.GetDpiScale(window));
            input.Text = "请增加一页并整理备课建议";
            Invoke(FindButton(frame, "发送 (Enter)"));
            await Wait(() => LastTurn(window)?.GetType().GetProperty("State")?.GetValue(LastTurn(window)) as string == "done");
            Check("built-in agent executes native tool and continues", services.Board.PageCount == 2 && server.ToolResults > 0 && Answer(window).Contains("备课建议", StringComparison.Ordinal));
            Check("context retry reuses the write when the provider repeats its call ID", server.ContextRejections == 1 && server.ReplayedWrite && services.Board.PageCount == 2);
            Check("model receives teacher prompt and history", server.TeacherPrompt);
            Check("copy is available without paste", Descendants(frame).OfType<Button>().Any(button => AutomationProperties.GetName(button) == "复制回答"));
            await Wait(() => ToolHistory(frame) is not null);
            var tools = ToolHistory(frame);
            var completedTurn = LastTurn(window);
            var historyExpansion = completedTurn.GetType().GetProperty("ToolHistoryExpanded", BindingFlags.Instance | BindingFlags.NonPublic);
            tools.IsExpanded = true;
            await Wait(() => Equals(historyExpansion.GetValue(completedTurn), true)
                && Descendants(tools).OfType<TextBlock>().Any(text => text.Text.StartsWith("完成 · 管理白板页面", StringComparison.Ordinal)));
            // Switch through the normal conversation binding to release and realize the virtual card again.
            var originalWorkspace = window.GetType().GetField("_workspace", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(window);
            var bindWorkspace = window.GetType().GetMethod("SetWorkspace");
            bindWorkspace.Invoke(window, [Activator.CreateInstance(originalWorkspace.GetType())]);
            await Wait(() => Conversation(frame).Items.Count == 0);
            bool savedWhileHidden = Equals(historyExpansion.GetValue(completedTurn), true);
            bindWorkspace.Invoke(window, [originalWorkspace]);
            var conversation = Conversation(frame);
            await Wait(() => conversation.ContainerFromItem(completedTurn) is ListViewItem);
            await Task.Delay(120);
            var container = conversation.ContainerFromItem(completedTurn);
            var restoredTools = Descendants(container).OfType<Expander>().Single();
            checks.Add(new { check = "completed tool log stays expanded when its conversation card is realized again",
                passed = restoredTools.IsExpanded && Equals(restoredTools.Header, "工具记录 · 完成 1 项"),
                savedWhileHidden, restoredTools.IsExpanded, restoredTools.Header,
                modelExpanded = historyExpansion.GetValue(completedTurn), reused = ReferenceEquals(restoredTools, tools) });
            string textPath = Path.Combine(directory, "lesson.txt"); await File.WriteAllTextAsync(textPath, "七年级课堂材料——分组讨论与形成性评价");
            var assembly = window.GetType().Assembly;
            var attachmentType = assembly.GetType("InkCanvas.Modules.AiAssistant.AssistantAttachment");
            var file = Activator.CreateInstance(attachmentType); attachmentType.GetProperty("Path").SetValue(file, textPath);
            window.GetType().GetMethod("AddAttachment").Invoke(window, new[] { file });
            var png = await Features.Board.BoardPreview.RenderAsync(services.Board);
            var task = (Task)assembly.GetType("InkCanvas.Modules.AiAssistant.AssistantAttachments").GetMethod("FromImageAsync").Invoke(null, new object[] { png, "课堂图片" });
            await task;
            var image = task.GetType().GetProperty("Result").GetValue(task);
            window.GetType().GetMethod("AddAttachment").Invoke(window, new[] { image });
            input.Text = "参考附件生成活动安排"; Invoke(FindButton(frame, "发送 (Enter)"));
            await Wait(() => State(window) == "done");
            Check("image compressed and text file read", server.ImageReceived && server.FileTextReceived
                && ((string)attachmentType.GetProperty("Image").GetValue(image)).StartsWith("data:image/jpeg;base64,", StringComparison.Ordinal));
            input.Text = "继续细化刚才的活动安排";
            Invoke(FindButton(frame, "发送 (Enter)"));
            await Wait(() => State(window) == "done");
            Check("follow-up keeps attachment references without resending old media", !server.LastHadImage && !server.LastHadFileText);
            var compactBounds = WindowBounds(window);
            double dpi = WindowChrome.GetDpiScale(window);
            window.AppWindow.ResizeClient(new((int)(1100 * dpi), (int)(700 * dpi)));
            await Wait(() => HistoryPane(frame)?.Visibility == Visibility.Visible);
            var history = Descendants(frame).OfType<ListView>().Single(view => AutomationProperties.GetName(view) == "侧栏对话列表");
            var search = Descendants(frame).OfType<TextBox>().Single(box => AutomationProperties.GetName(box) == "搜索对话标题");
            input.Text = "保留的会话草稿";
            Invoke(FindButton(frame, "新建对话")); await Task.Delay(70);
            Check("new chat from wide sidebar has independent empty history", Conversation(frame).Items.Count == 0);
            input.Text = "请生成本周教学计划"; Invoke(FindButton(frame, "发送 (Enter)")); await Wait(() => State(window) == "done");
            var chats = Descendants(frame).OfType<ComboBox>().Single(combo => AutomationProperties.GetName(combo) == "对话历史");
            Check("history includes multiple chats", chats.Items.Count == 2 && history.Items.Count == 2);
            Check("wide sidebar shares selection with compact history", chats.Visibility == Visibility.Collapsed
                && history.SelectedItem?.ToString() == chats.SelectedItem?.ToString()
                && history.ItemsPanelRoot is ItemsStackPanel);
            search.Text = "没有匹配的标题";
            await Wait(() => history.Items.Count == 0);
            Check("title search keeps active chat when there are no matches", history.Items.Count == 0 && Conversation(frame).Items.Count == 1);
            search.Text = "备课建议";
            await Wait(() => history.Items.Count == 1);
            history.SelectedIndex = 0;
            await Wait(() => Conversation(frame).Items.Count == 3);
            Check("choosing a search result restores its history and draft", Conversation(frame).Items.Count == 3
                && input.Text == "保留的会话草稿");
            search.Text = "";
            Invoke(FindButton(frame, "收起对话侧栏")); await Task.Delay(50);
            Check("wide sidebar hides independently of the assistant window", window.AppWindow.IsVisible
                && HistoryPane(frame).Visibility == Visibility.Collapsed && input.Text == "保留的会话草稿");
            Invoke(FindButton(frame, "展开对话侧栏")); await Task.Delay(50);
            Check("reopening sidebar highlights the active chat", HistoryPane(frame).Visibility == Visibility.Visible
                && history.SelectedItem?.ToString() == chats.SelectedItem?.ToString());
            var wideSidebar = HistoryPane(frame);
            var initialColor = ((SolidColorBrush)wideSidebar.Background).Color;
            int initialTheme = services.Settings.Appearance.Theme;
            try
            {
                await SaveWidePreview(frame.ActualTheme == ElementTheme.Dark, "assistant-wide.png");
                bool initialDark = frame.ActualTheme == ElementTheme.Dark;
                services.Settings.Appearance.Theme = initialDark ? 1 : 2;
                services.ApplySettings();
                var expected = initialDark ? ElementTheme.Light : ElementTheme.Dark;
                await Wait(() => wideSidebar.ActualTheme == expected);
                Check("wide sidebar follows the theme without replacing Mica", ReferenceEquals(window.SystemBackdrop, material)
                    && wideSidebar.Background is SolidColorBrush sidebarFill && sidebarFill.Color != initialColor);
                await SaveWidePreview(expected == ElementTheme.Dark, "assistant-wide-other-theme.png");
            }
            finally
            {
                services.Settings.Appearance.Theme = initialTheme;
                services.ApplySettings();
            }
            window.AppWindow.MoveAndResize(new(compactBounds.X, compactBounds.Y, compactBounds.Width, compactBounds.Height));
            await Wait(() => chats.Visibility == Visibility.Visible);
            Check("compact layout preserves active chat, history and draft", HistoryPane(frame).Visibility == Visibility.Collapsed
                && Conversation(frame).Items.Count == 3 && input.Text == "保留的会话草稿");
            chats.SelectedIndex = 0; await Task.Delay(60);
            Check("compact history switches to the recent chat", Conversation(frame).Items.Count == 1);
            chats.SelectedIndex = 1; await Task.Delay(60);
            Check("switching restores earlier chat", Conversation(frame).Items.Count == 3);

            async Task SaveWidePreview(bool dark, string name)
            {
                await Task.Delay(120);
                var previous = frame.Background;
                frame.Background = new SolidColorBrush(dark ? Windows.UI.Color.FromArgb(255, 32, 32, 32) : Microsoft.UI.Colors.WhiteSmoke);
                try { await BoardWindowRegression.SaveVisual(frame, Path.Combine(directory, name)); }
                finally { frame.Background = previous; }
            }
            var composer = (Border)((FrameworkElement)input.Parent).Parent;
            var modelPicker = Descendants(frame).OfType<DropDownButton>().Single(button => AutomationProperties.GetName(button) == "选择 AI 模型");
            var model = (TextBlock)modelPicker.Content;
            Windows.UI.Color? lightComposer = null;
            foreach (int theme in new[] { 1, 2 })
            {
                services.Settings.Appearance.Theme = theme;
                services.ApplySettings(); await Task.Delay(70);
                var expectedTheme = theme == 1 ? ElementTheme.Light : ElementTheme.Dark;
                Check("open assistant follows settings without replacing Mica " + theme,
                    ReferenceEquals(material, window.SystemBackdrop) && frame.ActualTheme == expectedTheme
                    && frame.Header.ActualTheme == expectedTheme && input.ActualTheme == expectedTheme);
                Check("title and conversation expose Mica " + theme, IsTransparent(frame.Background)
                    && IsTransparent(frame.Header.Background) && IsTransparent(frame.Children.OfType<Grid>().Single().Background)
                    && IsTransparent(Conversation(frame).Background));
                var fill = (composer.Background as SolidColorBrush)?.Color;
                if (theme == 1) lightComposer = fill;
                Check("composer uses the theme card layer over Mica " + theme,
                    fill is { A: > 0 and < 255 } && (theme == 1 || fill != lightComposer)
                    && composer.BorderBrush is SolidColorBrush { Color.A: > 0 } && IsTransparent(input.Background));
                Check("model text stays legible against Mica " + theme, model.Foreground is SolidColorBrush foreground
                    && foreground.Color.A > 0 && (theme == 1 ? foreground.Color.R < 128 : foreground.Color.R > 128));
                window.AppWindow.Resize(new((int)(380 * WindowChrome.GetDpiScale(window)), (int)(760 * WindowChrome.GetDpiScale(window))));
                await Task.Delay(70);
                var background = frame.Background; frame.Background = new SolidColorBrush(theme == 1 ? Microsoft.UI.Colors.WhiteSmoke : Windows.UI.Color.FromArgb(255, 32, 32, 32));
                try { await BoardWindowRegression.SaveVisual(frame, Path.Combine(directory, "assistant-" + theme + ".png")); }
                finally { frame.Background = background; }
                Check("touch composer fits theme " + theme, new[] { "添加图片或文件", "引用当前工作区", "发送 (Enter)", "思考设置" }.All(name =>
                {
                    var button = FindButton(frame, name); var bounds = button.TransformToVisual(frame).TransformBounds(new(0, 0, button.ActualWidth, button.ActualHeight));
                    return button.ActualWidth >= 39 && bounds.Left >= 0 && bounds.Right <= frame.ActualWidth + 1;
                }));
            }
            services.Settings.Appearance.Theme = 0;
            services.ApplySettings(); await Task.Delay(70);
            Check("assistant can return to following the system theme", frame.RequestedTheme == ElementTheme.Default
                && frame.ActualTheme == (Application.Current.RequestedTheme == ApplicationTheme.Dark ? ElementTheme.Dark : ElementTheme.Light));
            string boardPath = Path.Combine(directory, "assistant.icink");
            await services.Board.SaveBoardAsync(boardPath);
            using (var json = JsonDocument.Parse(services.Board.ReadExtension("inkcanvas.ai-assistant")))
            {
                Check("one board contains every conversation", json.RootElement.GetProperty("Chats").GetArrayLength() == 2);
                var attachment = json.RootElement.GetProperty("Chats")[0].GetProperty("Turns")[1].GetProperty("Attachments")[0];
                Check("file attachment stores path only", attachment.GetProperty("Path").GetString() == textPath && attachment.GetProperty("Image").GetString() == "");
            }
            window.Close();
            await services.Board.LoadBoardAsync(boardPath); assistant.Open(); await Task.Delay(100);
            window = shell.OpenWindows.Single(window => window.GetType().Name == "AssistantWindow"); frame = (WindowFrame)window.Content;
            Check("reopening board restores history", Descendants(frame).OfType<ComboBox>().Single(combo => AutomationProperties.GetName(combo) == "对话历史").Items.Count == 2);
            input = Descendants(frame).OfType<TextBox>().Single(text => AutomationProperties.GetName(text) == "消息内容");
            server.RejectExtendedNext = true;
            input.Text = "测试附件回退"; Invoke(FindButton(frame, "发送 (Enter)")); await Wait(() => State(window) == "done");
            var fallbackTurn = LastTurn(window);
            Check("unsupported multimodal request falls back visibly", server.Fallbacks == 1
                && !string.IsNullOrEmpty((string)fallbackTurn.GetType().GetProperty("Fallback").GetValue(fallbackTurn)));
            server.DelayNext = true; int posts = server.Posts;
            input.Text = "生成长一点的课堂讨论"; Invoke(FindButton(frame, "发送 (Enter)")); await Wait(() => server.Posts > posts);
            Invoke(FindButton(frame, "停止生成")); await Wait(() => State(window) == "stopped");
            Check("stop cancels the active turn", State(window) == "stopped");
            var behavior = (StackPanel)assistant.GetType().GetMethod("CreateBehaviorSettingsView").Invoke(assistant, null);
            behavior.Children.OfType<ToggleSwitch>().Single().IsOn = false; await Task.Delay(30);
            input.Text = "继续整理教学计划"; Invoke(FindButton(frame, "发送 (Enter)")); await Wait(() => State(window) == "done");
            Check("plugin setting disables tool declarations", !server.LastHadTools);
            var thinkingButton = FindButton(frame, "思考设置"); thinkingButton.Flyout.ShowAt(thinkingButton); await Task.Delay(60);
            var popup = VisualTreeHelper.GetOpenPopupsForXamlRoot(frame.XamlRoot).Single(popup => Descendants(popup.Child).OfType<ToggleSwitch>().Any());
            var effort = Descendants(popup.Child).OfType<ComboBox>().Single();
            Check("thinking supports three strengths with high default", effort.Items.Count == 3 && effort.SelectedIndex == 1
                && Descendants(popup.Child).OfType<ToggleSwitch>().Single().IsOn);
            thinkingButton.Flyout.Hide();
            // Populate through the public workspace model to exercise recycling with a long history.
            var workspace = window.GetType().GetField("_workspace", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(window);
            var chat = workspace.GetType().GetProperty("Active").GetValue(workspace);
            var turns = (System.Collections.IList)chat.GetType().GetProperty("Turns").GetValue(chat);
            var turnType = assembly.GetType("InkCanvas.Modules.AiAssistant.AssistantChatTurn");
            for (int index = 0; index < 300; index++)
            {
                var turn = Activator.CreateInstance(turnType); turnType.GetProperty("Question").SetValue(turn, "课堂讨论 " + index);
                turnType.GetProperty("Answer").SetValue(turn, string.Concat(Enumerable.Repeat("围绕目标设计活动，并记录课堂反馈。", 36))); turnType.GetProperty("State").SetValue(turn, "done"); turns.Add(turn);
            }
            window.GetType().GetMethod("SetWorkspace").Invoke(window, new[] { workspace }); await Task.Delay(250);
            var list = Conversation(frame);
            Check("long history realizes a bounded number of cards", list.Items.Count > 300 && Descendants(list).Count(item => item.GetType().Name == "AssistantChatCard") < 50);
            list.ScrollIntoView(list.Items[0]); await Task.Delay(100); list.ScrollIntoView(list.Items[^1]); await Task.Delay(100);
            Check("recycled cards display the latest record", Descendants(list).OfType<TextBlock>().Any(text => text.Text == "课堂讨论 299"));
            behavior.Children.OfType<ToggleSwitch>().Single().IsOn = true;
            int before = turns.Count;
            input.Text = "依据历史安排下一节课"; Invoke(FindButton(frame, "发送 (Enter)")); await Wait(() => State(window) == "done");
            Check("automatic compaction preserves full visible history", (int)chat.GetType().GetProperty("SummarizedTurns").GetValue(chat) > 0
                && turns.Count == before + 1 && server.Compactions > 0);
            using (var toolRegistration = services.AssistantTools.Register(new("diagnostic_context_data", "读取诊断上下文资料", AssistantPlugin.EmptyParameters)
                { ReadOnly = true }, (_, token) => { token.ThrowIfCancellationRequested(); return Task.FromResult(new AssistantToolResult(new string('文', 14000))); }))
            {
                server.ToolLoopRemaining = 28;
                input.Text = "读取多批资料并继续完成教学计划"; Invoke(FindButton(frame, "发送 (Enter)")); await Wait(() => State(window) == "done");
                var toolTurn = LastTurn(window);
                var toolRecords = (System.Collections.IList)toolTurn.GetType().GetProperty("Tools").GetValue(toolTurn);
                Check("running agent compacts completed tool exchanges and continues", toolRecords.Count == 28
                    && (int)toolTurn.GetType().GetProperty("SummarizedTools").GetValue(toolTurn) > 0
                    && !string.IsNullOrEmpty((string)toolTurn.GetType().GetProperty("ToolSummary").GetValue(toolTurn)));
                Check("tool compaction retains original results", toolRecords.Cast<object>().All(record => ((string)record.GetType().GetProperty("Result").GetValue(record)).Length == 14000));
            }
            await CheckRichAnswer(window, frame, input);
            await CheckVisualContext(assistant, window, frame, input);
            await CheckOpenedBoardToolHistory(window, frame, input, boardPath);
            window.Close();
            services.Modules.Invoke<IAiAssistantService>(_ => throw new InvalidOperationException("diagnostic stop"));
            var withoutPlugin = new Features.Board.BoardService();
            try
            {
                await withoutPlugin.LoadBoardAsync(boardPath); await withoutPlugin.SaveBoardAsync(Path.Combine(directory, "without-plugin.icink"));
                Check("board round-trips with AI plugin stopped", withoutPlugin.PageCount == 2 && withoutPlugin.ReadExtension("inkcanvas.ai-assistant") is { Length: > 0 });
            }
            finally { foreach (var page in withoutPlugin.Pages) page.Dispose(); }

            // Exercise the same archive and whiteboard teardown as a teacher
            // returning to annotation after the optional module has stopped.
            bool closed = await boardWindow.CloseWithArchiveAsync().WaitAsync(TimeSpan.FromSeconds(20));
            await services.AutoSave.WaitForPendingAsync().WaitAsync(TimeSpan.FromSeconds(20));
            Check("closing the whiteboard after stopping the assistant drains pending ink",
                closed && shell.MainBoardWindow is null && !shell.OpenWindows.Contains(boardWindow));
        }
        catch (Exception exception)
        {
            Environment.ExitCode = 1;
            var failedWindow = shell.OpenWindows.FirstOrDefault(window => window.GetType().Name == "AssistantWindow");
            var turn = failedWindow is null ? null : LastTurn(failedWindow);
            checks.Add(new { check = "AI assistant integration", passed = false, detail = exception.ToString(), posts = server.Posts,
                state = turn?.GetType().GetProperty("State").GetValue(turn), error = turn?.GetType().GetProperty("Error").GetValue(turn) });
        }
        finally
        {
            await File.WriteAllTextAsync(Path.Combine(directory, "ai-plugin.json"), JsonSerializer.Serialize(checks, new JsonSerializerOptions { WriteIndented = true }));
            shell.Dispose(); Application.Current.Exit();
        }
        void Check(string name, bool passed)
        {
            trace.WriteLine(passed ? name : "FAIL " + name);
            if (!passed) Environment.ExitCode = 1;
            checks.Add(new { check = name, passed });
        }

        async Task CheckVisualContext(IAiAssistantService assistant, Window window, WindowFrame frame, TextBox input)
        {
            await NewChat();
            services.Board.AddNativeBoardObjects(new[] { new Features.Board.AiObjects.BoardTextObject
            {
                Content = "NativeTeachingTextFixture", Width = 280, Height = 48, Left = 120, Top = 100,
            } }, Array.Empty<Features.Board.AiObjects.BoardFormulaObject>(), "材料读取验收");
            Invoke(FindButton(frame, "引用当前工作区"));
            await Wait(() => Descendants(frame).OfType<TextBlock>().Any(text => text.Text.StartsWith("引用 · 白板", StringComparison.Ordinal)));
            server.VisualRound = 1;
            input.Text = "总结当前白板文字并根据需要核对版式";
            Invoke(FindButton(frame, "发送 (Enter)"));
            await Wait(() => State(window) == "done" && server.VisualRound == 0);
            Check("board reference begins with only metadata and its read tool", server.VisualRequests.Count == 4
                && server.VisualRequests[0] is { HasImage: false, HasReferenceTool: true, HasNativeText: false });
            Check("visual context returns native text before the model requests an image", server.VisualRequests[1] is { HasImage: false, HasNativeText: true });
            Check("visual tool image is sent once and dropped from later requests", server.VisualRequests[2].HasImage && !server.VisualRequests[3].HasImage);
            var boardTurn = LastTurn(window);
            var boardAttachments = (System.Collections.IList)boardTurn.GetType().GetProperty("Attachments").GetValue(boardTurn);
            Check("visual reference and fetched image are kept separate", boardAttachments.Count == 2
                && (bool)boardAttachments[0].GetType().GetProperty("IsVisualReference").GetValue(boardAttachments[0])
                && (bool)boardAttachments[1].GetType().GetProperty("IsImage").GetValue(boardAttachments[1]));

            await NewChat();
            // Exercise the public failure path even on desktops where screen capture is unavailable.
            await assistant.OpenRegionAsync(new ScreenRect(0, 0, 0, 0));
            bool HasReference() => Descendants(frame).OfType<TextBlock>()
                .Any(label => label.Text.StartsWith("引用 · ", StringComparison.Ordinal));
            var captureError = Core.Localization.Loc.T("modules.ai.visualContext.screenshotFailed");
            Check("an empty capture warns the teacher without adding a visual reference", !HasReference()
                && Descendants(frame).OfType<TextBlock>().Any(label => label.Text == captureError && label.Visibility == Visibility.Visible));

            // Freeze a known board image instead of reading other windows on the test desktop.
            // Use the plugin's normal capture completion, chat identity and tool request paths.
            var openCaptured = assistant.GetType().GetMethod("OpenCapturedRegionAsync", BindingFlags.Instance | BindingFlags.NonPublic);
            Task OpenFrozen(Func<Task<byte[]>> capture) => (Task)openCaptured.Invoke(assistant, new object[] { capture });
            var frozen = await Features.Board.BoardPreview.RenderAsync(services.Board);
            var pending = new TaskCompletionSource<byte[]>(TaskCreationOptions.RunContinuationsAsynchronously);
            var captureTask = OpenFrozen(() => pending.Task);
            await NewChat();
            pending.SetResult(frozen);
            await captureTask;
            Check("a capture finishing after a chat switch is discarded", !HasReference());

            await assistant.OpenRegionAsync(new ScreenRect(0, 0, 0, 0));
            await OpenFrozen(() => Task.FromResult(frozen));
            Check("successful capture replaces the earlier error with a reference", HasReference()
                && !Descendants(frame).OfType<TextBlock>().Any(label => label.Text == captureError && label.Visibility == Visibility.Visible));
            server.NextAnswer = "根据教师问题给出文字回答";
            input.Text = "请先谈谈教学目标，无需查看选区";
            Invoke(FindButton(frame, "发送 (Enter)"));
            await Wait(() => State(window) == "done" && Answer(window) == "根据教师问题给出文字回答");
            var regionTurn = LastTurn(window);
            var regionAttachments = (System.Collections.IList)regionTurn.GetType().GetProperty("Attachments").GetValue(regionTurn);
            Check("unused screen region never enters the model as an image", !server.LastHadImage && regionAttachments.Count == 1
                && (bool)regionAttachments[0].GetType().GetProperty("IsVisualReference").GetValue(regionAttachments[0])
                && !(bool)regionAttachments[0].GetType().GetProperty("IsImage").GetValue(regionAttachments[0]));

            await NewChat();
            await OpenFrozen(() => Task.FromResult(frozen));
            server.VisualRequests.Clear();
            server.VisualRound = 2;
            input.Text = "解读我选定的屏幕区域";
            Invoke(FindButton(frame, "发送 (Enter)"));
            await Wait(() => State(window) == "done" && server.VisualRound == 0);
            Check("selected screen region is provided only after the visual tool call", server.VisualRequests.Count == 3
                && server.VisualRequests[0] is { HasImage: false, HasReferenceTool: true }
                && server.VisualRequests[1].HasImage && !server.VisualRequests[2].HasImage);

            async Task NewChat()
            {
                Invoke(FindButton(frame, "新建对话"));
                await Wait(() => Conversation(frame).Items.Count == 0);
            }
        }

        async Task CheckRichAnswer(Window window, WindowFrame frame, TextBox input)
        {
            Invoke(FindButton(frame, "新建对话"));
            await Wait(() => Conversation(frame).Items.Count == 0);
            string partial = """
                课件正文的 **行内公式$\frac{a}{b}$** 和 \(x_1^2\)。

                $$
                \begin{pmatrix}1&2\\3&4\end{pmatrix}
                $$

                \[\sqrt[3]{8}=2\]

                行内代码 `$code$` 始终是源码。

                ```mermaid
                flowchart TD
                  A["`**提出问题**与*推导*
                  下一步`"] e1@-->|验证| B[讨论与验证]
                  e1@{ animation: slow, curve: linear }
                  classDef edge stroke:#1d786c,stroke-width:3px
                  class e1 edge
                """;
            server.NextAnswer = partial;
            input.Text = "展示公式与课堂流程图";
            Invoke(FindButton(frame, "发送 (Enter)"));
            await Wait(() => State(window) == "done" && Answer(window) == partial);
            await Wait(() => Descendants(frame).OfType<MarkdownView>().Any(view => view.Children.Count == 5));
            var markdown = Descendants(frame).OfType<MarkdownView>().Single(view => view.Children.Count == 5);
            var first = markdown.Children[0];
            var text = (RichTextBlock)first;
            var paragraph = (Paragraph)text.Blocks[0];
            var inlineMath = paragraph.Inlines.SelectMany(FlattenInlines).OfType<InlineUIContainer>().ToArray();
            Check("LaTeX fractions and scripts stay inline with Chinese Markdown", inlineMath.Length == 2
                && paragraph.Inlines.OfType<Run>().Any(run => run.Text.Contains("课件正文")));
            var formulaElements = inlineMath.Select(inline => inline.Child)
                .Concat(markdown.Children.OfType<ScrollViewer>().Select(scroll => (UIElement)scroll.Content)).OfType<Grid>().ToArray();
            await Task.Delay(150);
            var formulaImages = formulaElements.SelectMany(formula => formula.Children.OfType<Image>())
                .Where(image => image.Source is Microsoft.Graphics.Canvas.UI.Xaml.CanvasImageSource).ToArray();
            checks.Add(new { check = "inline and display math use native Win2D for fractions, matrices and indexed roots",
                passed = formulaImages.Length == 4, formulaCount = formulaElements.Length, nativeCount = formulaImages.Length });
            string formulaPreview = Path.Combine(directory, "assistant-formulas.png");
            await BoardWindowRegression.SaveVisual(markdown, formulaPreview);
            Check("ordinary code keeps its literal math delimiters", Descendants(markdown).OfType<RichTextBlock>()
                .Any(block => ((Paragraph)block.Blocks[0]).Inlines.OfType<Run>().Any(run => run.Text == "$code$")));
            Check("an incomplete Mermaid fence stays as source", !markdown.Children.Any(child => child.GetType().Name == "AssistantMermaidView"));

            var turn = LastTurn(window);
            string completed = partial + "\n```\n\n" + """
                ```mermaid
                sequenceDiagram
                  Teacher->>Class: Think
                  create participant Board@{ type: database, alias: Results }
                  Class<<-->>Board: Answer
                  destroy Board
                  Teacher--xBoard: Record
                ```

                ```mermaid
                gantt
                  excludes weekends
                  todayMarker off
                  Prep :a, 2026-11-26, 3d
                  Review :after a, until final
                  Deadline :milestone, final, 2026-12-02, 0d
                ```

                ```mermaid
                unsupported fixture
                ```
                """;
            turn.GetType().GetProperty("Answer").SetValue(turn, completed);
            turn.GetType().GetMethod("Refresh").Invoke(turn, null);
            Check("later streaming blocks preserve the earlier WinUI layout", ReferenceEquals(first, markdown.Children[0]));
            var diagrams = markdown.Children.Where(child => child.GetType().Name == "AssistantMermaidView").ToArray();
            Check("closed Mermaid fences create diagram previews", diagrams.Length == 4);
            await Wait(() => diagrams.All(diagram => Descendants(diagram).OfType<Image>().Any(image => image.ActualWidth > 0)
                || Descendants(diagram).OfType<Expander>().Any(expander => expander.IsExpanded)), attempts: 1500);
            var previews = diagrams.SelectMany(Descendants).OfType<Image>().ToArray();
            Check("advanced flow, sequence and Gantt diagrams display their Win2D renderings", previews.Length == 3
                && previews.All(image => image.Source is Microsoft.UI.Xaml.Media.Imaging.WriteableBitmap && image is { Width: > 80, Height: > 65 })
                && !Descendants(frame).OfType<WebView2>().Any());
            Check("invalid Mermaid shows its source", Descendants(diagrams[^1]).OfType<Expander>().Single().IsExpanded);
            if (previews.FirstOrDefault() is { } flowImage)
            {
                await BoardWindowRegression.SaveVisual(flowImage, Path.Combine(directory, "assistant-mermaid-native.png"));
                var bitmap = (Microsoft.UI.Xaml.Media.Imaging.WriteableBitmap)flowImage.Source;
                using var pixels = bitmap.PixelBuffer.AsStream();
                var frameBytes = new byte[bitmap.PixelWidth * bitmap.PixelHeight * 4];
                ReadOnlySpan<byte> ReadFrame()
                {
                    pixels.Position = 0;
                    pixels.ReadExactly(frameBytes);
                    return frameBytes;
                }
                var scene = diagrams[0].GetType().GetField("_scene", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(diagrams[0]);
                var drawScene = scene.GetType().Assembly.GetType("InkCanvas.Modules.AiAssistant.Mermaid.MermaidPainter")
                    .GetMethod("Draw", BindingFlags.Static | BindingFlags.NonPublic);
                using (var target = new Microsoft.Graphics.Canvas.CanvasRenderTarget(Microsoft.Graphics.Canvas.CanvasDevice.GetSharedDevice(),
                    (float)flowImage.Width, (float)flowImage.Height, 96))
                {
                    byte[] Frame(double seconds)
                    {
                        using (var draw = target.CreateDrawingSession())
                        {
                            draw.Clear(Microsoft.UI.Colors.Transparent);
                            drawScene.Invoke(null, [draw, scene, false, 1f, null, seconds]);
                        }
                        return target.GetPixelBytes();
                    }
                    Check("Mermaid animated dashes change between native frames", !Frame(0).AsSpan().SequenceEqual(Frame(.29)));
                }
                if (new Windows.UI.ViewManagement.UISettings().AnimationsEnabled)
                {
                    flowImage.StartBringIntoView();
                    var initialFrame = ReadFrame().ToArray();
                    await Wait(() => !ReadFrame().SequenceEqual(initialFrame), attempts: 60);
                    Check("visible Mermaid animation requests successive native frames", true);
                }
                var background = ReadFrame()[0..4].ToArray();
                services.Settings.Appearance.Theme = frame.ActualTheme == ElementTheme.Dark ? 1 : 2;
                services.ApplySettings();
                await Wait(() => !ReadFrame()[0..4].SequenceEqual(background));
                Check("Mermaid redraws for a theme change", true);
                Invoke(FindButton(diagrams[0], "放大图表"));
                DependencyObject ZoomPopup() => VisualTreeHelper.GetOpenPopupsForXamlRoot(frame.XamlRoot).Select(popup => popup.Child)
                    .FirstOrDefault(child => Descendants(child).OfType<Microsoft.Graphics.Canvas.UI.Xaml.CanvasVirtualControl>().Any());
                await Wait(() => ZoomPopup() is not null);
                var popup = ZoomPopup();
                var scroll = Descendants(popup).OfType<ScrollViewer>().Single(view => view.Content is Microsoft.Graphics.Canvas.UI.Xaml.CanvasVirtualControl);
                var initialZoom = scroll.ZoomFactor;
                Invoke(FindButton(popup, "放大"));
                await Wait(() => scroll.ZoomFactor > initialZoom);
                Check("Mermaid zoom dialog uses native virtual drawing and touch zoom", scroll.ZoomMode == ZoomMode.Enabled && scroll.ZoomFactor > initialZoom);
                Invoke(Descendants(popup).OfType<Button>().First(button => Equals(button.Content, "关闭")));
                await Wait(() => ZoomPopup() is null);
            }
        }

        static IEnumerable<Inline> FlattenInlines(Inline inline)
        {
            yield return inline;
            if (inline is Span span)
                foreach (var nested in span.Inlines.SelectMany(FlattenInlines)) yield return nested;
        }

        async Task CheckWindowModes(Window window, WindowFrame frame, TextBox input)
        {
            var initial = WindowBounds(window);
            var monitor = ScreenService.FromWindow(WindowChrome.GetHwnd(window));
            var presenter = (OverlappedPresenter)window.AppWindow.Presenter;
            input.Text = "全屏切换测试草稿";
            presenter.Maximize();
            await Task.Delay(150);
            var maximized = WindowChrome.GetClientBounds(WindowChrome.GetHwnd(window));
            Check("assistant maximizes to the native work area", presenter.State == OverlappedPresenterState.Maximized
                && Math.Abs(maximized.Width - monitor.WorkArea.Width) <= 2 && Math.Abs(maximized.Height - monitor.WorkArea.Height) <= 2);
            await SelectWindowAction(frame, "全屏 (F11)");
            var host = (Window)window.GetType()
                .GetField("_fullScreenWindow", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(window);
            var content = (FrameworkElement)host.Content;
            var exit = FindButton(content, "退出全屏 (Esc)");
            var transcript = Conversation(content);
            var transcriptBounds = transcript.TransformToVisual(content).TransformBounds(new(0, 0, transcript.ActualWidth, transcript.ActualHeight));
            var composerBounds = input.TransformToVisual(content).TransformBounds(new(0, 0, input.ActualWidth, input.ActualHeight));
            Check("assistant fills the display in full screen", host.AppWindow.Presenter.Kind == AppWindowPresenterKind.FullScreen
                && WindowBounds(host) == monitor.Bounds && !window.AppWindow.IsVisible && exit.Visibility == Visibility.Visible);
            var sidebar = HistoryPane(content);
            Check("wide assistant keeps the transcript readable and composer visible", transcript.ActualWidth <= 921
                && (content.ActualWidth < 880 || sidebar?.Visibility == Visibility.Visible
                    && sidebar.TransformToVisual(content).TransformBounds(new(0, 0, sidebar.ActualWidth, sidebar.ActualHeight)).Right < transcriptBounds.Left)
                && composerBounds.Bottom <= content.ActualHeight && input.Text == "全屏切换测试草稿");
            await SelectWindowAction(content, "将助手收起到屏幕边缘");
            var handle = (Window)window.GetType().GetField("_edgeHandle", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(window);
            var edge = WindowBounds(handle);
            bool hidden = !host.AppWindow.IsVisible && !window.AppWindow.IsVisible;
            bool fullScreen = host.AppWindow.Presenter.Kind == AppWindowPresenterKind.FullScreen;
            checks.Add(new { check = "collapsing full screen positions only the edge handle",
                passed = hidden && fullScreen && edge.X + edge.Width == monitor.WorkArea.X + monitor.WorkArea.Width
                    && edge.Width <= Math.Ceiling(52 * monitor.DpiScale),
                hidden, fullScreen, edge, monitor.WorkArea, monitor.DpiScale });
            Invoke(FindButton(handle.Content, "展开 AI 助手"));
            await Task.Delay(100);
            Check("expanding the assistant resumes full screen", host.AppWindow.IsVisible
                && host.AppWindow.Presenter.Kind == AppWindowPresenterKind.FullScreen && WindowBounds(host) == monitor.Bounds);
            Invoke(exit);
            await Task.Delay(150);
            Check("exiting full screen restores the maximized Mica frame", window.AppWindow.Presenter == presenter
                && presenter.State == OverlappedPresenterState.Maximized && frame.Header.Visibility == Visibility.Visible
                && exit.Visibility == Visibility.Collapsed && window.SystemBackdrop is MicaBackdrop);
            presenter.Restore();
            await Task.Delay(100);
            Check("restoring from maximize preserves sidebar bounds and draft", WindowBounds(window) == initial
                && input.Text == "全屏切换测试草稿");
        }

        static async Task SelectWindowAction(FrameworkElement frame, string text)
        {
            var button = FindButton(frame, "对话管理");
            var menu = (MenuFlyout)button.Flyout;
            menu.ShowAt(button);
            await Task.Delay(50);
            var item = menu.Items.OfType<MenuFlyoutItem>().Single(item => item.Text == text);
            ((IInvokeProvider)new MenuFlyoutItemAutomationPeer(item).GetPattern(PatternInterface.Invoke)).Invoke();
            await Task.Delay(150);
        }

        static ScreenRect WindowBounds(Window window)
            => new(window.AppWindow.Position.X, window.AppWindow.Position.Y, window.AppWindow.Size.Width, window.AppWindow.Size.Height);

        async Task CheckOpenedBoardToolHistory(Window window, WindowFrame frame, TextBox input, string destination)
        {
            const string tool = "diagnostic_open_board";
            const string question = "使用 diagnostic_open_board 打开验收文稿";
            const string result = "已打开验收文稿并保留本轮工具记录。";
            bool matchingDocument = true;
            using var registration = services.AssistantTools.Register(new(tool, "打开本机验收白板文稿", AssistantPlugin.EmptyParameters)
                { ChangesTarget = true, OpensBoardDocument = true }, async (_, token) =>
                {
                    await services.Board.LoadBoardAsync(destination, token);
                    return new(result) { OpenedBoardDocumentId = matchingDocument ? services.Board.DocumentId : Guid.NewGuid() };
                });
            int before = server.ToolResults;
            var originalDocument = services.Board.DocumentId;
            server.NextTool = tool;
            input.Text = question;
            Invoke(FindButton(frame, "发送 (Enter)"));
            try { await Wait(() => services.Board.DocumentId != originalDocument && State(window) == "done"); }
            catch (TimeoutException)
            {
                trace.WriteLine($"Board tool result. Changes document: {services.Board.DocumentId != originalDocument}. " +
                    $"State: {State(window)}. Tool result count: {server.ToolResults - before}.");
                var turn = LastTurn(window);
                if (turn?.GetType().GetProperty("Tools")?.GetValue(turn) is System.Collections.IEnumerable activity)
                    foreach (var item in activity)
                        trace.WriteLine($"{item.GetType().GetProperty("Name")?.GetValue(item)}: {item.GetType().GetProperty("Result")?.GetValue(item)}");
                throw;
            }
            Check("assistant continues the operation in the document opened by its tool",
                server.ToolResults == before + 1 && Answer(window).Contains("备课建议"));
            using (var history = JsonDocument.Parse(services.Board.ReadExtension("inkcanvas.ai-assistant")))
            {
                var root = history.RootElement;
                var active = root.GetProperty("ActiveId").GetGuid();
                var chats = root.GetProperty("Chats");
                var task = chats.EnumerateArray().Single(chat => chat.GetProperty("Id").GetGuid() == active);
                var turn = task.GetProperty("Turns")[0];
                Check("the destination keeps its history and saves only the transferred turn and complete tool result",
                    chats.GetArrayLength() == 3 && task.GetProperty("Turns").GetArrayLength() == 1
                    && turn.GetProperty("Question").GetString() == question && turn.GetProperty("Tools")[0].GetProperty("Result").GetString() == result
                    && turn.GetProperty("State").GetString() == "done");
            }
            string saved = Path.Combine(directory, "assistant-tool-history.icink");
            await services.Board.SaveBoardAsync(saved);
            await services.Board.LoadBoardAsync(saved);
            await Wait(() => ToolHistory(frame) is not null);
            Check("completed tool history survives saving and reopening the whiteboard", ToolHistory(frame).Header is string header
                && header == "工具记录 · 完成 1 项" && Answer(window).Contains("备课建议"));

            matchingDocument = false;
            originalDocument = services.Board.DocumentId;
            before = server.ToolResults;
            server.NextTool = tool;
            input.Text = "使用 diagnostic_open_board 核对文稿切换";
            Invoke(FindButton(frame, "发送 (Enter)"));
            await Wait(() => services.Board.DocumentId != originalDocument && FindButton(frame, "停止生成").Visibility == Visibility.Collapsed);
            using var untouched = JsonDocument.Parse(services.Board.ReadExtension("inkcanvas.ai-assistant"));
            Check("unexpected document changes keep their own history and stop the old task",
                untouched.RootElement.GetProperty("Chats").GetArrayLength() == 2 && server.ToolResults == before);
        }
    }

    private static object LastTurn(Window window)
    {
        var workspace = window.GetType().GetField("_workspace", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(window);
        var chat = workspace.GetType().GetProperty("Active").GetValue(workspace);
        var turns = (System.Collections.IList)chat.GetType().GetProperty("Turns").GetValue(chat);
        return turns.Count == 0 ? null : turns[turns.Count - 1];
    }
    private static string State(Window window) => (string)LastTurn(window)?.GetType().GetProperty("State").GetValue(LastTurn(window));
    private static string Answer(Window window) => (string)LastTurn(window)?.GetType().GetProperty("Answer").GetValue(LastTurn(window)) ?? "";
    private static async Task Wait(Func<bool> condition, int attempts = 500)
    {
        for (int index = 0; index < attempts; index++) { if (condition()) return; await Task.Delay(20); }
        throw new TimeoutException("Assistant integration timed out.");
    }
    private static ListView Conversation(DependencyObject root) => Descendants(root).OfType<ListView>()
        .Single(view => AutomationProperties.GetName(view) == "助手对话");
    private static Expander ToolHistory(DependencyObject root) => Descendants(Conversation(root)).OfType<Expander>()
        .FirstOrDefault(expander => expander.Visibility == Visibility.Visible && expander.Header is string header
            && header.StartsWith("工具记录", StringComparison.Ordinal));
    private static Border HistoryPane(DependencyObject root) => Descendants(root).OfType<Border>()
        .SingleOrDefault(border => AutomationProperties.GetName(border) == "对话侧栏");
    private static Button FindButton(DependencyObject root, string name)
    {
        var matches = Descendants(root).OfType<Button>().Where(button => AutomationProperties.GetName(button) == name).ToArray();
        return matches.Length == 1 ? matches[0] : matches.Single(button => button.ActualWidth > 0 && Visible(button));

        static bool Visible(DependencyObject element)
        {
            for (var current = element; current is not null; current = VisualTreeHelper.GetParent(current))
                if (current is UIElement { Visibility: Visibility.Collapsed }) return false;
            return true;
        }
    }
    private static void Invoke(Button button) => ((IInvokeProvider)new ButtonAutomationPeer(button).GetPattern(PatternInterface.Invoke)).Invoke();
    private static bool IsTransparent(Brush brush) => brush is null or SolidColorBrush { Color.A: 0 };
    private static IEnumerable<DependencyObject> Descendants(DependencyObject root)
    {
        yield return root;
        for (int index = 0; index < VisualTreeHelper.GetChildrenCount(root); index++)
            foreach (var child in Descendants(VisualTreeHelper.GetChild(root, index))) yield return child;
    }

    private sealed class FixtureServer : IDisposable
    {
        private readonly HttpListener _listener = new();
        public string Address { get; }
        public int Posts, ToolResults, Fallbacks, Compactions, ToolLoopRemaining;
        public int ContextRejections;
        public string NextAnswer;
        public string NextTool;
        public int VisualRound;
        public List<(bool HasImage, bool HasReferenceTool, bool HasNativeText)> VisualRequests { get; } = new();
        public bool TeacherPrompt, ImageReceived, FileTextReceived, RejectExtendedNext, DelayNext, LastHadTools, LastHadImage, LastHadFileText, ReplayedWrite;
        public FixtureServer()
        {
            var socket = new TcpListener(IPAddress.Loopback, 0); socket.Start(); int port = ((IPEndPoint)socket.LocalEndpoint).Port; socket.Stop();
            Address = "http://127.0.0.1:" + port + "/v1"; _listener.Prefixes.Add("http://127.0.0.1:" + port + "/"); _listener.Start(); _ = Run();
        }
        private async Task Run()
        {
            try
            {
                while (_listener.IsListening)
                {
                    var context = await _listener.GetContextAsync();
                    using var reader = new StreamReader(context.Request.InputStream); string request = await reader.ReadToEndAsync(); Posts++;
                    using var json = JsonDocument.Parse(request);
                    LastHadTools = json.RootElement.TryGetProperty("tools", out _);
                    if (RejectExtendedNext)
                    {
                        RejectExtendedNext = false; Fallbacks++;
                        context.Response.StatusCode = 400; context.Response.Close(); continue;
                    }
                    bool delayed = DelayNext; DelayNext = false;
                    if (delayed) await Task.Delay(250);
                    if (json.RootElement.TryGetProperty("stream", out var streaming) && streaming.ValueKind == JsonValueKind.False)
                    {
                        Compactions++;
                        byte[] summary = Encoding.UTF8.GetBytes("{\"choices\":[{\"message\":{\"content\":\"教师已确认课程目标，需安排活动、记录课堂反馈并继续下一节课。\"}}]}");
                        context.Response.ContentType = "application/json"; context.Response.ContentLength64 = summary.Length;
                        await context.Response.OutputStream.WriteAsync(summary); context.Response.Close(); continue;
                    }
                    var messages = json.RootElement.GetProperty("messages");
                    TeacherPrompt |= messages[0].GetProperty("content").GetString().Contains("协助教师", StringComparison.Ordinal);
                    LastHadImage = request.Contains("image_url", StringComparison.Ordinal);
                    LastHadFileText = request.Contains("\\u4E03\\u5E74", StringComparison.OrdinalIgnoreCase) || request.Contains("七年级", StringComparison.Ordinal);
                    ImageReceived |= LastHadImage;
                    FileTextReceived |= LastHadFileText;
                    bool result = messages.EnumerateArray().Any(message => message.GetProperty("role").GetString() == "tool");
                    if (result) ToolResults++;
                    if (Posts == 2 && result)
                    {
                        ContextRejections++;
                        byte[] error = Encoding.UTF8.GetBytes("""{"error":{"code":"context_length_exceeded"}}""");
                        context.Response.StatusCode = 400;
                        await context.Response.OutputStream.WriteAsync(error);
                        context.Response.Close();
                        continue;
                    }
                    ReplayedWrite |= Posts == 3 && result;
                    bool tool = Posts == 1 || Posts == 3 && result;
                    string packet = tool ? """{"choices":[{"delta":{"tool_calls":[{"index":0,"id":"call_1","type":"function","function":{"name":"board_page","arguments":"{\"action\":\"add\"}"}}]}}]}"""
                        : """{"choices":[{"delta":{"content":"## 备课建议\n结合课程目标安排小组讨论，并记录课堂反馈。"}}]}""";
                    if (NextAnswer is { } answer)
                    {
                        NextAnswer = null;
                        packet = JsonSerializer.Serialize(new { choices = new[] { new { delta = new { content = answer } } } });
                    }
                    if (NextTool is { } nameOfTool)
                    {
                        NextTool = null;
                        packet = JsonSerializer.Serialize(new { choices = new[] { new { delta = new { tool_calls = new[] { new
                        { index = 0, id = "open_test_board", type = "function", function = new { name = nameOfTool, arguments = "{}" } } } } } } });
                    }
                    if (VisualRound > 0)
                    {
                        VisualRequests.Add((LastHadImage, request.Contains("read_visual_context", StringComparison.Ordinal),
                            request.Contains("NativeTeachingTextFixture", StringComparison.Ordinal)));
                        var (name, arguments) = VisualRound switch
                        {
                            1 => ("read_visual_context", """{"attachment":0,"detail":"text"}"""),
                            2 => ("read_visual_context", """{"attachment":0,"detail":"image"}"""),
                            3 => ("read_workspace", "{}"),
                            _ => ("", ""),
                        };
                        if (name.Length > 0)
                        {
                            packet = JsonSerializer.Serialize(new { choices = new[] { new { delta = new { tool_calls = new[] { new
                            { index = 0, id = "visual_" + VisualRound, type = "function", function = new { name, arguments } } } } } } });
                        }
                        VisualRound = VisualRound >= 4 ? 0 : VisualRound + 1;
                    }
                    if (ToolLoopRemaining > 0)
                    {
                        ToolLoopRemaining--;
                        packet = JsonSerializer.Serialize(new { choices = new[] { new { delta = new { tool_calls = new[] { new
                        { index = 0, id = "context_" + ToolLoopRemaining, type = "function", function = new { name = "diagnostic_context_data", arguments = "{}" } } } } } } });
                    }
                    byte[] bytes = Encoding.UTF8.GetBytes("data: " + packet + "\n\ndata: [DONE]\n\n");
                    context.Response.ContentType = "text/event-stream"; context.Response.ContentLength64 = bytes.Length;
                    try { await context.Response.OutputStream.WriteAsync(bytes); context.Response.Close(); }
                    catch (Exception exception) when (exception is HttpListenerException or IOException or ObjectDisposedException) { }
                }
            }
            catch (Exception) when (!_listener.IsListening) { }
        }
        public void Dispose() => _listener.Close();
    }
}
