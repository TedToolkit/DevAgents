// -----------------------------------------------------------------------
// <copyright file="WorkspaceNavigationTests.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Globalization;

using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Presenters;
using Avalonia.Controls.Primitives;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;

using DevAgents.Application.Contracts.Dtos;
using DevAgents.Application.Contracts.Services;
using DevAgents.Application.EngineeringTools;
using DevAgents.Application.Repositories;
using DevAgents.Desktop;
using DevAgents.Desktop.Models;
using DevAgents.Desktop.Services;
using DevAgents.Desktop.ViewModels;
using DevAgents.Desktop.Views;

using Material.Icons;

namespace DevAgents.Tests;

internal sealed class WorkspaceNavigationTests
{
    private static readonly string[] _projectTabLabels = ["Issues", "Tasks", "Reviews", "Settings", "Setup",];

    [Test]
    public async Task BuilderConstructsNestedSubgroupsCrossServerSeparationLocalAndDuplicatesAsync()
    {
        var registeredGitHub = new ProjectObservation(
            new(new(RepositoryPlatform.GitHub, new("https://api.github.com/"), 101),
                Guid.NewGuid(), 1, "acme/web", "main", "gh-web", "origin", null,
                new(AssigneeMode.ConnectedAccount, null, [], null), 60),
            null,
            new(IssueSyncState.Fresh, [], new([], [], []), null, null, null, null),
            null);

        var entries = new WorkspaceProjectEntry[]
        {
            WorkspaceNavigationBuilder.CreateEntry(
                new("factory", [new("origin", "engineering/manufacturing/automation/factory", RepositoryPlatform.GitLab,
                    "https://gitlab.example.com/engineering/manufacturing/automation/factory.git"),]),
                null),
            WorkspaceNavigationBuilder.CreateEntry(
                new("shared", [new("origin", "engineering/shared", RepositoryPlatform.GitLab,
                    "https://gitlab.example.com/engineering/shared.git"),]),
                null),
            WorkspaceNavigationBuilder.CreateEntry(
                new("gh-web", [new("origin", "acme/web", RepositoryPlatform.GitHub, "https://github.com/acme/web.git"),]),
                registeredGitHub),
            WorkspaceNavigationBuilder.CreateEntry(
                new("gh-docs", [new("origin", "acme/docs", RepositoryPlatform.GitHub, "https://github.com/acme/docs.git"),]),
                null),
            WorkspaceNavigationBuilder.CreateEntry(
                new("gl-api", [new("origin", "acme/api", RepositoryPlatform.GitLab, "https://gitlab.com/acme/api.git"),]),
                null),
            WorkspaceNavigationBuilder.CreateEntry(
                new("DevAgents", [new("origin", "TedToolkit/DevAgents", RepositoryPlatform.GitHub,
                    "https://github.com/TedToolkit/DevAgents.git"),]),
                null),
            WorkspaceNavigationBuilder.CreateEntry(
                new("DevAgents-B04", [new("origin", "TedToolkit/DevAgents", RepositoryPlatform.GitHub,
                    "https://github.com/TedToolkit/DevAgents.git"),]),
                null),
            WorkspaceNavigationBuilder.CreateEntry(
                new("scratch", []),
                null),
        };

        var (groups, localGroupName) = await DesktopHeadlessAppBuilder.DispatchAsync(() => Task.FromResult(
            (WorkspaceNavigationBuilder.BuildGroups(entries), Localization.Workspace.LocalGitGroup)), CancellationToken.None)
            .ConfigureAwait(false);

        // acme (GitHub), acme (GitLab), engineering (GitLab), TedToolkit (GitHub), Local Git (last)
        await Assert.That(groups.Count).IsEqualTo(5);
        await Assert.That(groups[^1].IsLocal).IsTrue();
        await Assert.That(groups[^1].Name).IsEqualTo(localGroupName);
        await Assert.That(groups[^1].Key).IsEqualTo("local");
        await Assert.That(groups[^1].Icon).IsEqualTo(MaterialIconKind.SourceRepository);
        await Assert.That(groups[^1].Projects.Single().RelativePath).IsEqualTo("scratch");
        await Assert.That(WorkspaceNavigationBuilder.GetRepositoryUrl(entries[2])).IsEqualTo(new Uri("https://github.com/acme/web"));
        await Assert.That(WorkspaceNavigationBuilder.GetRepositoryUrl(entries[0]))
            .IsEqualTo(new Uri("https://gitlab.example.com/engineering/manufacturing/automation/factory"));
        await Assert.That(WorkspaceNavigationBuilder.GetRepositoryUrl(entries[^1])).IsNull();

        // Cross-server separation for same-named "acme"
        var acmeGroups = groups.Where(group => group.Name == "acme").ToArray();
        await Assert.That(acmeGroups.Length).IsEqualTo(2);
        await Assert.That(acmeGroups.Any(group => group.Provider == RepositoryPlatform.GitHub
            && group.Server == "github.com" && group.Projects.Count == 2)).IsTrue();
        await Assert.That(acmeGroups.Any(group => group.Provider == RepositoryPlatform.GitLab
            && group.Server == "gitlab.com" && group.Projects.Count == 1)).IsTrue();

        // Nested GitLab subgroups with Subgroups before Projects in Children
        var engineering = groups.Single(group => group.Name == "engineering");
        await Assert.That(engineering.Icon).IsEqualTo(MaterialIconKind.Gitlab);
        await Assert.That(engineering.Subgroups.Count).IsEqualTo(1);
        await Assert.That(engineering.Projects.Count).IsEqualTo(1);
        await Assert.That(engineering.ProjectCount).IsEqualTo(2);
        await Assert.That(engineering.Children[0]).IsSameReferenceAs(engineering.Subgroups[0]);
        await Assert.That(engineering.Children[1]).IsSameReferenceAs(engineering.Projects[0]);

        var manufacturing = engineering.Subgroups[0];
        await Assert.That(manufacturing.Name).IsEqualTo("manufacturing");
        await Assert.That(manufacturing.Icon).IsEqualTo(MaterialIconKind.FolderOutline);
        var automation = manufacturing.Subgroups[0];
        await Assert.That(automation.Name).IsEqualTo("automation");
        await Assert.That(automation.Icon).IsEqualTo(MaterialIconKind.FolderOutline);
        await Assert.That(automation.Projects.Single().Name).IsEqualTo("factory");

        // Duplicate sibling names disambiguated in DisplayName while preserving Name
        var tedToolkit = groups.Single(group => group.Name == "TedToolkit");
        await Assert.That(tedToolkit.Icon).IsEqualTo(MaterialIconKind.Github);
        await Assert.That(tedToolkit.Projects.Count).IsEqualTo(2);
        await Assert.That(tedToolkit.Projects.All(project => project.Name == "DevAgents")).IsTrue();
        await Assert.That(tedToolkit.Projects.Select(project => project.DisplayName).ToArray())
            .IsEquivalentTo(["DevAgents (DevAgents)", "DevAgents (DevAgents-B04)",]);
    }

