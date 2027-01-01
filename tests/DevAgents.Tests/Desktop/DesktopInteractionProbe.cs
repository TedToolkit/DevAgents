// -----------------------------------------------------------------------
// <copyright file="DesktopInteractionProbe.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Diagnostics;
using System.Runtime.Versioning;

using Avalonia;
using Avalonia.Automation.Peers;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;

using DevAgents.Application.Contracts.Dtos;
using DevAgents.Application.Contracts.Options;
using DevAgents.Application.Tasks;
using DevAgents.Desktop;
using DevAgents.Desktop.Controls;
using DevAgents.Desktop.Models;
using DevAgents.Desktop.Services;
using DevAgents.Desktop.ViewModels;
using DevAgents.Desktop.Views;
using DevAgents.Infrastructure.Tasks;

using Microsoft.Extensions.Options;

using TUnit.Core.Executors;

namespace DevAgents.Tests;

internal sealed class DesktopInteractionProbe
{
    private const int RUNS = 7;

    [Test]
    [Explicit]
    [SupportedOSPlatform("windows")]
    [STAThreadExecutor]
    public Task MeasureDesktopAsync()
    {
        return MeasureAsync(largeLists: false);
    }

    [Test]
    [Explicit]
    [SupportedOSPlatform("windows")]
    [STAThreadExecutor]
    public Task MeasureLargeListsAsync()
    {
        return MeasureAsync(largeLists: true);
    }

    [Test]
    [Explicit]
    [SupportedOSPlatform("windows")]
    [STAThreadExecutor]
    public Task MeasureComplexListsAsync()
    {
        return MeasureAsync(largeLists: true, complex: true);
    }

    [Test]
    [Explicit]
    [SupportedOSPlatform("windows")]
    [STAThreadExecutor]
    public Task MeasureIndependentInputAsync()
    {
        return MeasureAsync(largeLists: true, complex: true, independentInput: true);
    }

    private static async Task MeasureAsync(bool largeLists, bool complex = false, bool independentInput = false)
    {
        var repository = new FileTaskRepository();
        var previews = new TaskPreviewStore(repository);
        using var fixture = new WorkspaceFixture(taskPreviews: previews);
        var issue = fixture.Issues.Single();
        fixture.Issues = Enumerable.Range(1, largeLists ? 1000 : 80).Select(index => issue with
        {
            Id = 1000 + index,
            Number = index,
            UpdatedAt = DateTimeOffset.UnixEpoch.AddDays(index),
            Title = $"Work item {index:D3}",
            Url = new($"https://github.com/owner/repo/issues/{index}"),
            Body = "## Checklist\n\n- Review **changes**\n- Run tests\n\n`dotnet build`",
        }).ToArray();
        if (complex)
        {
            fixture.Issues = fixture.Issues.Select(WithMetadata).ToArray();
        }

        fixture.PullRequests = Enumerable.Range(1, largeLists ? 1000 : 40).Select(index => new NativePullRequest(
            2000 + index, index, complex ? RichTitle(index) : $"Review {index:D3}", "## Review\n\nMarkdown **body**",
            new($"https://github.com/owner/repo/pull/{index}"),
            "open", "feature", "main", "sha", false, [new(7, "owner"),], [], [], null, DateTimeOffset.UnixEpoch, new(8, "author")))
            .ToArray();
        var provider = new RuntimeFixture();
        var now = DateTimeOffset.UtcNow;
        provider.Snapshot = provider.Snapshot with
        {
            CatalogObservedAt = now,
            Usage = new(ObservationState.Current, now, [new("Codex", "Weekly", 40, 10080, now.AddDays(6)),], true, true, now),
        };
        using var runtime = provider.CreateService(new RuntimeTestClock(now));
        using var appearance = new AppearanceFixture().CreateService();
        var store = new FileTaskRepository(Path.Combine(fixture.Root, "task-state"));
        var admitted = new TaskPreparationService(fixture.Service, store, provider.CreateWorkflow(runtime), TimeProvider.System);
        var tasks = new SampleTaskService(fixture.Service, admitted, previews, TimeProvider.System);
        var chat = new DesktopChatFixture();

        // Replay the poll explicitly. The default five-second timer can race a scroll in a slower build.
        var options = Options.Create(new WorkspaceServiceOptions() { ChatRefreshInterval = TimeSpan.FromHours(1), });
        var start = Stopwatch.GetTimestamp();
        using var model = new WorkspaceViewModel(chat, runtime, fixture.Service, appearance, tasks, workspaceOptions: options);
        var modelReady = Stopwatch.GetTimestamp();
        using var lifetime = new ClassicDesktopStyleApplicationLifetime() { ShutdownMode = ShutdownMode.OnExplicitShutdown, };
        AppBuilder.Configure<App>().UsePlatformDetect().SetupWithLifetime(lifetime);
        DesktopAppearanceApplier.Apply(Avalonia.Application.Current, appearance.State, model.ShortcutOverrides);
        var appReady = Stopwatch.GetTimestamp();
        var window = new MainWindow() { Width = 1280, Height = 800, DataContext = model, };
        var created = Stopwatch.GetTimestamp();
        var root = window.FindControl<Grid>("ChatMotionRoot")!;
        var recorder = new NativeInteractionRecorder(window, root) { IndependentInput = independentInput, };
        recorder.RecordStartup(start, modelReady, appReady, created);
        await RunWindowAsync(lifetime, window, model, fixture, repository, chat, recorder, start, largeLists, complex)
            .ConfigureAwait(false);
    }

