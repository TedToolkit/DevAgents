// -----------------------------------------------------------------------
// <copyright file="GitLabDesktopTests.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Controls.Templates;
using Avalonia.Data;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;

using DevAgents.Application.Contracts.Dtos;
using DevAgents.Application.Contracts.Services;
using DevAgents.Desktop.ViewModels;
using DevAgents.Desktop.Views;

namespace DevAgents.Tests;

internal sealed class GitLabDesktopTests
{
    [Test]
    public async Task RootDisplaysDirectoryAndEachCompletedProjectBeforeSlowSiblingAsync()
    {
        using var fixture = new WorkspaceFixture(RepositoryPlatform.GitLab);
        await fixture.Service.OpenAsync(fixture.Root, CancellationToken.None).ConfigureAwait(false);
        await fixture.Service.ConnectAsync("group-test-token", true, null, CancellationToken.None, null, RepositoryPlatform.GitLab,
            "https://gitlab.com").ConfigureAwait(false);
        var connection = fixture.Service.State.Connections.Single().Connection;
        await fixture.Service.CloseAsync(CancellationToken.None).ConfigureAwait(false);
        fixture.DiscoveredCheckouts =
        [
            new("repo", [new("origin", "group/sub/repo", RepositoryPlatform.GitLab, "https://gitlab.com/group/sub/repo.git"),]),
            new("other", [new("origin", "group/sub/other", RepositoryPlatform.GitLab, "https://gitlab.com/group/sub/other.git"),]),
        ];
        var first = new RepositoryIdentity(RepositoryPlatform.GitLab, connection.ApiBaseUri, 142);
        var second = new RepositoryIdentity(RepositoryPlatform.GitLab, connection.ApiBaseUri, 143);
        await fixture.WriteLegacyManifestAsync(new(1, Guid.NewGuid(),
        [
            new(first, connection.Id, 103, "group/sub/repo", "main", "repo", "origin", null, IssueIntakeRule.Default, 60),
            new(second, connection.Id, 103, "group/sub/other", "main", "other", "origin", null, IssueIntakeRule.Default, 60),
        ], [connection,]), CancellationToken.None).ConfigureAwait(false);
        fixture.GitLabProvider.RepositoryById = id => fixture.GitLabProvider.Repository with
        {
            Id = id,
            FullName = id == first.RepositoryId ? "group/sub/repo" : "group/sub/other",
        };
        fixture.GitLabProvider.IssuesByRepository = id =>
        [
            fixture.GitLabProvider.Issues.Single() with
            {
                Id = id + 1000,
                Url = new(id == first.RepositoryId ? "https://gitlab.com/group/sub/repo/-/issues/1"
                    : "https://gitlab.com/group/sub/other/-/issues/1"),
            },
        ];
        await fixture.Service.OpenAsync(fixture.Root, CancellationToken.None).ConfigureAwait(false);
        await fixture.Service.RefreshDueAsync(CancellationToken.None).ConfigureAwait(false);
        await fixture.Service.CloseAsync(CancellationToken.None).ConfigureAwait(false);
        var releaseSlowProject = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var slowProjectStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        fixture.GitLabProvider.IssueGateByRepository = id =>
        {
            if (id != second.RepositoryId)
            {
                return Task.CompletedTask;
            }

            slowProjectStarted.TrySetResult();
            return releaseSlowProject.Task;
        };
        await DesktopHeadlessAppBuilder.DispatchAsync<bool>(async () =>
        {
            var model = new WorkspaceBrowserViewModel(fixture.Service);
            using var cancellation = new CancellationTokenSource();
            var monitor = model.MonitorAsync(cancellation.Token);
            try
            {
                await slowProjectStarted.Task.WaitAsync(TimeSpan.FromSeconds(10)).ConfigureAwait(true);
                var projects = model.RegisteredWorkspaceNodes.Single().Groups.SelectMany(group => group.AllProjects).ToArray();
                await Assert.That(projects.Length).IsEqualTo(2);
                var deadline = DateTimeOffset.UtcNow.AddSeconds(10);
                while (model.VisibleIssues.Count == 0 && DateTimeOffset.UtcNow < deadline)
                {
                    await Task.Delay(10).ConfigureAwait(true);
                }

                await Assert.That(model.VisibleIssues.Single().Issue.Id).IsEqualTo(first.RepositoryId + 1000);
                await Assert.That(model.IsCatalogLoading).IsTrue();
                releaseSlowProject.TrySetResult();
                deadline = DateTimeOffset.UtcNow.AddSeconds(10);
                while (model.VisibleIssues.Count < 2 && DateTimeOffset.UtcNow < deadline)
                {
                    await Task.Delay(10).ConfigureAwait(true);
                }

                await Assert.That(model.VisibleIssues.Count).IsEqualTo(2);
                await Assert.That(model.RegisteredWorkspaceNodes.Single().Groups.SelectMany(group => group.AllProjects).ToArray())
                    .IsEquivalentTo(projects);
                await Assert.That(fixture.Service.State.Root).IsNull();
            }
            finally
            {
                releaseSlowProject.TrySetResult();
                await cancellation.CancelAsync().ConfigureAwait(true);
                await monitor.ConfigureAwait(true);
            }

            return true;
        }, CancellationToken.None).ConfigureAwait(false);
    }