    [Test]
    public async Task SingleProjectInsideNestedSubgroupAutoSelectsOnOpenFolderAsync()
    {
        using var fixture = new WorkspaceFixture()
        {
            DiscoveredCheckouts =
            [
                new("factory", [new("origin", "engineering/manufacturing/automation/factory", RepositoryPlatform.GitLab,
                    "https://gitlab.example.com/engineering/manufacturing/automation/factory.git"),]),
            ],
        };
        await DesktopHeadlessAppBuilder.DispatchAsync<bool>(async () =>
        {
            var model = new WorkspaceBrowserViewModel(fixture.Service);
            await model.OpenFolderAsync(fixture.Root).ConfigureAwait(true);

            await Assert.That(model.Groups.Count).IsEqualTo(1);
            await Assert.That(model.SelectedEntry).IsNotNull();
            await Assert.That(model.SelectedEntry!.Name).IsEqualTo("factory");
            await Assert.That(model.SelectedGroup).IsNotNull();
            await Assert.That(model.SelectedGroup!.NamespacePath).IsEqualTo("engineering/manufacturing/automation");
            await Assert.That(model.SelectedNavigation).IsSameReferenceAs(model.SelectedEntry);
            await Assert.That(model.ShowManagement).IsFalse();
            return true;
        }, CancellationToken.None).ConfigureAwait(false);
    }