    private static Task RunWindowAsync(ClassicDesktopStyleApplicationLifetime lifetime, MainWindow window,
        WorkspaceViewModel model, WorkspaceFixture fixture, FileTaskRepository repository, DesktopChatFixture chat,
        NativeInteractionRecorder recorder, long start, bool largeLists, bool complex)
    {
        lifetime.MainWindow = window;
        Task? run = null;
        window.Opened += (_, _) => run ??= RunAsync(window, model, fixture, repository, chat, recorder, start, largeLists, complex);
        window.Closed += (_, _) => lifetime.Shutdown();
        lifetime.Start([]);
        return run!;
    }

    private static async Task RunAsync(MainWindow window, WorkspaceViewModel model, WorkspaceFixture fixture,
        FileTaskRepository repository, DesktopChatFixture chat, NativeInteractionRecorder recorder, long start,
        bool largeLists, bool complex)
    {
        try
        {
            var settings = window.FindControl<Button>("ApplicationSettingsButton")!;
            await recorder.MeasureAsync("startup", static () => { }, () => settings.IsEffectivelyVisible, settings, since: start)
                .ConfigureAwait(true);
            await Task.Delay(450).ConfigureAwait(true);
            recorder.Capture("welcome", window);
            for (recorder.Iteration = 1; !largeLists && recorder.Iteration <= RUNS; recorder.Iteration++)
            {
                await ShellAsync(window, model, recorder).ConfigureAwait(true);
                await SettingsAsync(window, model, recorder).ConfigureAwait(true);
                recorder.Save();
            }

            recorder.Iteration = 1;
            var project = await fixture.RegisterAsync().ConfigureAwait(true);
            var entry = fixture.Service.State.Projects.Single();
            var rows = Enumerable.Range(1, largeLists ? 500 : 16)
                .Select(id => WorkspaceFixture.CreatePreviewTask(id, complex ? RichTitle(id) : $"Task {id:D2}")).ToArray();
            await repository.UpdatePreviewAsync(entry.Registration.ProjectStateId, project, fixture.Checkout,
                view => (view with { Tasks = rows, }, true), CancellationToken.None).ConfigureAwait(true);
            var browser = model.Browser;
            await browser.OpenFolderAsync(fixture.Root, selectSingleProject: false).ConfigureAwait(true);
            var treeSearch = window.FindControl<TextBox>("NavigationSearchBox")!;
            await recorder.MeasureAsync("tree-filter", () => treeSearch.Text = "missing-project",
                () => browser.NavigationSearch == "missing-project", treeSearch).ConfigureAwait(true);
            await recorder.MeasureAsync("tree-clear", () => treeSearch.Text = "",
                () => browser.NavigationSearch.Length == 0, treeSearch).ConfigureAwait(true);
            var tree = window.FindControl<TreeView>("NavigationTree")!;
            var projectNode = browser.Groups.SelectMany(group => group.AllProjects).Single(item => item.Project is not null);
            await recorder.MeasureAsync("project", () => tree.SelectedItem = projectNode,
                () => browser.SelectedProject is not null && browser.VisibleIssues.Count == fixture.Issues.Count).ConfigureAwait(true);
            var view = window.GetVisualDescendants().OfType<WorkspaceBrowserView>().Single();
            await Task.Delay(300).ConfigureAwait(true);
            if (largeLists)
            {
                await LargeListsAsync(view, recorder, complex).ConfigureAwait(true);
                return;
            }

            recorder.Capture("issues", view);
            var issuePanel = view.FindControl<ItemsControl>("IssueList")!;
            recorder.RecordList("issues", issuePanel);
            for (recorder.Iteration = 1; recorder.Iteration <= RUNS; recorder.Iteration++)
            {
                var home = window.FindControl<Button>("WorkspaceMenuButton")!;
                await recorder.MeasureAsync("breadcrumb", () => Invoke(home),
                    () => browser.SelectedProject is null && browser.ShowManagement, home).ConfigureAwait(true);
                var node = browser.Groups.SelectMany(group => group.AllProjects).Single(item => item.Project is not null);
                await recorder.MeasureAsync("tree-project", () => tree.SelectedItem = node,
                    () => browser.SelectedProject is not null && browser.VisibleIssues.Count == 80, tree).ConfigureAwait(true);
                var summary = window.GetVisualDescendants().OfType<Button>().Single(item => item.Name == "TaskStatusSummaryButton");
                var flyout = (WorkspaceFlyout)summary.Flyout!;
                await recorder.MeasureAsync("task-summary-project", () => Invoke(summary),
                    () => flyout.IsOpen && flyout.Content is Panel { IsEffectivelyVisible: true, },
                    popupContent: () => (Panel)flyout.Content!).ConfigureAwait(true);
                if (recorder.Iteration == 1)
                {
                    recorder.Capture("project-summary", (Panel)flyout.Content!);
                }

                await recorder.MeasureAsync("task-summary-project-dismiss", flyout.Hide, () => !flyout.IsOpen).ConfigureAwait(true);
                await ProjectAsync(window, view, browser, fixture, recorder).ConfigureAwait(true);
                recorder.Save();
                await ChatAsync(window, model, chat, recorder).ConfigureAwait(true);
                recorder.Save();
            }
        }
        finally
        {
            recorder.Save();
            window.RequestExplicitExit();
        }
    }

    private static string RichTitle(int index)
    {
        return $"**Work item {index}** with `code` and [details](https://example.org/{index}) " + new string('x', (index % 4) * 40);
    }