    [Test]
    public async Task GroupAggregatesDistinctLegacyProjectsSharingAStateIdAsync()
    {
        using var fixture = new WorkspaceFixture(RepositoryPlatform.GitLab);
        await fixture.Service.OpenAsync(fixture.Root, CancellationToken.None).ConfigureAwait(false);
        await fixture.Service.ConnectAsync("group-test-token", true, null, CancellationToken.None, null, RepositoryPlatform.GitLab,
            "https://gitlab.com").ConfigureAwait(false);
        var connection = fixture.Service.State.Connections.Single().Connection;
        await fixture.Service.CloseAsync(CancellationToken.None).ConfigureAwait(false);

        fixture.DiscoveredCheckouts =
        [
            new("repo", [new("origin", "group/sub/repo", RepositoryPlatform.GitLab, "https://gitlab.com/group/sub/repo.git"),]),
            new("other", [new("origin", "group/sub/other", RepositoryPlatform.GitLab, "https://gitlab.com/group/sub/other.git"),]),
        ];
        var first = new RepositoryIdentity(RepositoryPlatform.GitLab, connection.ApiBaseUri, 142);
        var second = new RepositoryIdentity(RepositoryPlatform.GitLab, connection.ApiBaseUri, 143);
        var legacyId = Guid.NewGuid();
        var legacy = new WorkspaceManifest(1, legacyId,
        [
            new(first, connection.Id, 103, "group/sub/repo", "main", "repo", "origin", null, IssueIntakeRule.Default, 60),
            new(second, connection.Id, 103, "group/sub/other", "main", "other", "origin", null, IssueIntakeRule.Default, 60),
        ], [connection,]);
        await fixture.WriteLegacyManifestAsync(legacy, CancellationToken.None).ConfigureAwait(false);
        fixture.GitLabProvider.RepositoryById = id => fixture.GitLabProvider.Repository with
        {
            Id = id,
            FullName = id == first.RepositoryId ? "group/sub/repo" : "group/sub/other",
        };
        fixture.GitLabProvider.IssuesByRepository = id =>
        [
            fixture.GitLabProvider.Issues.Single() with
            {
                Id = id + 1000, Title = $"Issue in repository {id}",
                Url = new(id == first.RepositoryId ? "https://gitlab.com/group/sub/repo/-/issues/1"
                    : "https://gitlab.com/group/sub/other/-/issues/1"),
            },
        ];
        await fixture.Service.OpenAsync(fixture.Root, CancellationToken.None).ConfigureAwait(false);
        await fixture.Service.RefreshDueAsync(CancellationToken.None).ConfigureAwait(false);
        await Assert.That(fixture.Service.State.Projects.Count).IsEqualTo(2);
        await Assert.That(fixture.Service.State.Projects.All(project => project.Registration.ProjectStateId == legacyId)).IsTrue();
        var tasks = new DelayedProjectTasks(first);
        await DesktopHeadlessAppBuilder.DispatchAsync<bool>(async () =>
        {
            var model = new WorkspaceBrowserViewModel(fixture.Service, tasks: tasks);
            using var cancellation = new CancellationTokenSource();
            var monitor = model.MonitorAsync(cancellation.Token);
            try
            {
                model.SelectGroupCommand.Execute(model.Groups.Single().Subgroups.Single());
                await Assert.That(model.VisibleIssues.Count).IsEqualTo(2);
                await Assert.That(model.SelectedRepositoryUrl).IsEqualTo(new Uri("https://gitlab.com/group/sub"));
                var issue = model.VisibleIssues.Single(item => item.Issue.Id == second.RepositoryId + 1000);
                await Assert.That(model.IssueProject(issue)?.Registration.Identity).IsEqualTo(second);
                await model.OpenScopeIssueAsync(issue).ConfigureAwait(true);
                await Assert.That(model.SelectedProject?.Registration.Identity).IsEqualTo(second);
                await Assert.That(model.IssueDetailSource?.Issue.Id).IsEqualTo(issue.Issue.Id);

                var entries = model.Groups.SelectMany(group => group.AllProjects).ToArray();
                var firstEntry = entries.Single(entry => entry.Project?.Registration.Identity == first);
                var secondEntry = entries.Single(entry => entry.Project?.Registration.Identity == second);
                var tree = new TreeView()
                {
                    ItemsSource = entries,
                    DataContext = model,
                    Width = 180,
                    ItemTemplate = new FuncDataTemplate<WorkspaceProjectEntry>((entry, _) => new TextBlock() { Text = entry.Name, }),
                };
                tree.Bind(TreeView.SelectedItemProperty, new Binding(nameof(model.SelectedNavigation)) { Mode = BindingMode.TwoWay, });
                var view = new WorkspaceBrowserView() { DataContext = model, };
                var panel = new Grid() { ColumnDefinitions = new("180,*"), };
                Grid.SetColumn(view, 1);
                panel.Children.Add(tree);
                panel.Children.Add(view);
                var window = new Window() { Width = 1000, Height = 650, Content = panel, };
                window.Show();
                try
                {
                    Dispatcher.UIThread.RunJobs();
                    window.UpdateLayout();
                    foreach (var index in Enumerable.Range(0, 12))
                    {
                        var entry = index % 2 == 0 ? firstEntry : secondEntry;
                        var row = tree.GetVisualDescendants().OfType<TreeViewItem>()
                            .Single(item => ReferenceEquals(item.DataContext, entry));
                        var title = row.GetVisualDescendants().OfType<TextBlock>().Single(text => text.Text == entry.Name);
                        var point = title.TranslatePoint(new Point(title.Bounds.Width / 2, title.Bounds.Height / 2), window)!.Value;
                        window.MouseMove(point);
                        window.MouseDown(point, MouseButton.Left);
                        window.MouseUp(point, MouseButton.Left);
                        Dispatcher.UIThread.RunJobs();
                        if (!ReferenceEquals(model.SelectedEntry, entry))
                        {
                            var treeEntry = tree.SelectedItem as WorkspaceProjectEntry;
                            throw new InvalidOperationException(
                                $"Click {index}: expected {entry.Name}, tree {treeEntry?.Name}, "
                                + $"page {model.SelectedEntry?.Name}, {point}.");
                        }

                        await Assert.That(model.SelectedEntry).IsSameReferenceAs(entry);
                        await Assert.That(model.VisibleIssues).IsSameReferenceAs(entry.Content.Rows);
                        await Assert.That(model.VisibleProjectTasks).IsSameReferenceAs(entry.Content.VisibleTasks);
                        await Assert.That(model.VisibleReviews).IsSameReferenceAs(entry.Content.VisibleReviews);
                    }

                    await tasks.Started.Task.WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(true);
                    Dispatcher.UIThread.RunJobs();
                    await Assert.That(model.VisibleIssues.Single().Issue.Id).IsEqualTo(issue.Issue.Id);
                    await Assert.That(tasks.Reads).IsEqualTo(1);
                    tasks.Release.TrySetResult();
                    var deadline = DateTimeOffset.UtcNow.AddSeconds(5);
                    while (firstEntry.Content.Tasks.Value is null && DateTimeOffset.UtcNow < deadline)
                    {
                        await Task.Delay(10).ConfigureAwait(true);
                    }

                    await Assert.That(firstEntry.Content.Tasks.Value).IsNotNull();
                    await Assert.That(model.SelectedEntry).IsSameReferenceAs(secondEntry);
                    await Assert.That(model.ProjectTasks.Single().Task.Current.Title).IsEqualTo($"Task for {second.RepositoryId}");
                    await Assert.That(model.VisibleProjectTasks.Single().Task.Current.Title).IsEqualTo($"Task for {second.RepositoryId}");
                    var existingTask = model.VisibleProjectTasks.Single();
                    await model.RefreshTaskDataAsync().ConfigureAwait(true);
                    await Assert.That(model.VisibleProjectTasks.Single()).IsSameReferenceAs(existingTask);
                    tree.SelectedItem = firstEntry;
                    await Assert.That(model.ProjectTasks.Single().Task.Current.Title).IsEqualTo($"Task for {first.RepositoryId}");
                    await Assert.That(model.VisibleProjectTasks.Single().Task.Current.Title).IsEqualTo($"Task for {first.RepositoryId}");
                    await Assert.That(tasks.Reads).IsEqualTo(1);
                }
                finally
                {
                    tasks.Release.TrySetResult();
                    window.Close();
                }
            }
            finally
            {
                await cancellation.CancelAsync().ConfigureAwait(true);
                await monitor.ConfigureAwait(true);
            }

            return true;
        }, CancellationToken.None).ConfigureAwait(false);
    }