    [Test]
    public async Task MainWindowNavigationTreeBreadcrumbsScopesRefreshAndLocalizationWorkEndToEndAsync()
    {
        using var fixture = new WorkspaceFixture()
        {
            DiscoveredCheckouts =
            [
                new("repo", [new("origin", "owner/repo", RepositoryPlatform.GitHub, "https://github.com/owner/repo.git"),]),
                new("factory", [new("origin", "engineering/manufacturing/automation/factory", RepositoryPlatform.GitLab,
                    "https://gitlab.example.com/engineering/manufacturing/automation/factory.git"),]),
                new("local-tool", []),
            ],
        };
        await fixture.RegisterAsync().ConfigureAwait(false);

        await DesktopHeadlessAppBuilder.DispatchAsync<bool>(async () =>
        {
            var runtimeFixture = new RuntimeFixture();
            using var runtime = runtimeFixture.CreateService();
            using var appearance = new AppearanceFixture().CreateService();
            var repositories = new RepositoryCatalog([]);
            var tools = new EngineeringToolsService(new StubPassenger());
            var model = new WorkspaceViewModel(repositories, new DesktopChatFixture(),
                runtime, tools, fixture.Service, appearance);
            var window = new MainWindow() { DataContext = model, };
            var closed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            window.Closed += (_, _) => closed.TrySetResult();
            window.Show();
            try
            {
                await model.Browser.OpenFolderAsync(fixture.Root).ConfigureAwait(true);
                Dispatcher.UIThread.RunJobs();

                var tree = window.FindControl<TreeView>("NavigationTree");
                await Assert.That(tree).IsNotNull();
                await Assert.That(model.Browser.NavigationRoots.Length).IsEqualTo(3);

                // Select a nested subgroup via NavigationTree.SelectedItem
                var engineering = model.Browser.Groups.Single(group => group.Name == "engineering");
                var manufacturing = engineering.Subgroups.Single();
                tree!.SelectedItem = manufacturing;
                Dispatcher.UIThread.RunJobs();

                await Assert.That(model.Browser.SelectedGroup).IsSameReferenceAs(manufacturing);
                await Assert.That(model.Browser.SelectedEntry).IsNull();
                await Assert.That(model.Browser.ShowManagement).IsTrue();
                await Assert.That(model.Browser.ScopeTitle).IsEqualTo("manufacturing");
                await Assert.That(model.Browser.ScopeSubgroups.Count).IsEqualTo(1);
                await Assert.That(model.Browser.ScopeSubgroups[0].Name).IsEqualTo("automation");
                await Assert.That(model.Browser.VisibleProjectGroups.Count).IsEqualTo(1);
                await Assert.That(model.HeaderBreadcrumbs.Select(crumb => crumb.Label).ToArray())
                    .IsEquivalentTo(["engineering", "manufacturing",]);
                await Assert.That(model.HeaderBreadcrumbs[0].IsLink).IsTrue();
                await Assert.That(model.HeaderBreadcrumbs[1].IsLink).IsFalse();

                // Select a project via NavigationTree.SelectedItem
                var automation = manufacturing.Subgroups.Single();
                var factory = automation.Projects.Single();
                tree.SelectedItem = factory;
                Dispatcher.UIThread.RunJobs();

                await Assert.That(model.Browser.SelectedEntry).IsSameReferenceAs(factory);
                await Assert.That(model.Browser.ShowManagement).IsFalse();
                await Assert.That(model.Browser.ScopeTitle).IsEqualTo("factory");
                await Assert.That(model.HeaderBreadcrumbs.Select(crumb => crumb.Label).ToArray())
                    .IsEquivalentTo(["engineering", "manufacturing", "automation", "factory",]);

                // Click ancestor breadcrumb to navigate back to group scope
                model.HeaderBreadcrumbs[1].Navigate!.Execute(null);
                Dispatcher.UIThread.RunJobs();
                await Assert.That(model.Browser.SelectedEntry).IsNull();
                await Assert.That(model.Browser.SelectedGroup).IsSameReferenceAs(manufacturing);
                await Assert.That(model.Browser.ShowManagement).IsTrue();

                // Select registered project, switch to Reviews, then OpenTasks preserves scope
                var ownerProject = model.Browser.Groups.Single(group => group.Name == "owner").Projects.Single();
                tree.SelectedItem = ownerProject;
                Dispatcher.UIThread.RunJobs();
                window.UpdateLayout();
                var selectedRow = tree.GetVisualDescendants().OfType<TreeViewItem>()
                    .Single(item => ReferenceEquals(item.DataContext, ownerProject));
                var selectionBorder = selectedRow.GetVisualDescendants().OfType<Border>()
                    .First(border => border.Name == "SelectionBorder");
                await Assert.That(selectionBorder.BorderThickness.Left).IsEqualTo(3);
                await Assert.That(((ISolidColorBrush)selectionBorder.Background!).Color).IsEqualTo(Color.Parse("#DCE8FC"));
                await Assert.That(((ISolidColorBrush)selectionBorder.BorderBrush!).Color).IsEqualTo(Color.Parse("#3769B9"));
                await Assert.That(((ISolidColorBrush)selectedRow.Foreground!).Color).IsEqualTo(Color.Parse("#334762"));

                model.OpenReviewsCommand.Execute(null);
                Dispatcher.UIThread.RunJobs();
                await Assert.That(model.ShowReviews).IsTrue();
                await Assert.That(model.HeaderBreadcrumbs.Select(crumb => crumb.Label).ToArray())
                    .IsEquivalentTo(["owner", "repo", "Reviews",]);

                model.OpenTasksCommand.Execute(null);
                Dispatcher.UIThread.RunJobs();
                await Assert.That(model.ShowTasks).IsTrue();
                await Assert.That(model.Browser.SelectedEntry).IsSameReferenceAs(ownerProject);
                await Assert.That(model.Browser.ShowManagement).IsFalse();
                for (var index = 0; index < _projectTabLabels.Length; index++)
                {
                    model.Browser.SelectedProjectTab = index;
                    await Assert.That(model.HeaderBreadcrumbs[^1].Label).IsEqualTo(_projectTabLabels[index]);
                }

                model.Browser.SelectedProjectTab = 0;

                // Refresh preserves selected project in NavigationRoots/SelectedNavigation
                await model.Browser.DiscoverCommand.ExecuteAsync(null).ConfigureAwait(true);
                Dispatcher.UIThread.RunJobs();
                await Assert.That(model.Browser.SelectedEntry?.RelativePath).IsEqualTo("repo");
                await Assert.That(model.Browser.SelectedNavigation).IsSameReferenceAs(model.Browser.SelectedEntry);

                // Live language switch updates Local Git group and project counts
                model.SelectedLanguage = model.LanguageOptions.Single(option => option.Value == AppearanceLanguage.SimplifiedChinese);
                await Task.Delay(50).ConfigureAwait(true);
                Dispatcher.UIThread.RunJobs();
                await Assert.That(model.Browser.Groups.Single(group => group.IsLocal).Name).IsEqualTo("本地 Git");
                var engAfterZh = model.Browser.Groups.Single(group => group.Name == "engineering");
                model.Browser.SelectGroupCommand.Execute(engAfterZh);
                Dispatcher.UIThread.RunJobs();
                await Assert.That(model.Browser.ScopeSubgroups[0].Tooltip).Contains("1 个项目", StringComparison.Ordinal);

                // Switch back to English and Workspace Home
                model.SelectedLanguage = model.LanguageOptions.Single(option => option.Value == AppearanceLanguage.English);
                await Task.Delay(50).ConfigureAwait(true);
                Dispatcher.UIThread.RunJobs();
                model.OpenWorkspaceHomeCommand.Execute(null);
                Dispatcher.UIThread.RunJobs();
                await Assert.That(model.Browser.SelectedGroup).IsNull();
                await Assert.That(model.Browser.SelectedEntry).IsNull();
                await Assert.That(model.Browser.SelectedNavigation).IsNull();
                await Assert.That(model.HeaderBreadcrumbs.Count).IsEqualTo(0);

                await model.StopAsync().ConfigureAwait(true);
            }
            finally
            {
                window.Close();
                await closed.Task.WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(true);
            }

            return true;
        }, CancellationToken.None).ConfigureAwait(false);
    }