    private static NativeIssue WithMetadata(NativeIssue issue)
    {
        var index = issue.Number;
        var root = index - ((index - 1) % 12);
        var parent = index <= root + 1 ? root : root + 1;
        return issue with
        {
            Title = RichTitle(index),
            Assignees = [new(7, "owner"), new(8, "reviewer"),],
            Author = new(9, "author"),
            Labels = Enumerable.Range(1, 1 + (index % 4)).Select(i => new NativeLabel(i, $"team-{i}", "1274bb")).ToArray(),
            Fields = index % 2 == 0 ? [new(1, "Area", "text", $"Component {index}"), new(2, "Priority", "text", "High"),] : [],
            Relationships = index == root ? null : new(new("owner/repo", parent, RichTitle(parent), "open",
                new($"https://github.com/owner/repo/issues/{parent}")), [], [], [], true),
        };
    }

    private static async Task LargeListsAsync(WorkspaceBrowserView view, NativeInteractionRecorder recorder, bool complex)
    {
        var tabs = view.FindControl<TabControl>("ProjectTabs")!;
        await ScrollListAsync(view, recorder, "IssueList", 1000, complex).ConfigureAwait(true);
        tabs.SelectedIndex = ProjectTabIndex.TASKS;
        await ScrollListAsync(view, recorder, "TaskList", 500, complex).ConfigureAwait(true);
        tabs.SelectedIndex = ProjectTabIndex.REVIEWS;
        await ScrollListAsync(view, recorder, "ReviewList", 1000, complex).ConfigureAwait(true);
    }

    private static async Task ScrollListAsync(WorkspaceBrowserView view, NativeInteractionRecorder recorder, string name, int count,
        bool complex)
    {
        ItemsControl? list = null;
        await NativeInteractionRecorder.UntilAsync(() =>
        {
            list = view.GetVisualDescendants().OfType<ItemsControl>().FirstOrDefault(item => item.Name == name);
            return list is { IsEffectivelyVisible: true, ItemsPanelRoot: VirtualizingStackPanel { FirstRealizedIndex: 0, }, }
                && list.ItemCount == count;
        }, name).ConfigureAwait(true);

        var target = list!;
        var scroll = target.FindAncestorOfType<ScrollViewer>()!;
        var panel = (VirtualizingStackPanel)target.ItemsPanelRoot!;
        await Task.Delay(200).ConfigureAwait(true);
        recorder.RecordList(name, target);
        for (recorder.Iteration = 1; recorder.Iteration <= RUNS; recorder.Iteration++)
        {
            if (complex)
            {
                await recorder.ScrollContinuouslyAsync(name, scroll, target).ConfigureAwait(true);
            }

            for (var i = 0; !complex && i < 8; i++)
            {
                var next = scroll.Offset.Y + 96;
                await recorder.MeasureAsync(name + "-step", () => scroll.Offset = new(0, next),
                    () => scroll.Offset.Y >= next, scroll).ConfigureAwait(true);
            }

            await recorder.MeasureAsync(name + "-end", scroll.ScrollToEnd,
                () => panel.LastRealizedIndex == count - 1 && scroll.Offset.Y > 0, scroll).ConfigureAwait(true);
            if (recorder.Iteration == 1)
            {
                recorder.Capture(name + "-end", scroll);
            }

            await recorder.MeasureAsync(name + "-home", scroll.ScrollToHome,
                () => panel.FirstRealizedIndex == 0 && scroll.Offset.Y == 0, scroll).ConfigureAwait(true);
            if (recorder.Iteration == 1)
            {
                recorder.Capture(name + "-home", scroll);
            }

            recorder.Save();
        }
    }

    private static async Task ShellAsync(MainWindow window, WorkspaceViewModel model, NativeInteractionRecorder recorder)
    {
        window.HideToTray();
        await NativeInteractionRecorder.UntilAsync(() => !window.IsVisible, "hide").ConfigureAwait(true);
        await recorder.MeasureAsync("restore", window.RestoreFromTray, () => window.IsShownAndUnminimized).ConfigureAwait(true);
        var width = window.Bounds.Width;
        await recorder.MeasureAsync("resize", () => window.Width = width - 80, () => window.Bounds.Width < width).ConfigureAwait(true);
        await recorder.MeasureAsync("resize-back", () => window.Width = width, () => window.Bounds.Width >= width - 1).ConfigureAwait(true);
        var toggle = window.FindControl<Button>("ToggleChatButton")!;
        var visible = model.ShowChat;
        await recorder.MeasureAsync("toggle-chat", () => Invoke(toggle), () => model.ShowChat != visible, toggle).ConfigureAwait(true);
        await recorder.MeasureAsync("toggle-back", () => Invoke(toggle), () => model.ShowChat == visible, toggle).ConfigureAwait(true);
        var navigation = model.ShowNavigation;
        await recorder.MeasureAsync("navigation-key", () => Press(window, Key.B, KeyModifiers.Control),
            () => model.ShowNavigation != navigation).ConfigureAwait(true);
        await recorder.MeasureAsync("navigation-back", () => Press(window, Key.B, KeyModifiers.Control),
            () => model.ShowNavigation == navigation).ConfigureAwait(true);
        await recorder.MeasureAsync("chat-key", () => Press(window, Key.J, KeyModifiers.Control),
            () => model.ShowChat != visible).ConfigureAwait(true);
        await recorder.MeasureAsync("chat-key-back", () => Press(window, Key.J, KeyModifiers.Control),
            () => model.ShowChat == visible).ConfigureAwait(true);
        var search = window.FindControl<TextBox>("NavigationSearchBox")!;
        toggle.Focus();
        await recorder.MeasureAsync("navigation-focus", () => Press(window, Key.K, KeyModifiers.Control),
            () => search.IsFocused, search).ConfigureAwait(true);
        await recorder.MeasureAsync("tooltip", () => ToolTip.SetIsOpen(toggle, true),
            () => ToolTip.GetIsOpen(toggle), toggle).ConfigureAwait(true);
        await recorder.MeasureAsync("tooltip-dismiss", () => ToolTip.SetIsOpen(toggle, false),
            () => !ToolTip.GetIsOpen(toggle), toggle).ConfigureAwait(true);
        string[] names =
        [
            "TaskStatusSummaryButton", "ReviewStatusSummaryButton", "StatusBarAgentSessionsButton",
            "AgentActivityButton", "RuntimeUsageButton", "CaptureDiagnosticsButton",
        ];
        foreach (var name in names)
        {
            var button = window.GetVisualDescendants().OfType<Button>().Single(item => item.Name == name);
            var flyout = (WorkspaceFlyout)button.Flyout!;
            await recorder.MeasureAsync(name, () => Invoke(button),
                () => flyout.IsOpen && flyout.Content is Panel { IsEffectivelyVisible: true, },
                popupContent: () => (Panel)flyout.Content!).ConfigureAwait(true);
            if (recorder.Iteration == 1)
            {
                recorder.Capture(name, (Panel)flyout.Content!);
            }

            await recorder.MeasureAsync(name + "-dismiss", flyout.Hide, () => !flyout.IsOpen).ConfigureAwait(true);
        }
    }