    private sealed class DelayedProjectTasks(RepositoryIdentity blockedProject) : ITaskService
    {
        private int _reads;

        public int Reads
        {
            get
            {
                return Volatile.Read(ref _reads);
            }
        }

        public TaskCompletionSource Started { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public TaskCompletionSource Release { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public async Task<TaskProjectView> ReadAsync(RepositoryIdentity project, CancellationToken cancellationToken)
        {
            if (project == blockedProject)
            {
                Interlocked.Increment(ref _reads);
                Started.TrySetResult();
                await Release.Task.ConfigureAwait(false);
            }

            var task = new PreparedTask(1,
                [new(1, "development", $"Task for {project.RepositoryId}", "Deliver", "Context", [], [], [], "main", "commit", [], [],
                    "Delivery"),],
                null);
            return new([new(task, PreparedTaskStatus.Backlog, null),], [], [], []);
        }

        public Task<TaskPreparation> PrepareAsync(RepositoryIdentity project, IReadOnlyList<TaskIssueSelection> selection, bool queue,
            CancellationToken cancellationToken)
        {
            throw new NotSupportedException();
        }

        public Task<TaskPreparation> PrepareInWorkspaceAsync(string root, Guid projectStateId, RepositoryIdentity project,
            IReadOnlyList<TaskIssueSelection> selection, bool queue, CancellationToken cancellationToken)
        {
            throw new NotSupportedException();
        }

        public Task ControlAsync(RepositoryIdentity project, int id, TaskControlAction action, CancellationToken cancellationToken)
        {
            throw new NotSupportedException();
        }

        public Task ControlInWorkspaceAsync(string root, Guid projectStateId, RepositoryIdentity project, int id,
            TaskControlAction action, CancellationToken cancellationToken)
        {
            throw new NotSupportedException();
        }

        public Task QueueAsync(RepositoryIdentity project, int id, CancellationToken cancellationToken)
        {
            throw new NotSupportedException();
        }
    }

    [Test]
    public async Task CatalogLoadsGitLabGroupAvatarsForUnopenedWorkspaceAsync()
    {
        using var fixture = new WorkspaceFixture(RepositoryPlatform.GitLab)
        {
            DiscoverCheckout = true,
            RemoteFullName = "group/sub/repo",
            RemoteAddress = "https://gitlab.com/group/sub/repo.git",
        };
        var image = Convert.FromBase64String(
            "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mP8/x8AAwMCAO+jVxkAAAAASUVORK5CYII=");
        fixture.GitLabProvider.GroupAvatars["group"] = image;
        fixture.GitLabProvider.GroupAvatars["group/sub"] = image;

        await fixture.Service.OpenAsync(fixture.Root, CancellationToken.None).ConfigureAwait(false);
        await fixture.Service.ConnectAsync("group-avatar-token", true, null, CancellationToken.None, null, RepositoryPlatform.GitLab,
            "https://gitlab.com").ConfigureAwait(false);
        await fixture.Service.RefreshDueAsync(CancellationToken.None).ConfigureAwait(false);
        await fixture.Service.CloseAsync(CancellationToken.None).ConfigureAwait(false);

        var preview = await fixture.Service.SynchronizeCatalogAsync(fixture.Root, CancellationToken.None).ConfigureAwait(false);
        var presentation = preview.Projects.Single().Project.Presentation;
        await Assert.That(presentation?.GroupAvatars?.GetValueOrDefault("group")).IsEqualTo(Convert.ToBase64String(image));
        await Assert.That(presentation?.GroupAvatars?.GetValueOrDefault("group/sub")).IsEqualTo(Convert.ToBase64String(image));
        await Assert.That(fixture.Service.State.Root).IsNull();
    }

    [Test]
    public async Task DiscoveredIntranetGitLabCheckoutLinksAndDisplaysNestedSubgroupsAndFilteredSettingsAsync()
    {
        using var fixture = new WorkspaceFixture(RepositoryPlatform.GitLab)
        {
            DiscoverCheckout = true,
            RemoteFullName = "group/sub/repo",
            RemoteAddress = "http://192.168.1.10:8080/group/sub/repo.git",
        };
        fixture.DiscoveredCheckouts =
        [
            new("repo", [new("origin", "group/sub/repo", null, "http://192.168.1.10:8080/group/sub/repo.git"),]),
        ];

        await fixture.Service.OpenAsync(fixture.Root, CancellationToken.None).ConfigureAwait(false);
        await fixture.Service.ConnectAsync("ghp-token", true, null, CancellationToken.None, null,
            RepositoryPlatform.GitHub).ConfigureAwait(false);
        await fixture.Service.ConnectAsync("glpat-other", true, null, CancellationToken.None, null,
            RepositoryPlatform.GitLab, "https://gitlab.com").ConfigureAwait(false);
        await fixture.Service.ConnectAsync("wrong-port", true, null, CancellationToken.None, null,
            RepositoryPlatform.GitLab, "http://192.168.1.10:9090").ConfigureAwait(false);

        await DesktopHeadlessAppBuilder.DispatchAsync<bool>(async () =>
        {
            var model = new WorkspaceBrowserViewModel(fixture.Service);
            var browser = new WorkspaceBrowserView() { DataContext = model, };
            var window = new Window() { Content = browser, };
            window.Show();
            using var cancellation = new CancellationTokenSource();
            var monitor = model.MonitorAsync(cancellation.Token);
            try
            {
                Dispatcher.UIThread.RunJobs();
                var entry = model.Groups.SelectMany(group => group.AllProjects).Single();
                model.SelectEntryCommand.Execute(entry);
                Dispatcher.UIThread.RunJobs();

                await Assert.That(model.HasConnectableRemote).IsTrue();
                await Assert.That(model.HasUnmanagedRemote).IsFalse();
                await Assert.That(model.LinkProvider).IsEqualTo(RepositoryPlatform.GitLab);
                await Assert.That(model.ShowLinkServerAddress).IsTrue();
                await Assert.That(model.LinkServerAddress).IsEqualTo("http://192.168.1.10:8080");
                await Assert.That(model.LinkConnections.Count).IsEqualTo(0);

                var openSettings = false;
                model.ConnectionsRequested += (_, _) => openSettings = true;
                await model.LinkRepositoryCommand.ExecuteAsync(null).ConfigureAwait(true);
                await Assert.That(openSettings).IsTrue();
                model.ConnectionProvider = RepositoryPlatform.GitLab;
                model.ConnectionServerAddress = model.LinkServerAddress;
                model.Token = "glpat-intranet";
                await model.ConnectCommand.ExecuteAsync(null).ConfigureAwait(true);
                await fixture.Service.RefreshDueAsync(CancellationToken.None).ConfigureAwait(true);
                Dispatcher.UIThread.RunJobs();

                await Assert.That(model.HasProject).IsTrue();
                await Assert.That(model.SelectedProject!.Registration.Identity.Provider).IsEqualTo(RepositoryPlatform.GitLab);
                await Assert.That(model.Groups.Single().Name).IsEqualTo("group");
                await Assert.That(model.Groups.Single().Subgroups.Single().Name).IsEqualTo("sub");
                await Assert.That(model.VisibleIssues.Single().Issue.Title).IsEqualTo("GitLab Work");
                await Assert.That(model.OpenIssueButtonText).IsEqualTo("Open on GitLab");
                await Assert.That(model.ProjectConnections.Count).IsEqualTo(1);
                await Assert.That(model.ProjectConnections[0].Connection.ApiBaseUri)
                    .IsEqualTo(new Uri("http://192.168.1.10:8080/api/v4/"));

                var original = model.SelectedProject!.Registration.ConnectionId;
                await fixture.Service.ConnectAsync("second-scope", true, null, CancellationToken.None, null,
                    RepositoryPlatform.GitLab, "http://192.168.1.10:8080").ConfigureAwait(true);
                Dispatcher.UIThread.RunJobs();
                var second = model.ProjectConnections.Single(item => item.Connection.Id != original);
                browser.FindControl<TabControl>("ProjectTabs")!.SelectedIndex = 3;
                Dispatcher.UIThread.RunJobs();
                var rebound = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                EventHandler changed = (_, _) =>
                {
                    if (fixture.Service.State.Projects.Single().Registration.ConnectionId != second.Connection.Id)
                    {
                        return;
                    }

                    rebound.TrySetResult();
                };
                fixture.Service.StateChanged += changed;
                try
                {
                    await Assert.That(browser.FindControl<ComboBox>("ProjectConnectionSelector")).IsNull();
                    await model.ChooseProjectConnectionCommand.ExecuteAsync(second).ConfigureAwait(true);
                    await rebound.Task.WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(true);
                }
                finally
                {
                    fixture.Service.StateChanged -= changed;
                }

                await Assert.That(fixture.Service.State.Projects.Single().Registration.ConnectionId).IsEqualTo(second.Connection.Id);
                var tabs = browser.FindControl<TabControl>("ProjectTabs")!;
                var picker = browser.FindControl<Button>("ProjectConnectionPicker")!;
                var flyout = (Flyout)picker.Flyout!;
                flyout.ShowAt(picker);
                Dispatcher.UIThread.RunJobs();
                var popup = (StackPanel)((Border)flyout.Content!).Child!;
                var search = popup.Children.OfType<TextBox>().Single();
                var choices = (ItemsControl)popup.Children.OfType<ScrollViewer>().Single().Content!;
                search.Text = "no-matching-account";
                Dispatcher.UIThread.RunJobs();
                await Assert.That(choices.ItemCount).IsEqualTo(0);
                search.Text = fixture.GitLabProvider.AccountLogin;
                Dispatcher.UIThread.RunJobs();
                await Assert.That(choices.ItemCount).IsEqualTo(2);
                var remaining = model.FilteredProjectConnections.Single(item => item.Connection.Id == original);
                flyout.Hide();
                await model.ChooseProjectConnectionCommand.ExecuteAsync(remaining).ConfigureAwait(true);
                Dispatcher.UIThread.RunJobs();
                await Assert.That(model.HasConnectedProject).IsTrue();
                await Assert.That(model.HeaderConnection!.Connection.Id).IsEqualTo(original);
                flyout.ShowAt(picker);
                Dispatcher.UIThread.RunJobs();
                popup.Children.OfType<Button>().Single(button => button.Name == "InheritedConnectionOption")
                    .RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                await Assert.That(model.IsConnectionInherited).IsTrue();
                await Assert.That(tabs.Items.OfType<TabItem>().Take(3).All(item => item.IsEnabled)).IsTrue();

                var topGroup = model.Groups.Single();
                model.SelectGroupCommand.Execute(topGroup);
                await WaitForScopeSettingsAsync().ConfigureAwait(true);
                await Assert.That(model.CanInheritScopeConnection).IsFalse();
                await Assert.That(model.IsConnectionInherited).IsFalse();
                await Assert.That(model.HeaderConnection?.Connection.Id)
                    .IsEqualTo(model.ProjectConnections.First(item => item.Connected).Connection.Id);
                flyout.ShowAt(picker);
                Dispatcher.UIThread.RunJobs();
                await Assert.That(popup.Children.OfType<Button>().Single(button => button.Name == "InheritedConnectionOption").IsVisible)
                    .IsFalse();
                flyout.Hide();
                model.SelectGroupCommand.Execute(topGroup.Subgroups.Single());
                await WaitForScopeSettingsAsync().ConfigureAwait(true);
                await Assert.That(model.CanInheritScopeConnection).IsTrue();
                await Assert.That(model.IsConnectionInherited).IsTrue();
                model.SelectProjectCommand.Execute(fixture.Service.State.Projects.Single());
                await WaitForScopeSettingsAsync().ConfigureAwait(true);

                await fixture.Service.RemoveConnectionAsync(second.Connection.Id, CancellationToken.None).ConfigureAwait(true);
                await fixture.Service.RemoveConnectionAsync(original, CancellationToken.None).ConfigureAwait(true);
                Dispatcher.UIThread.RunJobs();
                await Assert.That(model.HasConnectedProject).IsFalse();
                await Assert.That(tabs.Items.OfType<TabItem>().Take(3).All(item => !item.IsEnabled)).IsTrue();

                async Task WaitForScopeSettingsAsync()
                {
                    var deadline = DateTimeOffset.UtcNow.AddSeconds(5);
                    while (!model.CanChangeScopeSettings && DateTimeOffset.UtcNow < deadline)
                    {
                        await Task.Delay(10).ConfigureAwait(true);
                    }

                    await Assert.That(model.CanChangeScopeSettings).IsTrue();
                }

                fixture.GitLabProvider.DeniedRepositoryToken = "blocked-scope";
                await fixture.Service.ConnectAsync("blocked-scope", true, null, CancellationToken.None, null,
                    RepositoryPlatform.GitLab, "http://192.168.1.10:8080").ConfigureAwait(true);
                Dispatcher.UIThread.RunJobs();
                await fixture.GitLabProvider.DeniedRepositoryRead.Task.WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(true);
                await Assert.That(model.HasConnectedProject).IsFalse();

                await fixture.Service.ConnectAsync("accessible-scope", true, null, CancellationToken.None, null,
                    RepositoryPlatform.GitLab, "http://192.168.1.10:8080").ConfigureAwait(true);
                var deadline = DateTimeOffset.UtcNow.AddSeconds(10);
                while (!model.HasConnectedProject && DateTimeOffset.UtcNow < deadline)
                {
                    await Task.Delay(10).ConfigureAwait(true);
                }

                await Assert.That(model.HasConnectedProject).IsTrue();
                await Assert.That(model.HeaderConnection!.Connection.Id)
                    .IsEqualTo(model.ProjectConnections[^1].Connection.Id);
                await Assert.That(tabs.Items.OfType<TabItem>().Take(3).All(item => item.IsEnabled)).IsTrue();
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

    [Test]
    public async Task ConnectionViewConnectsCustomGitLabServerAsync()
    {
        using var fixture = new WorkspaceFixture(RepositoryPlatform.GitLab);
        await DesktopHeadlessAppBuilder.DispatchAsync<bool>(async () =>
        {
            var model = new WorkspaceBrowserViewModel(fixture.Service);
            var view = new WorkspaceConnectionView() { DataContext = model, };
            var window = new Window() { Content = view, };
            window.Show();
            using var cancellation = new CancellationTokenSource();
            var monitor = model.MonitorAsync(cancellation.Token);
            try
            {
                Dispatcher.UIThread.RunJobs();
                model.NewConnectionCommand.Execute(null);
                model.ConnectionProvider = RepositoryPlatform.GitLab;
                await Assert.That(model.IsConnectionGitLab).IsTrue();
                model.ConnectionServerAddress = "http://192.168.1.10:8080/gitlab";
                model.Token = "glpat-intranet";
                await model.ConnectCommand.ExecuteAsync(null).ConfigureAwait(true);
                Dispatcher.UIThread.RunJobs();

                var connection = fixture.Service.State.Connections.Single().Connection;
                await Assert.That(connection.Provider).IsEqualTo(RepositoryPlatform.GitLab);
                await Assert.That(connection.ApiBaseUri).IsEqualTo(new Uri("http://192.168.1.10:8080/gitlab/api/v4/"));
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

    [Test]
    public async Task CanOpenIssueUrlAllowsConfiguredHostAndRejectsUnsafeSchemesAsync()
    {
        var intranetProject = CreateProjectObservation(RepositoryPlatform.GitLab, new("http://gitlab.roboticplus.com:2022/api/v4/"));
        var gitlabComProject = CreateProjectObservation(RepositoryPlatform.GitLab, new("https://gitlab.com/api/v4/"));
        var githubProject = CreateProjectObservation(RepositoryPlatform.GitHub, new("https://api.github.com/"));

        await Assert.That(WorkspaceBrowserView.CanOpenIssueUrl(
            new("http://gitlab.roboticplus.com:2022/robimweld/lilith/-/issues/49"), intranetProject)).IsTrue();
        await Assert.That(WorkspaceBrowserView.CanOpenIssueUrl(
            new("https://gitlab.com/group/repo/-/issues/1"), gitlabComProject)).IsTrue();
        await Assert.That(WorkspaceBrowserView.CanOpenIssueUrl(
            new("https://github.com/owner/repo/issues/1"), githubProject)).IsTrue();

        await Assert.That(WorkspaceBrowserView.CanOpenIssueUrl(
            new("https://evil.example/issues/1"), intranetProject)).IsFalse();
        await Assert.That(WorkspaceBrowserView.CanOpenIssueUrl(
            new("http://gitlab.roboticplus.com:9999/robimweld/lilith/-/issues/49"), intranetProject)).IsFalse();
        await Assert.That(WorkspaceBrowserView.CanOpenIssueUrl(
            new("file:///etc/passwd"), intranetProject)).IsFalse();
        await Assert.That(WorkspaceBrowserView.CanOpenIssueUrl(
            new("javascript:alert(1)"), intranetProject)).IsFalse();
        await Assert.That(WorkspaceBrowserView.CanOpenIssueUrl(
            new("http://user:pass@gitlab.roboticplus.com:2022/robimweld/lilith/-/issues/49"), intranetProject)).IsFalse();
        await Assert.That(WorkspaceBrowserView.CanOpenIssueUrl(null, intranetProject)).IsFalse();
    }

    [Test]
    public async Task IssueListLayoutAutoSelectionCountsAndNonBlockingRefreshWorkAsync()
    {
        using var fixture = new WorkspaceFixture(RepositoryPlatform.GitLab)
        {
            DiscoverCheckout = true,
            RemoteFullName = "robimweld/lilith",
            RemoteAddress = "http://gitlab.roboticplus.com:2022/robimweld/lilith.git",
        };
        fixture.DiscoveredCheckouts =
        [
            new("Lilith", [new("origin", "robimweld/lilith", null, "http://gitlab.roboticplus.com:2022/robimweld/lilith.git"),]),
        ];
        fixture.GitLabProvider.Repository = fixture.GitLabProvider.Repository with
        {
            FullName = "robimweld/lilith",
            Description = "Robotic welding software",
            AvatarUrl = new("https://example.com/avatar.png"),
        };
        fixture.GitLabProvider.Avatar = Convert.FromBase64String(
            "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mP8/x8AAwMCAO+jVxkAAAAASUVORK5CYII=");
        fixture.GitLabProvider.Issues =
        [
            new(6501, 49, "Fix weld seam", "Body detail",
                new("http://gitlab.roboticplus.com:2022/robimweld/lilith/-/issues/49"),
                "open", null, [new(999, "other-user"),], [new(1, "bug", "ff0000"),], null, DateTimeOffset.UnixEpoch),
        ];

        await fixture.Service.OpenAsync(fixture.Root, CancellationToken.None).ConfigureAwait(false);
        await fixture.Service.ConnectAsync("glpat-intranet", true, null, CancellationToken.None, null,
            RepositoryPlatform.GitLab, "http://gitlab.roboticplus.com:2022").ConfigureAwait(false);
        await fixture.Service.RefreshDueAsync(CancellationToken.None).ConfigureAwait(false);
        await fixture.Service.CloseAsync(CancellationToken.None).ConfigureAwait(false);

        await DesktopHeadlessAppBuilder.DispatchAsync<bool>(async () =>
        {
            var model = new WorkspaceBrowserViewModel(fixture.Service);
            var browser = new WorkspaceBrowserView() { DataContext = model, };
            var window = new Window() { Content = browser, Width = 1200, Height = 800, };
            var busyObserved = false;
            model.PropertyChanged += (_, args)
                => busyObserved |= args.PropertyName == nameof(WorkspaceBrowserViewModel.IsBusy) && model.IsBusy;

            window.Show();
            using var cancellation = new CancellationTokenSource();
            var monitor = model.MonitorAsync(cancellation.Token);
            try
            {
                await model.OpenFolderAsync(fixture.Root).ConfigureAwait(true);
                await fixture.Service.RefreshDueAsync(CancellationToken.None).ConfigureAwait(true);
                Dispatcher.UIThread.RunJobs();
                await Assert.That(busyObserved).IsFalse();
                await Assert.That(model.IsBusy).IsFalse();

                await Assert.That(model.SelectedProject).IsNotNull();
                await Assert.That(model.ScopeTitle).IsEqualTo("lilith");
                await Assert.That(model.SelectedEntry!.Description).IsEqualTo("Robotic welding software");
                var avatarDeadline = DateTimeOffset.UtcNow.AddSeconds(5);
                while (model.SelectedProject?.Presentation?.Avatar is null && DateTimeOffset.UtcNow < avatarDeadline)
                {
                    await Task.Delay(10).ConfigureAwait(true);
                }

                await Assert.That(model.SelectedProject!.Presentation!.Avatar!.Value.ToArray())
                    .IsEquivalentTo(fixture.GitLabProvider.Avatar!);
                await Assert.That(browser.FindControl<TextBlock>("ProjectDescriptionText")!.Text).IsEqualTo("Robotic welding software");
                await Assert.That(browser.FindControl<Image>("ProjectAvatarImage")!.Source).IsNotNull();
                await Assert.That(model.SelectedRepositoryUrl).IsEqualTo(new Uri("http://gitlab.roboticplus.com:2022/robimweld/lilith"));
                await Assert.That(model.VisibleIssues).IsEmpty();
                model.ClearIssueQuery();
                await Assert.That(model.VisibleIssues.Count).IsEqualTo(1);
                await Assert.That(model.VisibleIssues[0].IsCandidate).IsTrue();
                await Assert.That(model.SelectedIssue).IsNull();
                var originalRow = model.VisibleIssues[0];
                await Assert.That(model.IssueStatus).IsEmpty();

                await model.RefreshCommand.ExecuteAsync(null).ConfigureAwait(true);
                Dispatcher.UIThread.RunJobs();
                await Assert.That(busyObserved).IsFalse();

                await Assert.That(model.VisibleIssues[0]).IsSameReferenceAs(originalRow);
                var issueList = browser.FindControl<ItemsControl>("IssueList")!;
                var titleText = issueList.GetVisualDescendants().OfType<MarkdownTitle>().Single();
                await Assert.That(titleText.Markdown).IsEqualTo("Fix weld seam");
                await Assert.That(titleText.Inlines!.OfType<Run>().Any(run => run.Text == "Fix weld seam")).IsTrue();
                await Assert.That(model.ProjectRefreshTooltip).DoesNotContain("no previous refresh");
                var issueTitle = issueList.GetVisualDescendants().OfType<Button>().Single(button => button.Name == "IssueTitleButton");
                issueTitle.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
                Dispatcher.UIThread.RunJobs();
                await Assert.That(browser.FindControl<Grid>("IssueDetailPage")!.IsVisible).IsTrue();
                window.UpdateLayout();
                var detailBody = browser.FindControl<MarkdownDocumentView>("IssueBodyMarkdown")!;
                await Assert.That(detailBody.Markdown).IsEqualTo("Body detail");
                await Assert.That(detailBody.GetVisualDescendants().OfType<TextBlock>()
                    .Any(block => block.Classes.Contains("markdown-paragraph"))).IsTrue();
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

    private static ProjectObservation CreateProjectObservation(RepositoryPlatform provider, Uri apiBaseUri)
    {
        return new(
            new(new(provider, apiBaseUri, 650),
                Guid.NewGuid(), 1, "robimweld/lilith", "main", "Lilith", "origin", null,
                new(AssigneeMode.ConnectedAccount, null, [], null), 60),
            null,
            new(IssueSyncState.Fresh, [], new([], [], []), null, null, null, null),
            null);
    }
}