    private sealed class StubPassenger : IEngineeringToolLocator
    {
        public string FindPassenger()
        {
            return "Passenger";
        }
    }

    [Test]
    public async Task NavigationSearchFiltersTreeAndPreservesSelectionAsync()
    {
        using var fixture = new WorkspaceFixture()
        {
            DiscoveredCheckouts =
            [
                new("repo", [new("origin", "owner/repo", RepositoryPlatform.GitHub, "https://github.com/owner/repo.git"),]),
                new("factory", [new("origin", "engineering/manufacturing/automation/factory", RepositoryPlatform.GitLab,
                    "https://gitlab.example.com/engineering/manufacturing/automation/factory.git"),]),
                new("local-tool", []),
            ],
        };
        await DesktopHeadlessAppBuilder.DispatchAsync<bool>(async () =>
        {
            var runtimeFixture = new RuntimeFixture();
            using var runtime = runtimeFixture.CreateService();
            using var appearance = new AppearanceFixture().CreateService();
            var repositories = new RepositoryCatalog([]);
            var tools = new EngineeringToolsService(new StubPassenger());
            var model = new WorkspaceViewModel(repositories, new DesktopChatFixture(),
                runtime, tools, fixture.Service, appearance);
            var window = new MainWindow() { DataContext = model, };
            var closed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            window.Closed += (_, _) => closed.TrySetResult();
            window.Show();
            try
            {
                await model.Browser.OpenFolderAsync(fixture.Root).ConfigureAwait(true);
                Dispatcher.UIThread.RunJobs();

                var searchBox = window.FindControl<TextBox>("NavigationSearchBox");
                await Assert.That(searchBox).IsNotNull();

                var ownerProject = model.Browser.Groups.Single(group => group.Name == "owner").Projects.Single();
                model.Browser.SelectEntryCommand.Execute(ownerProject);
                Dispatcher.UIThread.RunJobs();

                // Filter by nested project name
                model.Browser.NavigationSearch = "factory";
                Dispatcher.UIThread.RunJobs();
                await Assert.That(model.Browser.NavigationRoots.Length).IsEqualTo(1);
                var eng = (WorkspaceProjectGroup)model.Browser.NavigationRoots[0];
                await Assert.That(eng.ProjectCount).IsEqualTo(1);
                await Assert.That(model.Browser.SelectedEntry).IsSameReferenceAs(ownerProject);
                await Assert.That(model.Browser.SelectedNavigation).IsNull();

                // Filter by subgroup name keeps descendant projects
                model.Browser.NavigationSearch = "manufacturing";
                Dispatcher.UIThread.RunJobs();
                await Assert.That(model.Browser.NavigationRoots.Length).IsEqualTo(1);
                var filteredEng = (WorkspaceProjectGroup)model.Browser.NavigationRoots[0];
                await Assert.That(filteredEng.Subgroups.Single().Name).IsEqualTo("manufacturing");
                await Assert.That(filteredEng.ProjectCount).IsEqualTo(1);

                // Clear search restores full tree and re-syncs SelectedNavigation
                model.Browser.NavigationSearch = "";
                Dispatcher.UIThread.RunJobs();
                await Assert.That(model.Browser.NavigationRoots.Length).IsEqualTo(3);
                await Assert.That(model.Browser.SelectedEntry).IsSameReferenceAs(ownerProject);
                await Assert.That(model.Browser.SelectedNavigation).IsSameReferenceAs(ownerProject);

                await model.StopAsync().ConfigureAwait(true);
            }
            finally
            {
                window.Close();
                await closed.Task.WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(true);
            }

            return true;
        }, CancellationToken.None).ConfigureAwait(false);
    }