    private static async Task SettingsAsync(MainWindow window, WorkspaceViewModel model, NativeInteractionRecorder recorder)
    {
        var settings = window.FindControl<Button>("ApplicationSettingsButton")!;
        await recorder.MeasureAsync("settings", () => Invoke(settings),
            () => window.ActiveOverlay is RuntimeSettingsView { IsEffectivelyVisible: true, } sheet && sheet.Bounds.Width > 0)
            .ConfigureAwait(true);
        var view = (RuntimeSettingsView)window.ActiveOverlay!;
        await Task.Delay(230).ConfigureAwait(true);
        foreach (var section in new[] { "Appearance", "Shortcuts", "Ai", "Agents", "Connections", "Notifications", "General", })
        {
            var button = view.FindControl<Button>(section + "NavButton")!;
            await recorder.MeasureAsync("settings-" + section, () => Invoke(button),
                () => view.FindControl<Control>(section + "Panel")!.IsEffectivelyVisible, button).ConfigureAwait(true);
            if (recorder.Iteration == 1)
            {
                recorder.Capture(section, view);
            }

            if (section == "Appearance")
            {
                var selector = view.FindControl<ComboBox>("ThemeSelector")!;
                var previous = model.SelectedTheme;
                var initial = window.ActualThemeVariant;
                var theme = initial == Avalonia.Styling.ThemeVariant.Dark ? AppearanceTheme.Light : AppearanceTheme.Dark;
                var next = model.ThemeOptions.First(option => option.Value == theme);
                await recorder.MeasureAsync("theme", () => selector.SelectedItem = next,
                    () => window.ActualThemeVariant != initial && model.SelectedTheme == next, selector).ConfigureAwait(true);
                await recorder.MeasureAsync("theme-back", () => selector.SelectedItem = previous,
                    () => window.ActualThemeVariant == initial && model.SelectedTheme == previous, selector).ConfigureAwait(true);
            }

            if (section == "Agents")
            {
                var roles = model.ApplicationChatAgentRole;
                var primary = RuntimeFixture.Available();
                var fallback = primary with { Runtime = RuntimeKind.Gemini, ProfileId = Guid.NewGuid(), };
                roles.Load([primary, fallback,], null, null, canInherit: false, isControlEnabled: true);
                await Task.Delay(80).ConfigureAwait(true);
                var role = view.FindControl<Control>("ChatAgentAssignmentRow")!;
                var candidate = roles.Providers[1];
                var provider = role.GetVisualDescendants().OfType<Button>().First(item =>
                    item.Classes.Contains("provider") && item.DataContext == candidate);
                var popup = (WorkspaceFlyout)provider.Flyout!;
                await recorder.MeasureAsync("role-open", () => Invoke(provider), () => popup.IsOpen,
                    popupContent: () => (Panel)popup.Content!).ConfigureAwait(true);
                var body = (Panel)popup.Content!;
                var modelBox = body.GetVisualDescendants().OfType<ComboBox>().Single(item => item.Name == "ProviderModel");
                await recorder.MeasureAsync("role-assign", () => modelBox.SelectedIndex = 0,
                    () => candidate.IsConfigured, modelBox, body.Children.OfType<Grid>().First()).ConfigureAwait(true);
                await recorder.MeasureAsync("role-dismiss", popup.Hide, () => !popup.IsOpen).ConfigureAwait(true);
                await recorder.MeasureAsync("role-move", () => Press(provider, Key.Left, KeyModifiers.Control),
                    () => roles.Providers[0] == candidate).ConfigureAwait(true);
                provider = role.GetVisualDescendants().OfType<Button>().First(item =>
                    item.Classes.Contains("provider") && item.DataContext == candidate);
                await recorder.MeasureAsync("role-move-back", () => Press(provider, Key.Right, KeyModifiers.Control),
                    () => roles.Providers[1] == candidate).ConfigureAwait(true);
            }

            if (section is "Ai" or "Connections")
            {
                var add = view.GetVisualDescendants().OfType<Button>().First(item =>
                    item.Name == (section == "Ai" ? "ConnectAiButton" : "AddConnectionButton"));
                var flyout = (WorkspaceFlyout)add.Flyout!;
                var content = (Border)flyout.Content!;
                var host = ((StackPanel)content.Child!).Children.OfType<Grid>().First();
                await recorder.MeasureAsync(section + "-add", () => Invoke(add),
                    () => flyout.IsOpen && content.IsEffectivelyVisible, content, host).ConfigureAwait(true);
                Button Choice(object value)
                {
                    return content.GetVisualDescendants().OfType<Button>().Single(button => Equals(button.CommandParameter, value));
                }

                var next = Choice(section == "Ai" ? RuntimeKind.Gemini : RepositoryPlatform.GitLab);
                var initial = Choice(section == "Ai" ? RuntimeKind.Codex : RepositoryPlatform.GitHub);
                await recorder.MeasureAsync(section + "-provider", () => Invoke(next),
                    () => next.Classes.Contains("active"), next, host).ConfigureAwait(true);
                if (section == "Connections")
                {
                    var token = content.GetVisualDescendants().OfType<TextBox>().Single(box => box.Name == "ConnectionToken");
                    await recorder.MeasureAsync("connection-edit", () => token.Text = "sample",
                        () => model.Browser.Token == "sample", token, host).ConfigureAwait(true);
                    token.Text = "";
                }

                await recorder.MeasureAsync(section + "-reset", () => Invoke(initial),
                    () => initial.Classes.Contains("active"), initial, host).ConfigureAwait(true);
                await recorder.MeasureAsync(section + "-cancel", flyout.Hide, () => !flyout.IsOpen).ConfigureAwait(true);
            }
        }

        Task<bool>? response = null;
        await recorder.MeasureAsync("confirmation", () => response = window.ShowConfirmationAsync(new("Confirm", "Continue?", "OK",
            "Cancel", false)), () => window.GetVisualDescendants().OfType<ConfirmationDialog>().Any()).ConfigureAwait(true);
        await recorder.MeasureAsync("confirmation-escape", () => Press(window, Key.Escape),
            () => response!.IsCompletedSuccessfully && !response.Result && window.ActiveOverlay == view).ConfigureAwait(true);
        var close = view.GetVisualDescendants().OfType<Button>().First(button => button.Classes.Contains("breadcrumb"));
        await recorder.MeasureAsync("settings-close", () => Invoke(close),
            () => window.ActiveOverlay is null && !view.IsAttachedToVisualTree()).ConfigureAwait(true);
        await recorder.MeasureAsync("settings-key", () => Press(window, Key.OemComma, KeyModifiers.Control),
            () => window.ActiveOverlay is RuntimeSettingsView { IsEffectivelyVisible: true, }).ConfigureAwait(true);
        var reopened = window.ActiveOverlay!;
        await recorder.MeasureAsync("settings-escape", () => Press(window, Key.Escape),
            () => window.ActiveOverlay is null && !reopened.IsAttachedToVisualTree()).ConfigureAwait(true);
        await Task.Delay(100).ConfigureAwait(true);
    }