    [Test]
    public async Task ObservationRefreshDoesNotRebuildNavigationRootsAsync()
    {
        using var fixture = new WorkspaceFixture()
        {
            DiscoveredCheckouts =
            [
                new("repo", [new("origin", "owner/repo", RepositoryPlatform.GitHub, "https://github.com/owner/repo.git"),]),
                new("other", [new("origin", "owner/other", RepositoryPlatform.GitHub, "https://github.com/owner/other.git"),]),
            ],
        };
        await fixture.RegisterAsync().ConfigureAwait(false);

        await DesktopHeadlessAppBuilder.DispatchAsync<bool>(async () =>
        {
            var model = new WorkspaceBrowserViewModel(fixture.Service);
            using var cancellation = new CancellationTokenSource();
            var monitor = model.MonitorAsync(cancellation.Token);
            try
            {
                var ownerProject = model.Groups.Single(group => group.Name == "owner")
                    .Projects.Single(project => project.RelativePath == "repo");
                model.SelectEntryCommand.Execute(ownerProject);
                Dispatcher.UIThread.RunJobs();

                var initialRoots = model.NavigationRoots;
                var rootsChangedCount = 0;
                model.PropertyChanged += (_, args) =>
                {
                    if (args.PropertyName != nameof(WorkspaceBrowserViewModel.NavigationRoots))
                    {
                        return;
                    }

                    rootsChangedCount++;
                };

                fixture.Issues =
                [
                    new(91, 1, "Work", "Description", new Uri("https://github.com/owner/repo/issues/1"), "open", null,
                        [new(7, "owner"),], [new(3, "bug", "123456"),], null, DateTimeOffset.UnixEpoch),
                    new(92, 2, "Updated Issue", "Second", new Uri("https://github.com/owner/repo/issues/2"), "open", null,
                        [new(7, "owner"),], [], null, DateTimeOffset.UnixEpoch),
                ];

                await model.RefreshCommand.ExecuteAsync(null).ConfigureAwait(true);
                Dispatcher.UIThread.RunJobs();

                await Assert.That(rootsChangedCount).IsEqualTo(0);
                await Assert.That(model.NavigationRoots).IsSameReferenceAs(initialRoots);
                await Assert.That(model.VisibleIssues.Count).IsEqualTo(2);
            }
            finally
            {
                await cancellation.CancelAsync().ConfigureAwait(true);
                await monitor.ConfigureAwait(true);
            }

            return true;
        }, CancellationToken.None).ConfigureAwait(false);
    }

    [Test]
    public async Task SplittersAreConfiguredAndSidebarWidthPersistsAcrossToggleAsync()
    {
        using var fixture = new WorkspaceFixture()
        {
            DiscoveredCheckouts =
            [
                .. Enumerable.Range(1, 40).Select(index => new GitCheckout(
                    $"repo-{index.ToString("D2", CultureInfo.InvariantCulture)}",
                    [
                        new("origin", $"owner/repo-{index.ToString("D2", CultureInfo.InvariantCulture)}",
                            RepositoryPlatform.GitHub,
                            $"https://github.com/owner/repo-{index.ToString("D2", CultureInfo.InvariantCulture)}.git"),
                    ])),
            ],
        };
        await DesktopHeadlessAppBuilder.DispatchAsync<bool>(async () =>
        {
            var runtimeFixture = new RuntimeFixture();
            using var runtime = runtimeFixture.CreateService();
            using var appearance = new AppearanceFixture().CreateService();
            var repositories = new RepositoryCatalog([]);
            var tools = new EngineeringToolsService(new StubPassenger());
            var model = new WorkspaceViewModel(repositories, new DesktopChatFixture(),
                runtime, tools, fixture.Service, appearance);
            var window = new MainWindow() { DataContext = model, };
            var closed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            window.Closed += (_, _) => closed.TrySetResult();
            window.Show();
            try
            {
                await model.Browser.OpenFolderAsync(fixture.Root).ConfigureAwait(true);
                Dispatcher.UIThread.RunJobs();

                var splitView = window.FindControl<SplitView>("NavigationSplitView");
                var paneContent = window.FindControl<Grid>("NavigationPaneContent");
                var navSplitter = window.FindControl<Thumb>("NavigationSplitter");
                var chatSplitter = window.FindControl<Thumb>("ChatSplitter");
                var chatSplitView = window.FindControl<SplitView>("ChatSplitView");
                var tree = window.FindControl<TreeView>("NavigationTree");
                await Assert.That(splitView).IsNotNull();
                await Assert.That(paneContent).IsNotNull();
                await Assert.That(navSplitter).IsNotNull();
                await Assert.That(chatSplitter).IsNotNull();
                await Assert.That(chatSplitView).IsNotNull();
                await Assert.That(tree).IsNotNull();
                var paneRoot = splitView!.GetVisualDescendants().OfType<Panel>()
                    .FirstOrDefault(panel => panel.Name == "PART_PaneRoot");
                var gripLine = navSplitter!.GetVisualDescendants().OfType<Border>()
                    .FirstOrDefault(border => border.Name == "PART_GripLine");
                var chatPanel = window.FindControl<Border>("ChatPanel");
                var chatGripLine = chatSplitter!.GetVisualDescendants().OfType<Border>()
                    .FirstOrDefault(border => border.Name == "PART_GripLine");
                await Assert.That(paneRoot).IsNotNull();
                await Assert.That(gripLine).IsNotNull();
                await Assert.That(gripLine!.Opacity).IsEqualTo(0);
                await Assert.That(navSplitter.GetVisualChildren().Any()).IsTrue();
                await Assert.That(chatPanel).IsNotNull();
                await Assert.That(chatGripLine).IsNotNull();
                await Assert.That(chatGripLine!.Opacity).IsEqualTo(0);
                await Assert.That(chatGripLine.HorizontalAlignment).IsEqualTo(HorizontalAlignment.Left);
                await Assert.That(Math.Abs(chatPanel!.Bounds.Width - 390)).IsLessThan(1);
                await Assert.That(splitView.DisplayMode).IsEqualTo(SplitViewDisplayMode.Inline);
                await Assert.That(splitView.IsPaneOpen).IsTrue();
                await Assert.That(splitView.CompactPaneLength).IsEqualTo(0);
                await Assert.That(splitView.OpenPaneLength).IsEqualTo(270);
                await Assert.That(paneContent!.Width).IsEqualTo(270);
                await Assert.That(paneContent.HorizontalAlignment).IsEqualTo(HorizontalAlignment.Right);
                await Assert.That(Math.Abs(paneRoot!.Bounds.Width - 270)).IsLessThan(1);
                await Assert.That(ScrollViewer.GetVerticalScrollBarVisibility(tree!))
                    .IsEqualTo(ScrollBarVisibility.Hidden);
                await Assert.That(ScrollViewer.GetHorizontalScrollBarVisibility(tree!))
                    .IsEqualTo(ScrollBarVisibility.Disabled);
                await Assert.That(ScrollViewer.GetAllowAutoHide(tree!)).IsFalse();
                var scrollViewer = tree!.GetVisualDescendants().OfType<ScrollViewer>().FirstOrDefault();
                var presenter = tree.GetVisualDescendants()
                    .OfType<ScrollContentPresenter>()
                    .FirstOrDefault(item => item.Name == "PART_ContentPresenter");
                var verticalScrollBar = tree.GetVisualDescendants()
                    .OfType<ScrollBar>()
                    .FirstOrDefault(bar => bar.Orientation == Orientation.Vertical);
                await Assert.That(scrollViewer).IsNotNull();
                await Assert.That(presenter).IsNotNull();
                await Assert.That(verticalScrollBar).IsNotNull();
                await Assert.That(scrollViewer!.Extent.Height).IsGreaterThan(scrollViewer.Viewport.Height);
                await Assert.That(verticalScrollBar!.IsVisible).IsFalse();
                await Assert.That(Math.Abs(presenter!.Bounds.Width - scrollViewer.Bounds.Width)).IsLessThan(1);

                var treePoint = tree.TranslatePoint(new Point(20, 20), window);
                await Assert.That(treePoint.HasValue).IsTrue();
                window.MouseMove(treePoint!.Value);
                Dispatcher.UIThread.RunJobs();
                await Assert.That(tree.IsPointerOver).IsTrue();
                await Assert.That(ScrollViewer.GetVerticalScrollBarVisibility(tree))
                    .IsEqualTo(ScrollBarVisibility.Auto);
                await Assert.That(verticalScrollBar.IsVisible).IsTrue();
                await Assert.That(verticalScrollBar.Bounds.Width).IsGreaterThan(0);
                await Assert.That(presenter.Bounds.Right).IsLessThanOrEqualTo(verticalScrollBar.Bounds.Left + 0.5);
                await Assert.That(presenter.Bounds.Width).IsLessThan(scrollViewer.Bounds.Width);

                window.MouseMove(new Point(window.Bounds.Width - 20, window.Bounds.Height - 20));
                Dispatcher.UIThread.RunJobs();
                await Assert.That(tree.IsPointerOver).IsFalse();
                await Assert.That(ScrollViewer.GetVerticalScrollBarVisibility(tree))
                    .IsEqualTo(ScrollBarVisibility.Hidden);
                await Assert.That(verticalScrollBar.IsVisible).IsFalse();
                await Assert.That(Math.Abs(presenter.Bounds.Width - scrollViewer.Bounds.Width)).IsLessThan(1);

                var splitterCenter = navSplitter.TranslatePoint(
                    new Point(navSplitter.Bounds.Width / 2, navSplitter.Bounds.Height / 2), window);
                await Assert.That(splitterCenter.HasValue).IsTrue();
                window.MouseDown(splitterCenter!.Value, MouseButton.Left);
                Dispatcher.UIThread.RunJobs();
                await Assert.That(splitView.Classes.Contains("resizing")).IsTrue();
                window.MouseMove(new Point(splitterCenter.Value.X + 70, splitterCenter.Value.Y),
                    RawInputModifiers.LeftMouseButton);
                Dispatcher.UIThread.RunJobs();
                window.MouseUp(new Point(splitterCenter.Value.X + 70, splitterCenter.Value.Y), MouseButton.Left);
                Dispatcher.UIThread.RunJobs();
                await Assert.That(splitView.Classes.Contains("resizing")).IsFalse();
                await Assert.That(Math.Abs(model.NavigationPaneLength - 340)).IsLessThan(1);
                await Assert.That(Math.Abs(splitView.OpenPaneLength - 340)).IsLessThan(1);
                await Assert.That(Math.Abs(paneContent.Width - 340)).IsLessThan(1);
                await Assert.That(Math.Abs(paneRoot.Bounds.Width - 340)).IsLessThan(1);

                var updatedCenter = navSplitter.TranslatePoint(
                    new Point(navSplitter.Bounds.Width / 2, navSplitter.Bounds.Height / 2), window);
                await Assert.That(updatedCenter.HasValue).IsTrue();
                window.MouseDown(updatedCenter!.Value, MouseButton.Left);
                Dispatcher.UIThread.RunJobs();
                window.MouseMove(new Point(updatedCenter.Value.X - 80, updatedCenter.Value.Y),
                    RawInputModifiers.LeftMouseButton);
                Dispatcher.UIThread.RunJobs();
                window.MouseUp(new Point(updatedCenter.Value.X - 80, updatedCenter.Value.Y), MouseButton.Left);
                Dispatcher.UIThread.RunJobs();
                await Assert.That(Math.Abs(model.NavigationPaneLength - 260)).IsLessThan(1);
                await Assert.That(Math.Abs(splitView.OpenPaneLength - 260)).IsLessThan(1);
                await Assert.That(Math.Abs(paneContent.Width - 260)).IsLessThan(1);
                await Assert.That(Math.Abs(paneRoot.Bounds.Width - 260)).IsLessThan(1);

                model.ToggleNavigationCommand.Execute(null);
                Dispatcher.UIThread.RunJobs();
                await Assert.That(model.ShowNavigation).IsFalse();
                await Assert.That(splitView.IsPaneOpen).IsFalse();

                model.ToggleNavigationCommand.Execute(null);
                Dispatcher.UIThread.RunJobs();
                await Assert.That(model.ShowNavigation).IsTrue();
                await Assert.That(splitView.IsPaneOpen).IsTrue();
                await Assert.That(Math.Abs(splitView.OpenPaneLength - 260)).IsLessThan(1);

                var chatCenter = chatSplitter.TranslatePoint(
                    new Point(chatSplitter.Bounds.Width / 2, chatSplitter.Bounds.Height / 2), window);
                await Assert.That(chatCenter.HasValue).IsTrue();
                window.MouseDown(chatCenter!.Value, MouseButton.Left);
                Dispatcher.UIThread.RunJobs();
                window.MouseMove(new Point(chatCenter.Value.X - 70, chatCenter.Value.Y),
                    RawInputModifiers.LeftMouseButton);
                Dispatcher.UIThread.RunJobs();
                window.MouseUp(new Point(chatCenter.Value.X - 70, chatCenter.Value.Y), MouseButton.Left);
                Dispatcher.UIThread.RunJobs();
                await Assert.That(Math.Abs(chatPanel.Bounds.Width - 460)).IsLessThan(1);

                var updatedChatCenter = chatSplitter.TranslatePoint(
                    new Point(chatSplitter.Bounds.Width / 2, chatSplitter.Bounds.Height / 2), window);
                await Assert.That(updatedChatCenter.HasValue).IsTrue();
                window.MouseDown(updatedChatCenter!.Value, MouseButton.Left);
                Dispatcher.UIThread.RunJobs();
                window.MouseMove(new Point(updatedChatCenter.Value.X + 80, updatedChatCenter.Value.Y),
                    RawInputModifiers.LeftMouseButton);
                Dispatcher.UIThread.RunJobs();
                window.MouseUp(new Point(updatedChatCenter.Value.X + 80, updatedChatCenter.Value.Y), MouseButton.Left);
                Dispatcher.UIThread.RunJobs();
                await Assert.That(Math.Abs(chatPanel.Bounds.Width - 380)).IsLessThan(1);
                var chatToggle = window.FindControl<Button>("ToggleChatButton")!;
                var settingsButton = window.FindControl<Button>("ApplicationSettingsButton")!;
                var titleGroup = window.FindControl<StackPanel>("TitleBarActions")!;
                await Assert.That(titleGroup.Children.IndexOf(settingsButton)).IsLessThan(titleGroup.Children.IndexOf(chatToggle));
                await Assert.That(titleGroup.FlowDirection).IsEqualTo(FlowDirection.LeftToRight);
                await Assert.That(settingsButton.VerticalAlignment).IsEqualTo(chatToggle.VerticalAlignment);
                await Assert.That(settingsButton.VerticalContentAlignment).IsEqualTo(chatToggle.VerticalContentAlignment);
                chatToggle.Command!.Execute(null);
                Dispatcher.UIThread.RunJobs();
                await Assert.That(model.ShowChat).IsFalse();
                await Assert.That(chatSplitView!.IsPaneOpen).IsFalse();
                await Assert.That(model.ChatPaneLength).IsEqualTo(380);
                chatToggle.Command.Execute(null);
                Dispatcher.UIThread.RunJobs();
                await Assert.That(model.ShowChat).IsTrue();
                await Assert.That(chatSplitView.IsPaneOpen).IsTrue();
                await Assert.That(chatSplitView.OpenPaneLength).IsEqualTo(380);

                window.Width = window.MinWidth;
                Dispatcher.UIThread.RunJobs();
                window.UpdateLayout();
                var workspace = window.FindControl<Grid>("OpenWorkspaceSurface")!;
                model.ResizeChat(1000);
                model.ResizeNavigation(1000);
                await Assert.That(model.NavigationPaneLength + model.ChatPaneLength + 360 <= workspace.Bounds.Width + 1).IsTrue();
                model.ToggleChatCommand.Execute(null);
                model.ResizeNavigation(1000);
                model.ToggleChatCommand.Execute(null);
                await Assert.That(model.NavigationPaneLength + model.ChatPaneLength + 360 <= workspace.Bounds.Width + 1).IsTrue();

                await model.StopAsync().ConfigureAwait(true);
            }
            finally
            {
                window.Close();
                await closed.Task.WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(true);
            }

            return true;
        }, CancellationToken.None).ConfigureAwait(false);
    }