    private static async Task ProjectAsync(MainWindow window, WorkspaceBrowserView view, WorkspaceBrowserViewModel browser,
        WorkspaceFixture fixture, NativeInteractionRecorder recorder)
    {
        var tabs = view.FindControl<TabControl>("ProjectTabs")!;
        var issue = view.GetVisualDescendants().OfType<IssueQueryEditor>().Single();
        var input = issue.FindControl<TextBox>("IssueSearchBox")!;
        await recorder.MeasureAsync("issue-search", () => Enter(input, "079"),
            () => browser.VisibleIssues.Count == 1, input).ConfigureAwait(true);
        await recorder.MeasureAsync("issue-clear", () => Enter(input, ""),
            () => browser.VisibleIssues.Count == 80, input).ConfigureAwait(true);
        var more = issue.FindControl<Button>("IssueMoreFilters")!;
        var menu = (MenuFlyout)more.Flyout!;
        var author = menu.Items.OfType<MenuItem>().Single(item => item.Tag is "author");
        await recorder.MeasureAsync("issue-menu", () => Invoke(more), () => menu.IsOpen && author.IsEffectivelyVisible,
            author, popupContent: () => author.GetVisualDescendants().OfType<Grid>().First()).ConfigureAwait(true);
        await recorder.MeasureAsync("issue-author-filter", () =>
        {
            author.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            menu.Hide();
        }, () => PopupCoordinator.Active is WorkspaceFlyout { IsOpen: true, },
            popupContent: () => (Panel)((Border)((WorkspaceFlyout)PopupCoordinator.Active!).Content!).Child!).ConfigureAwait(true);
        await recorder.MeasureAsync("issue-filter-dismiss", PopupCoordinator.CloseActive, () => PopupCoordinator.Active is null)
            .ConfigureAwait(true);
        await recorder.MeasureAsync("issue-sort", () => Enter(input, "sort:updated-asc"),
            () => browser.Search.Contains("sort:updated-asc", StringComparison.Ordinal)
                && browser.VisibleIssues[0].Issue.Number == 1, input).ConfigureAwait(true);
        var clear = issue.GetVisualDescendants().OfType<Button>().Single(button => button.Name == "ClearIssueSearchButton");
        await recorder.MeasureAsync("issue-sort-clear", () => Invoke(clear),
            () => !browser.Search.Contains("sort:updated-asc", StringComparison.Ordinal), input).ConfigureAwait(true);
        var scroll = view.FindControl<ScrollViewer>("IssuesScrollViewer")!;
        await recorder.MeasureAsync("issue-scroll", scroll.ScrollToEnd, () => scroll.Offset.Y > 0, scroll).ConfigureAwait(true);
        await recorder.MeasureAsync("issue-top", scroll.ScrollToHome, () => scroll.Offset.Y == 0, scroll).ConfigureAwait(true);
        Button Assignee()
        {
            return view.GetVisualDescendants().OfType<Button>().First(item =>
                item.Tag is "assignee" && item.Classes.Contains("issueMetadata") && item.IsEffectivelyVisible);
        }

        var query = browser.Search;
        await recorder.MeasureAsync("issue-assignee", () => Invoke(Assignee()),
            () => browser.Search != query && browser.VisibleIssues.Count == 80).ConfigureAwait(true);
        await recorder.MeasureAsync("issue-assignee-clear", () => Invoke(Assignee()),
            () => browser.Search == query).ConfigureAwait(true);
        var selection = view.GetVisualDescendants().OfType<CheckBox>().First(box =>
            box.Name == "IssueSelectionCheckBox" && box.IsEffectivelyEnabled);
        await recorder.MeasureAsync("issue-select", () => Invoke(selection),
            () => selection.IsChecked == true && browser.PreparationSelection.Count == 1, selection).ConfigureAwait(true);
        await recorder.MeasureAsync("issue-unselect", () => Invoke(selection),
            () => selection.IsChecked == false && browser.PreparationSelection.Count == 0, selection).ConfigureAwait(true);
        var title = view.GetVisualDescendants().OfType<Button>().First(button => button.Name == "IssueTitleButton");
        await recorder.MeasureAsync("issue-detail", () => Invoke(title), () => browser.IsIssueDetailOpen).ConfigureAwait(true);
        await BackAsync(window, browser, "issue", () => !browser.IsIssueDetailOpen, recorder).ConfigureAwait(true);
        var forward = window.GetVisualDescendants().OfType<Button>().First(button => button.Command == browser.NavigateForwardCommand);
        await recorder.MeasureAsync("issue-forward", () => Invoke(forward), () => browser.IsIssueDetailOpen).ConfigureAwait(true);
        await recorder.MeasureAsync("issue-key-back", () => Press(window, Key.Left, KeyModifiers.Alt), () => !browser.IsIssueDetailOpen)
            .ConfigureAwait(true);
        await recorder.MeasureAsync("issue-key-forward", () => Press(window, Key.Right, KeyModifiers.Alt), () => browser.IsIssueDetailOpen)
            .ConfigureAwait(true);
        await recorder.MeasureAsync("issue-escape", () => Press(window, Key.Escape), () => !browser.IsIssueDetailOpen).ConfigureAwait(true);
        foreach (var tab in new[] { ProjectTabIndex.TASKS, ProjectTabIndex.REVIEWS, ProjectTabIndex.SETTINGS, ProjectTabIndex.ISSUES, })
        {
            await recorder.MeasureAsync("tab-" + tab, () => tabs.SelectedIndex = tab,
                () => browser.SelectedProjectTab == tab, tabs).ConfigureAwait(true);
            if (tab == ProjectTabIndex.TASKS)
            {
                await RefreshAsync(view, browser, fixture, recorder, false).ConfigureAwait(true);
                await TasksAsync(window, view, browser, recorder).ConfigureAwait(true);
            }

            if (tab == ProjectTabIndex.REVIEWS)
            {
                await NativeInteractionRecorder.UntilAsync(() => browser.VisibleObservedReviews.Count == 40, "review rows")
                    .ConfigureAwait(true);
                await RefreshAsync(view, browser, fixture, recorder, true).ConfigureAwait(true);
                var reviews = view.GetVisualDescendants().OfType<ScrollViewer>().Single(item => item.Name == "ReviewsScrollViewer");
                await recorder.MeasureAsync("review-scroll", reviews.ScrollToEnd, () => reviews.Offset.Y > 0, reviews).ConfigureAwait(true);
                await recorder.MeasureAsync("review-top", reviews.ScrollToHome, () => reviews.Offset.Y == 0, reviews).ConfigureAwait(true);
                if (recorder.Iteration == 1)
                {
                    recorder.Capture("reviews", view);
                }

                var editor = view.GetVisualDescendants().OfType<ReviewQueryEditor>().Single();
                var search = editor.FindControl<TextBox>("ReviewSearchBox")!;
                recorder.RecordList("reviews", view.GetVisualDescendants().OfType<ItemsControl>().First(item => item.Name == "ReviewList"));
                await recorder.MeasureAsync("review-search", () => Enter(search, "039"),
                    () => browser.VisibleObservedReviews.Count == 1, search).ConfigureAwait(true);
                await recorder.MeasureAsync("review-clear", () => Enter(search, ""),
                    () => browser.VisibleObservedReviews.Count == 40, search).ConfigureAwait(true);
                Button Branch()
                {
                    return view.GetVisualDescendants().OfType<Button>().First(item => item.Name == "ReviewRowBranchButton");
                }

                var prior = browser.ReviewSearch;
                await recorder.MeasureAsync("review-branch", () => Invoke(Branch()),
                    () => browser.ReviewSearch != prior && browser.VisibleObservedReviews.Count == 40).ConfigureAwait(true);
                var reset = editor.GetVisualDescendants().OfType<Button>().Single(item => item.Name == "ClearReviewSearchButton");
                await recorder.MeasureAsync("review-branch-clear", () => Invoke(reset),
                    () => !browser.ReviewSearch.Contains("base:", StringComparison.Ordinal)
                        && browser.VisibleObservedReviews.Count == 40).ConfigureAwait(true);
                await DiagramAsync(editor.FindControl<Button>("ReviewStatusFlowButton")!, "review-flow", recorder).ConfigureAwait(true);
                var review = view.GetVisualDescendants().OfType<Button>().First(button => button.Name == "ReviewTitleButton");
                await recorder.MeasureAsync("review-detail", () => Invoke(review), () => browser.IsReviewDetailOpen).ConfigureAwait(true);
                await BackAsync(window, browser, "review", () => !browser.IsReviewDetailOpen, recorder).ConfigureAwait(true);
            }
        }
    }

    private static async Task RefreshAsync(WorkspaceBrowserView view, WorkspaceBrowserViewModel browser, WorkspaceFixture fixture,
        NativeInteractionRecorder recorder, bool fail)
    {
        var refresh = view.FindControl<Button>("ProjectRefreshButton")!;
        var name = fail ? "refresh-offline" : "refresh-slow";
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        fixture.IssueStarted = new(TaskCreationOptions.RunContinuationsAsynchronously);
        fixture.IssueGate = gate;
        fixture.Failure = fail ? new("Offline", false, true, DateTimeOffset.UnixEpoch) : null;
        bool HasRows()
        {
            return fail ? browser.VisibleObservedReviews.Count == 40 : browser.VisibleProjectTasks.Count == 16;
        }

        try
        {
            await recorder.MeasureAsync(name + "-feedback", () => Invoke(refresh),
                () => browser.IsProjectRefreshing && HasRows(), refresh).ConfigureAwait(true);
            await fixture.IssueStarted.Task.WaitAsync(TimeSpan.FromSeconds(8)).ConfigureAwait(true);
            await Task.Delay(150).ConfigureAwait(true);
            await recorder.MeasureAsync(name + "-ready", gate.SetResult,
                () => !browser.IsProjectRefreshing && HasRows(), refresh).ConfigureAwait(true);
        }
        finally
        {
            gate.TrySetResult();
            fixture.IssueGate = null;
            fixture.Failure = null;
        }
    }