    [Test]
    public async Task WelcomeRecentWorkspaceOpensOnSingleClickWithoutSelectionAsync()
    {
        using var fixture = new WorkspaceFixture() { DiscoverCheckout = true, };
        await fixture.Service.OpenAsync(fixture.Root, CancellationToken.None).ConfigureAwait(false);
        await fixture.Service.CloseAsync(CancellationToken.None).ConfigureAwait(false);

        await DesktopHeadlessAppBuilder.DispatchAsync<bool>(async () =>
        {
            var model = new WorkspaceBrowserViewModel(fixture.Service);
            var view = new WorkspaceWelcomeView() { DataContext = model, };
            var window = new Window() { Content = view, };
            using var cancellation = new CancellationTokenSource();
            var recentsReady = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var opened = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            model.PropertyChanged += (_, args) =>
            {
                switch (args.PropertyName)
                {
                    case nameof(WorkspaceBrowserViewModel.HasRecentWorkspaces) when model.HasRecentWorkspaces:
                        recentsReady.TrySetResult();
                        break;

                    case nameof(WorkspaceBrowserViewModel.IsOpen) when model.IsOpen:
                        opened.TrySetResult();
                        break;
                }
            };
            var monitor = model.MonitorAsync(cancellation.Token);
            window.Show();
            try
            {
                await recentsReady.Task.WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(true);
                Dispatcher.UIThread.RunJobs();

                await Assert.That(view.GetVisualDescendants().OfType<ListBox>().Any()).IsFalse();
                var recentList = view.FindControl<ItemsControl>("RecentList");
                await Assert.That(recentList).IsNotNull();
                var button = recentList!.GetVisualDescendants().OfType<Button>().Single();

                await Assert.That(model.IsOpen).IsFalse();
                button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                await opened.Task.WaitAsync(TimeSpan.FromSeconds(10)).ConfigureAwait(true);

                await Assert.That(model.IsOpen).IsTrue();
                await Assert.That(model.RootDirectory).IsEqualTo(
                    DevAgents.Application.Workspaces.WorkspacePaths.Resolve(fixture.Root, "."));
            }
            finally
            {
                await cancellation.CancelAsync().ConfigureAwait(true);
                await monitor.ConfigureAwait(true);
                window.Close();
            }

            return true;
        }, CancellationToken.None).ConfigureAwait(false);
    }
}