    private static async Task TasksAsync(MainWindow window, WorkspaceBrowserView view, WorkspaceBrowserViewModel browser,
        NativeInteractionRecorder recorder)
    {
        var input = view.FindControl<TextBox>("TaskSearchBox")!;
        await NativeInteractionRecorder.UntilAsync(() => browser.VisibleProjectTasks.Count == 16, "task rows").ConfigureAwait(true);
        if (recorder.Iteration == 1)
        {
            recorder.Capture("tasks", view);
        }

        var scroll = view.FindControl<ScrollViewer>("ProjectTasksScrollViewer")!;
        await recorder.MeasureAsync("task-scroll", scroll.ScrollToEnd, () => scroll.Offset.Y > 0, scroll).ConfigureAwait(true);
        await recorder.MeasureAsync("task-top", scroll.ScrollToHome, () => scroll.Offset.Y == 0, scroll).ConfigureAwait(true);
        var count = browser.VisibleProjectTasks.Count;
        await recorder.MeasureAsync("task-search", () => input.Text = "no-such-task",
            () => browser.VisibleProjectTasks.Count == 0, input).ConfigureAwait(true);
        await recorder.MeasureAsync("task-clear", () => input.Text = "",
            () => browser.VisibleProjectTasks.Count == count, input).ConfigureAwait(true);
        var canvas = view.FindControl<Button>("TaskCanvasViewButton")!;
        var list = view.FindControl<Button>("TaskListViewButton")!;
        await recorder.MeasureAsync("task-canvas", () => Invoke(canvas), () => browser.ShowTaskCanvas).ConfigureAwait(true);
        await recorder.MeasureAsync("task-list", () => Invoke(list), () => !browser.ShowTaskCanvas).ConfigureAwait(true);
        await DiagramAsync(view.FindControl<Button>("TaskStatusFlowButton")!, "task-flow", recorder).ConfigureAwait(true);
        var title = view.GetVisualDescendants().OfType<Button>().First(button => button.Name == "TaskTitleButton");
        await recorder.MeasureAsync("task-detail", () => Invoke(title), () => browser.IsTaskDetailOpen).ConfigureAwait(true);
        var detail = view.GetVisualDescendants().OfType<TabControl>().Single(tab => tab.Name == "TaskDetailTabs");
        var original = detail.SelectedIndex;
        var next = original == 0 ? 1 : 0;
        await recorder.MeasureAsync("task-detail-tab", () => detail.SelectedIndex = next,
            () => detail.SelectedIndex == next, detail).ConfigureAwait(true);
        await BackAsync(window, browser, "task-tab", () => detail.SelectedIndex == original, recorder).ConfigureAwait(true);
        await BackAsync(window, browser, "task", () => !browser.IsTaskDetailOpen, recorder).ConfigureAwait(true);
    }

    private static async Task DiagramAsync(Button button, string name, NativeInteractionRecorder recorder)
    {
        var flyout = (WorkspaceFlyout)button.Flyout!;
        var content = (UserControl)flyout.Content!;
        var host = ((Panel)content.Content!).Children.OfType<Grid>().First();
        await recorder.MeasureAsync(name, () => Invoke(button),
            () => flyout.IsOpen && content.IsEffectivelyVisible, content, host).ConfigureAwait(true);
        await recorder.MeasureAsync(name + "-dismiss", flyout.Hide, () => !flyout.IsOpen).ConfigureAwait(true);
    }

    private static async Task ChatAsync(MainWindow window, WorkspaceViewModel model, DesktopChatFixture chat,
        NativeInteractionRecorder recorder)
    {
        var prompt = window.FindControl<TextBox>("ChatPromptBox")!;
        if (!model.IsChatSessionActive)
        {
            var ask = window.GetVisualDescendants().OfType<Button>().First(button => button.CommandParameter is ChatModeId.Ask);
            await recorder.MeasureAsync("chat-start", () => Invoke(ask), () => model.IsChatSessionActive).ConfigureAwait(true);
        }

        prompt.Focus();
        const string prefix = "Review work";
        for (var index = 1; index <= prefix.Length; index++)
        {
            var text = prefix[..index];
            await recorder.MeasureAsync("chat-type", () => prompt.Text = text, () => model.Prompt == text, prompt).ConfigureAwait(true);
        }

        var send = window.FindControl<Button>("SendChatButton")!;
        var context = model.ChatScope!;
        chat.PlaybackContext = context;
        chat.Messages = Enumerable.Range(1, 24).Select(index => new ChatMessage(Guid.NewGuid(), DateTimeOffset.UnixEpoch,
            index % 2 == 0 ? "Agent" : "Owner", $"Message **{index}** with `code`.")).ToArray();
        var reply = new TaskCompletionSource<ChatSnapshot>(TaskCreationOptions.RunContinuationsAsynchronously);
        chat.DelayedResult = reply;
        await recorder.MeasureAsync("chat-send-feedback", () => Invoke(send),
            () => model.IsCurrentConversationWaiting, prompt).ConfigureAwait(true);
        var history = chat.Messages.ToList();
        history.Add(new(Guid.NewGuid(), DateTimeOffset.UnixEpoch, "Agent", "## Status\n\n**Ready** for review."));
        chat.Messages = history;
        await recorder.MeasureAsync("chat-response", () => reply.SetResult(new(context, history, [], [], false)),
            () => !model.IsCurrentConversationWaiting && model.VisibleChatMessages.Count == history.Count).ConfigureAwait(true);
        for (var chunk = 1; chunk <= 4; chunk++)
        {
            var latest = history[^1] with { Text = history[^1].Text + "\n\n- Item " + chunk, };
            history = [.. history.Take(history.Count - 1), latest,];
            chat.Messages = history;
            await recorder.MeasureAsync("chat-update", () => model.RefreshChatCommand.Execute(null),
                () => model.VisibleChatMessages.Count > 0 && model.VisibleChatMessages[^1].Text == latest.Text).ConfigureAwait(true);
        }

        var scroll = window.FindControl<ScrollViewer>("ChatPanelScroll")!;
        Task? poll = null;
        await recorder.MeasureAsync("chat-poll", () => poll = model.RefreshChatCommand.ExecuteAsync(null),
            () => poll!.IsCompletedSuccessfully && model.VisibleChatMessages[^1].Text == history[^1].Text).ConfigureAwait(true);
        await Dispatcher.UIThread.InvokeAsync(scroll.ScrollToEnd, DispatcherPriority.ApplicationIdle);
        await NativeInteractionRecorder.UntilAsync(() => scroll.Offset.Y > 0, "chat scroll origin").ConfigureAwait(true);
        await Dispatcher.UIThread.InvokeAsync(static () => { }, DispatcherPriority.ApplicationIdle);
        await recorder.MeasureAsync("chat-scroll", scroll.ScrollToHome, () => scroll.Offset.Y == 0, scroll).ConfigureAwait(true);
        await recorder.MeasureAsync("chat-bottom", scroll.ScrollToEnd, () => scroll.Offset.Y > 0, scroll).ConfigureAwait(true);
        if (recorder.Iteration == 1)
        {
            recorder.Capture("chat", window);
        }

        chat.DelayedResult = new(TaskCreationOptions.RunContinuationsAsynchronously);
        prompt.Focus();
        prompt.Text = "Continue";
        await NativeInteractionRecorder.UntilAsync(() => model.Prompt == "Continue" && send.IsEffectivelyEnabled, "prompt")
            .ConfigureAwait(true);
        await recorder.MeasureAsync("chat-send-key", () => Press(prompt, Key.Enter, KeyModifiers.Control),
            () => model.IsCurrentConversationWaiting, prompt).ConfigureAwait(true);
        var complete = chat.Messages.Append(new(Guid.NewGuid(), DateTimeOffset.UnixEpoch, "Agent", "Done")).ToArray();
        chat.Messages = complete;
        await recorder.MeasureAsync("chat-key-response", () => chat.DelayedResult.SetResult(new(context, complete, [], [], false)),
            () => !model.IsCurrentConversationWaiting && model.VisibleChatMessages.Count == complete.Length).ConfigureAwait(true);
        chat.DelayedResult = null;
        await recorder.MeasureAsync("chat-close", () => Invoke(window.FindControl<Button>("CloseChatSessionButton")!),
            () => !model.IsChatSessionActive).ConfigureAwait(true);
    }

    private static Task BackAsync(MainWindow window, WorkspaceBrowserViewModel browser, string name,
        Func<bool> ready, NativeInteractionRecorder recorder)
    {
        var back = window.GetVisualDescendants().OfType<Button>().First(button => button.Command == browser.NavigateBackCommand);
        return recorder.MeasureAsync(name + "-back", () => Invoke(back), ready);
    }

    private static void Press(Control control, Key key, KeyModifiers modifiers = KeyModifiers.None)
    {
        control.RaiseEvent(new KeyEventArgs() { RoutedEvent = InputElement.KeyDownEvent, Key = key, KeyModifiers = modifiers, });
    }

    private static void Enter(TextBox input, string text)
    {
        input.Focus();
        input.Text = text;
        input.CaretIndex = text.Length;
        input.RaiseEvent(new KeyEventArgs() { RoutedEvent = InputElement.KeyDownEvent, Key = Key.Enter, });
    }

    private static void Invoke(Button button)
    {
        if (!button.IsEffectivelyVisible || !button.IsEffectivelyEnabled)
        {
            throw new InvalidOperationException($"Unavailable button {button.Name}");
        }

        new ButtonAutomationPeer(button).Invoke();
    }
}