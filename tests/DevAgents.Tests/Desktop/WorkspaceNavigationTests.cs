// -----------------------------------------------------------------------
// <copyright file="WorkspaceNavigationTests.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Globalization;

using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Presenters;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Templates;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;

using DevAgents.Application.Contracts.Dtos;
using DevAgents.Application.Contracts.Services;
using DevAgents.Desktop;
using DevAgents.Desktop.Models;
using DevAgents.Desktop.Services;
using DevAgents.Desktop.ViewModels;
using DevAgents.Desktop.Views;

using Material.Icons;
using Material.Icons.Avalonia;

namespace DevAgents.Tests;

internal sealed class WorkspaceNavigationTests
{
    [Test]
    public async Task GroupFolderUsesTheCommonWorkspaceDirectoryAsync()
    {
        var root = Path.Combine(Path.GetTempPath(), "devagents-group-directory");
        var first = new WorkspaceProjectEntry("one", "group", Path.Combine("group", "a", "one"), null, null);
        var second = new WorkspaceProjectEntry("two", "group", Path.Combine("group", "b", "two"), null, null);
        var third = new WorkspaceProjectEntry("three", "group", Path.Combine("other", "three"), null, null);
        var group = new WorkspaceProjectGroup("group", "group", RepositoryPlatform.GitLab, "gitlab.com", "group", false,
            [], [first, second,]);
        await Assert.That(WorkspaceNavigationBuilder.GetGroupDirectory(group, root)).IsEqualTo(Path.Combine(root, "group"));
        group.UpdateChildren([], [first, second, third,]);
        await Assert.That(WorkspaceNavigationBuilder.GetGroupDirectory(group, root)).IsEqualTo(root);
    }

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
        await Assert.That(manufacturing.Icon).IsEqualTo(MaterialIconKind.Gitlab);
        var automation = manufacturing.Subgroups[0];
        await Assert.That(automation.Name).IsEqualTo("automation");
        await Assert.That(automation.Icon).IsEqualTo(MaterialIconKind.Gitlab);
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
    public async Task AggregateScopePreservesOwningProjectAndRelativeIssuePathAsync()
    {
        using var fixture = new WorkspaceFixture();
        var identity = await fixture.RegisterAsync().ConfigureAwait(false);
        await fixture.Service.RefreshAsync(identity, CancellationToken.None).ConfigureAwait(false);
        await DesktopHeadlessAppBuilder.DispatchAsync<bool>(async () =>
        {
            var model = new WorkspaceBrowserViewModel(fixture.Service);
            using var cancellation = new CancellationTokenSource();
            var monitor = model.MonitorAsync(cancellation.Token);
            try
            {
                model.ManageWorkspaceCommand.Execute(null);
                await Assert.That(model.VisibleIssues.Count).IsEqualTo(1);
                await Assert.That(model.IssueProjectPath(model.VisibleIssues[0])).IsEqualTo("owner/repo");
                model.SelectGroupCommand.Execute(model.Groups.Single(group => group.Name == "owner"));
                await Assert.That(model.IssueProjectPath(model.VisibleIssues[0])).IsEqualTo("repo");
                model.Search = "project:other";
                await Assert.That(model.VisibleIssues).IsEmpty();
                model.Search = "project:repo";
                await model.OpenScopeIssueAsync(model.VisibleIssues.Single()).ConfigureAwait(true);
                await Assert.That(model.SelectedProject?.Registration.Identity).IsEqualTo(identity);
                await Assert.That(model.IsIssueDetailOpen).IsTrue();
                model.Status = "Project error";
                model.ObjectReferenceDiagnostic = "Project warning";
                var entry = model.SelectedEntry!;
                await Assert.That(entry.ReadDiagnostics().Any(item => item.IsError && item.Message == "Project error")).IsTrue();
                model.SelectGroupCommand.Execute(model.Groups.Single(group => group.Name == "owner"));
                await Assert.That(model.ScopeDiagnostics.Any(item => item.IsError && item.SourceName == "repo"
                    && item.Message == "Project error")).IsTrue();
                var diagnostic = model.ScopeDiagnostics.Single(item => item.IsError && item.SourceName == "repo"
                    && item.Message == "Project error");
                await Assert.That(diagnostic.DisplaySourceIcon).IsEqualTo(MaterialIconKind.Github);
                await Assert.That(diagnostic.SourceTooltip).Contains("owner/repo");
                model.ShowApplicationHomeCommand.Execute(null);
                await Assert.That(model.IsAtRoot).IsTrue();
                await Assert.That(model.ShowScopeHeader).IsTrue();
                await Assert.That(model.ScopeTitle).IsEqualTo("DevAgents");
                await Assert.That(model.ScopeDiagnostics.Any(item => item.IsWarning && item.Message == "Project warning")).IsTrue();
                await Assert.That(model.VisibleIssues.Count).IsEqualTo(1);

                fixture.Failure = new("Child repository authorization rejected (HTTP 401).", true, false);
                await fixture.Service.RefreshAsync(identity, CancellationToken.None).ConfigureAwait(true);
                var deadline = DateTimeOffset.UtcNow.AddSeconds(5);
                while (!model.ScopeDiagnostics.Any(item => item.Message.Contains("HTTP 401", StringComparison.Ordinal))
                       && DateTimeOffset.UtcNow < deadline)
                {
                    await Task.Delay(10).ConfigureAwait(true);
                }

                await Assert.That(model.ScopeDiagnostics.Any(item => item.IsError && item.SourceName == "repo"
                    && item.Message.Contains("HTTP 401", StringComparison.Ordinal))).IsTrue();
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
    public async Task AggregateIssueListUsesTheProjectControlsAndPreparesInItsOwnerAsync()
    {
        using var fixture = new WorkspaceFixture();
        var identity = await fixture.RegisterAsync().ConfigureAwait(false);
        await fixture.Service.RefreshAsync(identity, CancellationToken.None).ConfigureAwait(false);
        await DesktopHeadlessAppBuilder.DispatchAsync<bool>(async () =>
        {
            var tasks = new ScopedPreparationFixture();
            var model = new WorkspaceBrowserViewModel(fixture.Service, tasks);
            var view = new WorkspaceBrowserView() { DataContext = model, };
            var window = new Window() { Width = 900, Height = 650, Content = view, };
            using var cancellation = new CancellationTokenSource();
            var monitor = model.MonitorAsync(cancellation.Token);
            window.Show();
            try
            {
                var group = model.Groups.Single();
                model.SelectGroupCommand.Execute(group);
                Dispatcher.UIThread.RunJobs();
                window.UpdateLayout();
                var issueList = view.FindControl<ItemsControl>("IssueList")!;
                var tabs = view.FindControl<TabControl>("ProjectTabs")!;
                var scopeLogo = view.FindControl<Grid>("ScopeHeaderLogo")!;
                var scopeTitle = view.FindControl<TextBlock>("ScopeHeaderTitle")!;
                await Assert.That(scopeLogo.Bounds.Size).IsEqualTo(new Size(32, 32));
                await Assert.That(scopeTitle.FontSize).IsEqualTo(24);
                var editor = view.GetVisualDescendants().OfType<IssueQueryEditor>().Single();
                var groupQueryTop = editor.TranslatePoint(default, tabs)!.Value.Y;
                var projectPath = issueList.GetVisualDescendants().OfType<TextBlock>().Single(text => text.Name == "IssueScopeProjectPath");
                await Assert.That(projectPath.IsEffectivelyVisible).IsTrue();
                await Assert.That(projectPath.FontWeight).IsEqualTo(FontWeight.Normal);
                await Assert.That(projectPath.Text).IsEqualTo("repo");
                var projectFilter = projectPath.FindAncestorOfType<Button>()!;
                await Assert.That(projectFilter.CommandParameter).IsEqualTo("repo");
                await Assert.That(ToolTip.GetTip(projectFilter)).IsEqualTo("owner/repo");
                model.SelectEntryCommand.Execute(group.AllProjects.Single());
                Dispatcher.UIThread.RunJobs();
                window.UpdateLayout();
                await Assert.That(scopeLogo.Bounds.Size).IsEqualTo(new Size(32, 32));
                await Assert.That(scopeTitle.FontSize).IsEqualTo(24);
                await Assert.That(Math.Abs(editor.TranslatePoint(default, tabs)!.Value.Y - groupQueryTop) < 4).IsTrue();
                await Assert.That(issueList.ItemCount).IsEqualTo(1);
                await Assert.That(issueList.GetVisualDescendants().OfType<TextBlock>()
                    .Any(text => text.Name == "IssueScopeProjectPath" && text.IsEffectivelyVisible)).IsFalse();
                model.SelectGroupCommand.Execute(group);
                Dispatcher.UIThread.RunJobs();
                window.UpdateLayout();
                var selection = issueList.GetVisualDescendants().OfType<CheckBox>().Single(box => box.Name == "IssueSelectionCheckBox");
                var prepare = view.FindControl<SplitButton>("PrepareMenuButton")!;
                await Assert.That(selection.IsEffectivelyVisible).IsTrue();
                await Assert.That(prepare.IsEffectivelyVisible).IsTrue();
                var source = model.VisibleIssues.Single();
                var requestId = Guid.NewGuid();
                model.PreparationQueue = new(1, 0, [new(requestId, "repo", identity, [source.Reference,], false,
                    TaskPreparationGranularity.Auto, true, DateTimeOffset.UtcNow, Stage: PreparationStage.Generating),]);
                Dispatcher.UIThread.RunJobs();
                var progress = issueList.GetVisualDescendants().OfType<TextBlock>().Single(text => text.Name == "IssuePreparationLabel");
                await Assert.That(progress.IsEffectivelyVisible).IsTrue();
                await Assert.That(progress.Text).IsEqualTo(model.PreparationFor(source).Text);
                await Assert.That(selection.IsEffectivelyEnabled).IsTrue();
                window.UpdateLayout();
                var locked = selection.GetVisualDescendants().OfType<MaterialIcon>()
                    .Any(icon => icon.Kind == MaterialIconKind.LockOutline && icon.IsEffectivelyVisible);
                await Assert.That(locked).IsFalse();
                await Assert.That(selection.Opacity).IsEqualTo(1d);
                await Assert.That(ToolTip.GetTip(selection)).IsEqualTo(model.PreparationFor(source).Detail);
                model.ToggleRowCommand.Execute(source);
                await Assert.That(model.IsRowSelected(source)).IsTrue();
                await Assert.That(model.PreparationSelection).IsEmpty();
                await Assert.That(model.CanPrepareIssues).IsFalse();
                model.PreparationQueue = new(0, 0, [], [new(requestId, "repo", PreparationStatus.Failed, 0,
                    "Agent returned invalid JSON", DateTimeOffset.UtcNow, identity, [source.Reference,]),]);
                Dispatcher.UIThread.RunJobs();
                await Assert.That(progress.IsVisible).IsFalse();
                await Assert.That(progress.Text).IsEmpty();
                await Assert.That(ToolTip.GetTip(selection)).IsNull();
                await Assert.That(selection.IsEffectivelyEnabled).IsTrue();
                var other = source.Reference with { IssueId = source.Issue.Id + 1, };
                model.PreparationQueue = new(0, 0, [], [new(requestId, "repo", PreparationStatus.NeedsInput, 1,
                    "Which result?", DateTimeOffset.UtcNow, identity, [source.Reference, other,], SourceOutcomes:
                    [
                        new(source.Reference, PreparationStatus.Prepared, null),
                        new(other, PreparationStatus.NeedsInput, "Which result?"),
                    ]),]);
                Dispatcher.UIThread.RunJobs();
                await Assert.That(progress.Text).IsEqualTo("");
                await Assert.That(selection.IsEffectivelyEnabled).IsTrue();
                await Assert.That(selection.Opacity).IsEqualTo(1d);
                window.UpdateLayout();
                await Assert.That(selection.GetVisualDescendants().OfType<MaterialIcon>()
                    .Any(icon => icon.Kind == MaterialIconKind.LockOutline && icon.IsEffectivelyVisible)).IsFalse();
                model.PreparationQueue = PreparationQueueSnapshot.Empty;
                await Assert.That(model.IsRowSelected(source)).IsTrue();
                await Assert.That(model.CanPrepareIssues).IsTrue();
                await model.PrepareAndQueueCommand.ExecuteAsync(null).ConfigureAwait(true);
                await Assert.That(tasks.PreparedProject).IsEqualTo(identity);
                await Assert.That(tasks.PreparedRoot).IsEqualTo(model.RootDirectory);
                await Assert.That(tasks.PreparedIssues).IsEquivalentTo([source.Reference,]);
                await Assert.That(tasks.Queued).IsTrue();
                await Assert.That(model.SelectedGroup).IsSameReferenceAs(group);
                await Assert.That(model.IsAggregateScope).IsTrue();

                await model.OpenScopeIssueAsync(source).ConfigureAwait(true);
                await Assert.That(model.SelectedProject?.Registration.Identity).IsEqualTo(identity);
                var linked = new PreparedTask(55, [new(1, "Development", "Task", "Goal", "Context", [], [], [], "main", "sha",
                    [new(source.Reference, []),], [], "Delivery"),]);
                model.ProjectTasks = [new(linked, PreparedTaskStatus.Backlog, null),];
                await Assert.That(model.PreparationFor(source).Disabled).IsTrue();
                var cancelled = linked with { ControlHistory = [new(TaskControlAction.Cancel, DateTimeOffset.UtcNow, 1),], };
                model.ProjectTasks = [new(cancelled, PreparedTaskStatus.Cancelled, null),];
                await Assert.That(model.PreparationFor(source).Disabled).IsFalse();
                model.ProjectTasks = [.. model.ProjectTasks, new(linked with { Id = 56, }, PreparedTaskStatus.Paused, null),];
                await Assert.That(model.PreparationFor(source).Disabled).IsTrue();
                await Assert.That(model.PreparationFor(source).Text).DoesNotContain("&55");
                await Assert.That(model.IssueDetailSource?.Issue.Url).IsEqualTo(source.Issue.Url);
                await Assert.That(model.IsIssueDetailOpen).IsTrue();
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
    public async Task HistoryRestoresTabsAndIssuePagesAndDiscardsForwardAfterNewNavigationAsync()
    {
        using var fixture = new WorkspaceFixture();
        var identity = await fixture.RegisterAsync().ConfigureAwait(false);
        await fixture.Service.RefreshAsync(identity, CancellationToken.None).ConfigureAwait(false);
        await DesktopHeadlessAppBuilder.DispatchAsync<bool>(async () =>
        {
            var model = new WorkspaceBrowserViewModel(fixture.Service);
            using var cancellation = new CancellationTokenSource();
            var monitor = model.MonitorAsync(cancellation.Token);
            try
            {
                model.SelectGroupCommand.Execute(model.Groups.Single());
                model.SelectedProjectTab = 1;
                model.SelectedProjectTab = 3;
                await model.NavigateBackCommand.ExecuteAsync(null).ConfigureAwait(true);
                await Assert.That(model.SelectedProjectTab).IsEqualTo(1);
                await model.NavigateBackCommand.ExecuteAsync(null).ConfigureAwait(true);
                await Assert.That(model.SelectedProjectTab).IsEqualTo(0);
                await model.NavigateForwardCommand.ExecuteAsync(null).ConfigureAwait(true);
                await Assert.That(model.SelectedProjectTab).IsEqualTo(1);
                model.SelectedProjectTab = 2;
                await Assert.That(model.CanNavigateForward).IsFalse();

                model.SelectedProjectTab = 0;
                await model.OpenScopeIssueAsync(model.VisibleIssues.Single()).ConfigureAwait(true);
                var issueReference = model.IssueDetailReference;
                model.CloseIssueDetailCommand.Execute(null);
                await Assert.That(model.IsIssueDetailOpen).IsFalse();
                await model.NavigateBackCommand.ExecuteAsync(null).ConfigureAwait(true);
                await Assert.That(model.IsIssueDetailOpen).IsTrue();
                await Assert.That(model.IssueDetailReference).IsEqualTo(issueReference);
                await model.NavigateForwardCommand.ExecuteAsync(null).ConfigureAwait(true);
                await Assert.That(model.IsIssueDetailOpen).IsFalse();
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
    public async Task OpeningGroupTaskNavigatesDirectlyToTaskDetailWithoutShowingProjectOverviewAsync()
    {
        var previews = new DevAgents.Application.Tasks.TaskPreviewStore(new DevAgents.Infrastructure.Tasks.FileTaskRepository());
        using var fixture = new WorkspaceFixture(taskPreviews: previews);
        var project = await fixture.RegisterAsync().ConfigureAwait(false);
        var selected = fixture.Service.State.Projects.Single().Issues.Issues.Select(item => item.Reference).ToArray();
        var runtimeFixture = new RuntimeFixture();
        using var runtime = runtimeFixture.CreateService();
        var admitted = new DevAgents.Application.Tasks.TaskPreparationService(
            fixture.Service,
            new DevAgents.Infrastructure.Tasks.FileTaskRepository(),
            runtimeFixture.CreateWorkflow(runtime),
            TimeProvider.System);
        var sampleTasks = new DevAgents.Application.Tasks.SampleTaskService(
            fixture.Service, admitted, previews, TimeProvider.System);
        await sampleTasks.PrepareGroupedAsync(project, selected, false, CancellationToken.None).ConfigureAwait(false);

        await DesktopHeadlessAppBuilder.DispatchAsync<bool>(async () =>
        {
            var model = new WorkspaceBrowserViewModel(fixture.Service, tasks: sampleTasks);
            using var cancellation = new CancellationTokenSource();
            var monitor = model.MonitorAsync(cancellation.Token);
            try
            {
                model.SelectGroupCommand.Execute(model.Groups.Single());
                model.SelectedProjectTab = 1;
                var deadline = DateTimeOffset.UtcNow.AddSeconds(5);
                while (model.AggregateTasks.Count == 0 && DateTimeOffset.UtcNow < deadline)
                {
                    await Task.Delay(25).ConfigureAwait(true);
                    Dispatcher.UIThread.RunJobs();
                }

                await Assert.That(model.AggregateTasks.Count).IsGreaterThan(0);
                var targetItem = model.AggregateTasks[0];
                var sawProjectOverview = false;
                model.PropertyChanged += (_, _) =>
                    sawProjectOverview |= model.SelectedEntry is not null && !model.IsTaskDetailOpen && model.ShowProjectOverview;

                await ((CommunityToolkit.Mvvm.Input.IAsyncRelayCommand)targetItem.Open).ExecuteAsync(null).ConfigureAwait(true);
                await Assert.That(sawProjectOverview).IsFalse();
                await Assert.That(model.IsTaskDetailOpen).IsTrue();
                await Assert.That(model.SelectedProjectTab).IsEqualTo(1);
                await Assert.That(model.SelectedTask?.Task.Id).IsEqualTo(targetItem.Task.Id);

                await model.NavigateBackCommand.ExecuteAsync(null).ConfigureAwait(true);
                await Assert.That(model.IsAggregateScope).IsTrue();
                await Assert.That(model.SelectedGroup).IsNotNull();
                await Assert.That(model.IsTaskDetailOpen).IsFalse();
                await Assert.That(model.SelectedProjectTab).IsEqualTo(1);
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
    public async Task HistoryDoesNotRecordAutomaticRedirectsAsync()
    {
        using var fixture = new WorkspaceFixture();
        await fixture.RegisterAsync().ConfigureAwait(false);
        await DesktopHeadlessAppBuilder.DispatchAsync<bool>(async () =>
        {
            var model = new WorkspaceBrowserViewModel(fixture.Service);
            using var cancellation = new CancellationTokenSource();
            var monitor = model.MonitorAsync(cancellation.Token);
            try
            {
                var group = model.Groups.Single();
                var project = group.AllProjects.Single();
                model.SelectGroupCommand.Execute(group);
                model.SelectedProjectTab = 2;

                // Selecting a project without a verified connection redirects SelectedProjectTab to 3;
                // Back should still return directly to the group at tab 2 without an extra intermediate step.
                model.SelectEntryCommand.Execute(project);
                await Assert.That(model.SelectedEntry).IsSameReferenceAs(project);

                await model.NavigateBackCommand.ExecuteAsync(null).ConfigureAwait(true);
                await Assert.That(model.SelectedEntry).IsNull();
                await Assert.That(model.SelectedGroup).IsSameReferenceAs(group);
                await Assert.That(model.SelectedProjectTab).IsEqualTo(2);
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
    public async Task DisposingBrowserDuringCatalogLoadAllowsMonitorShutdownAsync()
    {
        using var fixture = new WorkspaceFixture();
        await fixture.RegisterAsync().ConfigureAwait(false);
        await fixture.Service.CloseAsync(CancellationToken.None).ConfigureAwait(false);
        await DesktopHeadlessAppBuilder.DispatchAsync<bool>(async () =>
        {
            using var model = new WorkspaceBrowserViewModel(fixture.Service);
            using var cancellation = new CancellationTokenSource();
            var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            model.PropertyChanged += (_, args) =>
            {
                if (args.PropertyName != nameof(model.IsCatalogLoading) || !model.IsCatalogLoading)
                {
                    return;
                }

                model.Dispose();
                started.TrySetResult();
            };
            var monitor = model.MonitorAsync(cancellation.Token);
            try
            {
                await started.Task.WaitAsync(TimeSpan.FromSeconds(10)).ConfigureAwait(true);
            }
            finally
            {
                await cancellation.CancelAsync().ConfigureAwait(true);
                await monitor.ConfigureAwait(true);
            }

            await Assert.That(model.IsCatalogLoading).IsFalse();
            return true;
        }, CancellationToken.None).ConfigureAwait(false);
    }

    [Test]
    public async Task CatalogMergeRetainsExistingGroupRowsAndFilteredProjectionAsync()
    {
        await DesktopHeadlessAppBuilder.DispatchAsync<bool>(async () =>
        {
            var repo = WorkspaceNavigationBuilder.CreateEntry(new("repo", [new("origin", "owner/repo", RepositoryPlatform.GitHub,
                "https://github.com/owner/repo.git"),]), null);
            var other = WorkspaceNavigationBuilder.CreateEntry(new("other", [new("origin", "owner/other", RepositoryPlatform.GitHub,
                "https://github.com/owner/other.git"),]), null);
            var root = new WorkspaceRootNode(new("Workspace", "root", true)) { Groups = WorkspaceNavigationBuilder.BuildGroups([repo,]), };
            root.ApplySearch("");
            var originalGroup = root.Children.Single();
            var rowCollection = originalGroup.Children;
            var page = repo.Content;
            var issueRows = page.Rows;
            var partial = WorkspaceNavigationBuilder.RetainDiscoveredGroups(root.Groups, []);
            root.Groups = WorkspaceNavigationBuilder.MergeGroups(root.Groups, partial);
            root.ApplySearch("");
            await Assert.That(root.Children.Single()).IsSameReferenceAs(originalGroup);
            await Assert.That(rowCollection.Single()).IsSameReferenceAs(repo);
            root.Groups = WorkspaceNavigationBuilder.MergeGroups(root.Groups, WorkspaceNavigationBuilder.BuildGroups([repo, other,]));
            root.ApplySearch("");
            await Assert.That(root.Children.Single()).IsSameReferenceAs(originalGroup);
            await Assert.That(originalGroup.Children).IsSameReferenceAs(rowCollection);
            await Assert.That(originalGroup.Projects.Single(project => project.RelativePath == "repo")).IsSameReferenceAs(repo);
            await Assert.That(rowCollection.Count).IsEqualTo(2);

            root.ApplySearch("repo");
            var filtered = root.Children.Single();
            root.ApplySearch("repo");
            await Assert.That(root.Children.Single()).IsSameReferenceAs(filtered);
            await Assert.That(filtered.Projects.Single()).IsSameReferenceAs(repo);
            var moved = WorkspaceNavigationBuilder.CreateEntry(new("repo", [new("origin", "other-owner/repo", RepositoryPlatform.GitHub,
                "https://github.com/other-owner/repo.git"),]), null);
            root.Groups = WorkspaceNavigationBuilder.MergeGroups(root.Groups, WorkspaceNavigationBuilder.BuildGroups([moved, other,]));
            var retained = root.Groups.SelectMany(group => group.AllProjects).Single(project => project.RelativePath == "repo");
            await Assert.That(retained).IsSameReferenceAs(repo);
            await Assert.That(retained.Content).IsSameReferenceAs(page);
            await Assert.That(retained.Content.Rows).IsSameReferenceAs(issueRows);
            return true;
        }, CancellationToken.None).ConfigureAwait(false);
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
            var model = new WorkspaceViewModel(new DesktopChatFixture(),
                runtime, fixture.Service, appearance);
            var window = new MainWindow() { DataContext = model, };
            window.Show();
            try
            {
                await model.Browser.OpenFolderAsync(fixture.Root).ConfigureAwait(true);
                Dispatcher.UIThread.RunJobs();

                var tree = window.FindControl<TreeView>("NavigationTree");
                await Assert.That(tree).IsNotNull();
                await Assert.That(model.Browser.NavigationRoots.Count).IsEqualTo(1);
                var workspaceRoot = (WorkspaceRootNode)model.Browser.NavigationRoots[0];
                await Assert.That(workspaceRoot.Children.Count).IsEqualTo(3);

                // Select a nested subgroup via NavigationTree.SelectedItem
                var engineering = model.Browser.Groups.Single(group => group.Name == "engineering");
                var manufacturing = engineering.Subgroups.Single();
                tree!.SelectedItem = manufacturing;
                Dispatcher.UIThread.RunJobs();

                await Assert.That(model.Browser.SelectedGroup).IsSameReferenceAs(manufacturing);
                await Assert.That(model.Browser.SelectedEntry).IsNull();
                await Assert.That(model.Browser.ShowManagement).IsTrue();
                await Assert.That(model.Browser.ScopeTitle).IsEqualTo("manufacturing");
                await Assert.That(manufacturing.Subgroups.Count).IsEqualTo(1);
                await Assert.That(manufacturing.Subgroups[0].Name).IsEqualTo("automation");
                await Assert.That(manufacturing.AllGroups.Count(group => group.Projects.Count > 0)).IsEqualTo(1);
                await Assert.That(model.HeaderBreadcrumbs.Select(crumb => crumb.Label).ToArray())
                    .IsEquivalentTo(["engineering", "manufacturing", "Issues",]);
                await Assert.That(model.HeaderBreadcrumbs[0].IsLink).IsTrue();
                await Assert.That(model.HeaderBreadcrumbs[1].IsLink).IsTrue();
                await Assert.That(model.HeaderBreadcrumbs[0].HasIcon).IsTrue();
                await Assert.That(model.HeaderBreadcrumbs.All(crumb => crumb.HasIcon)).IsTrue();
                var workspaceChoices = await model.WorkspaceBreadcrumbChoices.Single().Children!.Invoke().ConfigureAwait(true);
                await Assert.That(workspaceChoices.Any(choice => choice.Children is not null)).IsTrue();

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
                await Assert.That(selectionBorder.Margin.Top).IsEqualTo(selectionBorder.Margin.Bottom);
                await Assert.That(selectionBorder.Margin.Top).IsEqualTo(1);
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
                    await Assert.That(model.HeaderBreadcrumbs[^1].HasIcon).IsTrue();
                }

                model.Browser.SelectedProjectTab = 0;

                // Refresh preserves selected project in NavigationRoots/SelectedNavigation
                await model.Browser.DiscoverCommand.ExecuteAsync(null).ConfigureAwait(true);
                Dispatcher.UIThread.RunJobs();
                await Assert.That(model.Browser.SelectedEntry?.RelativePath).IsEqualTo("repo");
                await Assert.That(model.Browser.SelectedNavigation).IsSameReferenceAs(model.Browser.SelectedEntry);

                // Live language switch updates the Local Git group.
                model.SelectedLanguage = model.LanguageOptions.Single(option => option.Value == AppearanceLanguage.SimplifiedChinese);
                await Task.Delay(50).ConfigureAwait(true);
                Dispatcher.UIThread.RunJobs();
                await Assert.That(model.Browser.Groups.Single(group => group.IsLocal).Name).IsEqualTo("本地 Git");
                var engAfterZh = model.Browser.Groups.Single(group => group.Name == "engineering");
                model.Browser.SelectGroupCommand.Execute(engAfterZh);
                Dispatcher.UIThread.RunJobs();
                await Assert.That(engAfterZh.Subgroups[0].ProjectCount).IsEqualTo(1);

                // Switch back to English and Workspace Home
                model.SelectedLanguage = model.LanguageOptions.Single(option => option.Value == AppearanceLanguage.English);
                await Task.Delay(50).ConfigureAwait(true);
                Dispatcher.UIThread.RunJobs();
                model.OpenWorkspaceHomeCommand.Execute(null);
                Dispatcher.UIThread.RunJobs();
                await Assert.That(model.Browser.SelectedGroup).IsNull();
                await Assert.That(model.Browser.SelectedEntry).IsNull();
                await Assert.That(model.Browser.SelectedNavigation).IsSameReferenceAs(model.Browser.NavigationRoots.Single());
                await Assert.That(model.HeaderBreadcrumbs.Select(crumb => crumb.Label).ToArray()).IsEquivalentTo(["Issues",]);

                model.OpenApplicationHomeCommand.Execute(null);
                await Assert.That(model.Browser.IsAtRoot).IsTrue();
                await Assert.That(model.Browser.IsOpen).IsTrue();
                await Assert.That(model.Browser.SelectedNavigation).IsNull();
            }
            finally
            {
                await DesktopHeadlessAppBuilder.CloseMainWindowAsync(window).ConfigureAwait(true);
            }

            return true;
        }, CancellationToken.None).ConfigureAwait(false);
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
            var model = new WorkspaceViewModel(new DesktopChatFixture(),
                runtime, fixture.Service, appearance);
            var window = new MainWindow() { DataContext = model, };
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
                await Assert.That(model.Browser.NavigationRoots.Count).IsEqualTo(1);
                var eng = ((WorkspaceRootNode)model.Browser.NavigationRoots[0]).Children.Single();
                await Assert.That(eng.ProjectCount).IsEqualTo(1);
                await Assert.That(model.Browser.SelectedEntry).IsSameReferenceAs(ownerProject);
                await Assert.That(model.Browser.SelectedNavigation).IsNull();

                // Filter by subgroup name keeps descendant projects
                model.Browser.NavigationSearch = "manufacturing";
                Dispatcher.UIThread.RunJobs();
                await Assert.That(model.Browser.NavigationRoots.Count).IsEqualTo(1);
                var filteredEng = ((WorkspaceRootNode)model.Browser.NavigationRoots[0]).Children.Single();
                await Assert.That(filteredEng.Subgroups.Single().Name).IsEqualTo("manufacturing");
                await Assert.That(filteredEng.ProjectCount).IsEqualTo(1);

                // Clear search restores full tree and re-syncs SelectedNavigation
                model.Browser.NavigationSearch = "";
                Dispatcher.UIThread.RunJobs();
                await Assert.That(((WorkspaceRootNode)model.Browser.NavigationRoots.Single()).Children.Count).IsEqualTo(3);
                await Assert.That(model.Browser.SelectedEntry).IsSameReferenceAs(ownerProject);
                await Assert.That(model.Browser.SelectedNavigation).IsSameReferenceAs(ownerProject);
            }
            finally
            {
                await DesktopHeadlessAppBuilder.CloseMainWindowAsync(window).ConfigureAwait(true);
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
                var workspaceRoot = (WorkspaceRootNode)initialRoots.Single();
                var group = workspaceRoot.Children.Single(child => child.Name == "owner");
                var treeChanges = 0;
                initialRoots.CollectionChanged += (_, _) => treeChanges++;
                workspaceRoot.Children.CollectionChanged += (_, _) => treeChanges++;
                group.Children.CollectionChanged += (_, _) => treeChanges++;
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
                await Assert.That(treeChanges).IsEqualTo(0);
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
    public async Task LatestTreeSelectionRemainsVisibleWhileAnotherWorkspaceIsOpeningAsync()
    {
        using var fixture = new WorkspaceFixture();
        await fixture.RegisterAsync().ConfigureAwait(false);
        var firstRoot = fixture.Service.State.Root;
        var other = Path.Combine(fixture.Root, "other-workspace");
        Directory.CreateDirectory(other);
        await fixture.Service.OpenAsync(other, CancellationToken.None).ConfigureAwait(false);
        var otherRoot = fixture.Service.State.Root;
        await fixture.Service.OpenAsync(fixture.Root, CancellationToken.None).ConfigureAwait(false);
        await fixture.Service.RefreshDueAsync(CancellationToken.None).ConfigureAwait(false);
        await DesktopHeadlessAppBuilder.DispatchAsync<bool>(async () =>
        {
            var model = new WorkspaceBrowserViewModel(fixture.Service);
            using var cancellation = new CancellationTokenSource();
            var monitor = model.MonitorAsync(cancellation.Token);
            try
            {
                var deadline = DateTimeOffset.UtcNow.AddSeconds(10);
                while (model.RegisteredWorkspaceNodes.Count < 2 && DateTimeOffset.UtcNow < deadline)
                {
                    await Task.Delay(10).ConfigureAwait(true);
                }

                var entry = model.Groups.SelectMany(group => group.AllProjects).Single();
                model.SelectedNavigation = entry;
                Dispatcher.UIThread.RunJobs();
                await Assert.That(model.VisibleIssues.Count).IsEqualTo(1);
                var rows = model.VisibleIssues;
                var otherNode = model.RegisteredWorkspaceNodes.Single(node => node.Path == otherRoot);
                fixture.DiscoveryStarted = new(TaskCreationOptions.RunContinuationsAsynchronously);
                fixture.DiscoveryGate = new(TaskCreationOptions.RunContinuationsAsynchronously);
                var opening = model.NavigateTreeItemAsync(otherNode);
                await fixture.DiscoveryStarted.Task.WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(true);
                await Assert.That(model.RootDirectory).IsEqualTo(otherRoot);
                model.SelectedNavigation = entry;
                await Assert.That(model.SelectedEntry).IsSameReferenceAs(entry);
                await Assert.That(model.RootDirectory).IsEqualTo(firstRoot);
                await Assert.That(model.VisibleIssues).IsSameReferenceAs(rows);
                await Assert.That(model.VisibleIssues.Count).IsEqualTo(1);
                fixture.DiscoveryGate.TrySetResult();
                await opening.WaitAsync(TimeSpan.FromSeconds(10)).ConfigureAwait(true);
                await Assert.That(fixture.Service.State.Root).IsEqualTo(firstRoot);
                await Assert.That(model.SelectedEntry).IsSameReferenceAs(entry);
                await Assert.That(model.VisibleIssues).IsSameReferenceAs(rows);

                fixture.DiscoveryStarted = new(TaskCreationOptions.RunContinuationsAsynchronously);
                fixture.DiscoveryGate = new(TaskCreationOptions.RunContinuationsAsynchronously);
                opening = model.NavigateTreeItemAsync(otherNode);
                await fixture.DiscoveryStarted.Task.WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(true);
                model.ShowApplicationHomeCommand.Execute(null);
                await Assert.That(model.IsAtRoot).IsTrue();
                fixture.DiscoveryGate.TrySetResult();
                await opening.WaitAsync(TimeSpan.FromSeconds(10)).ConfigureAwait(true);
                await Assert.That(model.IsAtRoot).IsTrue();
                await Assert.That(model.SelectedEntry).IsNull();
                await Assert.That(model.SelectedNavigation).IsNull();
            }
            finally
            {
                fixture.DiscoveryGate?.TrySetResult();
                await cancellation.CancelAsync().ConfigureAwait(true);
                await monitor.ConfigureAwait(true);
            }

            return true;
        }, CancellationToken.None).ConfigureAwait(false);
    }

    [Test]
    public async Task MissingCheckoutReportsTheCurrentReadErrorAndAllowsRetryAsync()
    {
        var slot = new ProjectPageViewModel.ReadSlot<string>();
        var pending = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        var read = slot.ReadAsync(() => pending.Task, false);
        var shared = slot.ReadAsync(() => Task.FromResult("unexpected"), true);
        await Assert.That(ReferenceEquals(shared, read)).IsTrue();
        pending.SetException(new DirectoryNotFoundException("Checkout removed"));
        await Assert.That(() => read).Throws<DirectoryNotFoundException>();
        await Assert.That(slot.Value).IsNull();
        await Assert.That(await slot.ReadAsync(() => Task.FromResult("restored"), true).ConfigureAwait(false)).IsEqualTo("restored");
    }

    [Test]
    public async Task ObsoleteProjectReadFailureCannotReplaceNewerContentAsync()
    {
        var slot = new ProjectPageViewModel.ReadSlot<string>();
        var stale = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        var first = slot.ReadAsync(() => stale.Task, false);
        var second = await slot.ReadAsync(() => Task.FromResult("current"), false).ConfigureAwait(false);
        stale.SetException(new IOException("obsolete failure"));
        await Assert.That(await first.ConfigureAwait(false)).IsNull();
        await Assert.That(second).IsEqualTo("current");
        await Assert.That(slot.Value).IsEqualTo("current");
        slot.MarkStale();
        await Assert.That(await slot.ReadAsync(() => Task.FromResult("updated"), true).ConfigureAwait(false)).IsEqualTo("updated");
    }

    [Test]
    public async Task IssuePagesDefaultToMyAssignmentsAndRetainIndependentSearchAsync()
    {
        using var fixture = new WorkspaceFixture();
        var assigned = fixture.Issues.Single();
        fixture.Issues = [assigned, assigned with
        {
            Id = assigned.Id + 1, Number = assigned.Number + 1, Url = new("https://github.com/owner/repo/issues/2"), Assignees = [],
        },];
        await fixture.RegisterAsync().ConfigureAwait(false);
        await DesktopHeadlessAppBuilder.DispatchAsync<bool>(async () =>
        {
            var model = new WorkspaceBrowserViewModel(fixture.Service);
            using var cancellation = new CancellationTokenSource();
            var monitor = model.MonitorAsync(cancellation.Token);
            try
            {
                var group = model.Groups.Single();
                var entry = group.AllProjects.Single();
                model.SelectEntryCommand.Execute(entry);
                Dispatcher.UIThread.RunJobs();
                await Assert.That(model.IssueQueryChips.Single().Token.Value).IsEqualTo("@me");
                await Assert.That(model.VisibleIssues.Single().Issue.Id).IsEqualTo(assigned.Id);
                model.ClearIssueQuery();
                await Assert.That(model.VisibleIssues.Count).IsEqualTo(2);
                model.SelectGroupCommand.Execute(group);
                await Assert.That(model.IssueQueryChips.Single().Token.Value).IsEqualTo("@me");
                await Assert.That(model.VisibleIssues.Count).IsEqualTo(1);
                model.ManageWorkspaceCommand.Execute(null);
                await Assert.That(model.Search).IsEqualTo(IssueQuery.DEFAULT_QUERY);
                await Assert.That(model.IssueQueryChips.Single().Token.Value).IsEqualTo("@me");
                await Assert.That(model.VisibleIssues.Single().Issue.Id).IsEqualTo(assigned.Id);
                model.ShowApplicationHomeCommand.Execute(null);
                await Assert.That(model.Search).IsEqualTo(IssueQuery.DEFAULT_QUERY);
                await Assert.That(model.IssueQueryChips.Single().Token.Value).IsEqualTo("@me");
                await Assert.That(model.VisibleIssues.Single().Issue.Id).IsEqualTo(assigned.Id);
                model.SelectEntryCommand.Execute(entry);
                Dispatcher.UIThread.RunJobs();
                await Assert.That(model.Search).IsEmpty();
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
    public async Task WorkspaceRenameUsesTheMainWindowDialogHostAsync()
    {
        using var fixture = new WorkspaceFixture();
        await fixture.RegisterAsync().ConfigureAwait(false);
        await DesktopHeadlessAppBuilder.DispatchAsync<bool>(async () =>
        {
            using var runtime = new RuntimeFixture().CreateService();
            using var appearance = new AppearanceFixture().CreateService();
            var model = new WorkspaceViewModel(new DesktopChatFixture(), runtime,
                fixture.Service, appearance);
            var window = new MainWindow() { DataContext = model, };
            window.Show();
            try
            {
                await model.Browser.OpenFolderAsync(fixture.Root).ConfigureAwait(true);
                var workspace = model.Browser.RecentWorkspaces.Single();
                window.ShowWorkspaceRename(model.Browser, workspace);
                await Task.Delay(150).ConfigureAwait(true);
                var rename = window.GetVisualDescendants().OfType<WorkspaceRenameDialog>().Single();
                var name = rename.FindControl<TextBox>("WorkspaceNameInput")!;
                await Assert.That(window.OwnedWindows).IsEmpty();
                await Assert.That(name.Text).IsEqualTo(workspace.Name);
                name.Text = "";
                await Task.Delay(20).ConfigureAwait(true);
                await Assert.That(rename.FindControl<Button>("RenameButton")!.IsEnabled).IsFalse();
                var point = new Point(25, window.Bounds.Height - 25);
                window.MouseDown(point, MouseButton.Left);
                window.MouseUp(point, MouseButton.Left);

                // Leave the status bar before dismissing the overlay so its tooltip cannot outlive the test window.
                window.MouseMove(new Point(1, 1));
                var deadline = DateTimeOffset.UtcNow.AddSeconds(5);
                while (rename.IsAttachedToVisualTree() && rename.IsEffectivelyVisible && DateTimeOffset.UtcNow < deadline)
                {
                    await Task.Delay(10).ConfigureAwait(true);
                }

                await Assert.That(rename.IsAttachedToVisualTree() && rename.IsEffectivelyVisible).IsFalse();
                await Assert.That(model.Browser.RecentWorkspaces.Single().Name).IsEqualTo(workspace.Name);
                window.ShowWorkspaceRename(model.Browser, workspace);
                await Task.Delay(150).ConfigureAwait(true);
                rename = window.GetVisualDescendants().OfType<WorkspaceRenameDialog>().Single(item => item.IsEffectivelyVisible);
                rename.FindControl<TextBox>("WorkspaceNameInput")!.Text = "Renamed Workspace";
                await Task.Delay(20).ConfigureAwait(true);
                rename.FindControl<Button>("RenameButton")!.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                deadline = DateTimeOffset.UtcNow.AddSeconds(5);
                while (model.Browser.RecentWorkspaces.Single().Name != "Renamed Workspace" && DateTimeOffset.UtcNow < deadline)
                {
                    await Task.Delay(10).ConfigureAwait(true);
                }

                await Assert.That(model.Browser.RecentWorkspaces.Single().Name).IsEqualTo("Renamed Workspace");
            }
            finally
            {
                await DesktopHeadlessAppBuilder.CloseMainWindowAsync(window).ConfigureAwait(true);
            }

            return true;
        }, CancellationToken.None).ConfigureAwait(false);
    }

    [Test]
    public async Task ClosedWorkspaceIssuesDisappearWhenTheirConnectionIsRemovedAsync()
    {
        using var fixture = new WorkspaceFixture();
        await fixture.RegisterAsync().ConfigureAwait(false);
        var closedRoot = fixture.Service.State.Root!;
        var connection = fixture.Service.State.Connections.Single().Connection.Id;
        var otherRoot = Path.Combine(fixture.Root, "other-workspace");
        Directory.CreateDirectory(otherRoot);
        await fixture.Service.OpenAsync(otherRoot, CancellationToken.None).ConfigureAwait(false);
        await DesktopHeadlessAppBuilder.DispatchAsync<bool>(async () =>
        {
            using var model = new WorkspaceBrowserViewModel(fixture.Service);
            using var cancellation = new CancellationTokenSource();
            var monitor = model.MonitorAsync(cancellation.Token);
            try
            {
                // Initial catalog loading can reset the aggregate query when the connection becomes available.
                var deadline = DateTimeOffset.UtcNow.AddSeconds(30);
                while ((model.IsCatalogLoading || !model.RegisteredWorkspaceNodes.Any(node => node.Path == closedRoot
                    && node.Groups.SelectMany(group => group.AllProjects).Any(entry => entry.Project?.Issues.Issues.Count > 0)))
                    && DateTimeOffset.UtcNow < deadline)
                {
                    await Task.Delay(10).ConfigureAwait(true);
                }

                var closed = model.RegisteredWorkspaceNodes.Single(node => node.Path == closedRoot);
                model.ShowApplicationHomeCommand.Execute(null);
                model.ClearIssueQuery();
                await Assert.That(model.VisibleIssues.Count).IsEqualTo(1);
                await fixture.Service.RemoveConnectionAsync(connection, CancellationToken.None).ConfigureAwait(true);
                deadline = DateTimeOffset.UtcNow.AddSeconds(5);
                while (model.Connections.Count > 0 && DateTimeOffset.UtcNow < deadline)
                {
                    await Task.Delay(10).ConfigureAwait(true);
                }

                await Assert.That(model.Connections).IsEmpty();
                await Assert.That(model.VisibleIssues).IsEmpty();
                await Assert.That(closed.Groups.SelectMany(group => group.AllProjects)
                    .All(entry => entry.Project is null || entry.Project.Issues.Issues.Count == 0)).IsTrue();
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
    public async Task NavigationRetainsOnlyScrolledOffAncestorHeadersAsync()
    {
        await DesktopHeadlessAppBuilder.DispatchAsync<bool>(async () =>
        {
            static WorkspaceProjectGroup Group(string name)
            {
                var entries = Enumerable.Range(1, 40).Select(index => new WorkspaceProjectEntry($"Project {index}", name,
                    $"{name}/repo{index}", null, null)).ToArray();
                return new(name, name, RepositoryPlatform.GitLab, "gitlab.com", name, false, [], entries);
            }

            var first = Group("first");
            var second = Group("second");
            var root = new WorkspaceRootNode(new("Workspace", "workspace", true)) { Groups = [first, second,], };
            root.ApplySearch("");
            var tree = new TreeView()
            {
                Width = 260,
                Height = 280,
                ItemsSource = new WorkspaceRootNode[] { root, },
                ItemTemplate = new FuncTreeDataTemplate<object>((item, _) => new NavigationNodeLabel() { DataContext = item, },
                    item => item switch
                    {
                        WorkspaceRootNode node => node.Children,
                        WorkspaceProjectGroup group => group.Children,
                        _ => Array.Empty<object>(),
                    }),
            };
            tree.ContainerPrepared += (_, args) =>
            {
                if (args.Container is not TreeViewItem item)
                {
                    return;
                }

                item.IsExpanded = true;
            };
            var headers = new NavigationStickyHeaders(tree);
            var window = new Window() { Width = 280, Height = 320, Content = tree, };
            window.Show();
            try
            {
                window.UpdateLayout();
                Dispatcher.UIThread.RunJobs();
                foreach (var item in tree.GetVisualDescendants().OfType<TreeViewItem>()
                    .Where(item => item.DataContext is WorkspaceProjectGroup))
                {
                    item.IsExpanded = true;
                }

                window.UpdateLayout();
                Dispatcher.UIThread.RunJobs();
                var scroll = tree.GetVisualDescendants().OfType<ScrollViewer>().First();
                scroll.Offset = new(0, 160);
                window.UpdateLayout();
                Dispatcher.UIThread.RunJobs();
                headers.Invalidate();
                Dispatcher.UIThread.RunJobs();
                var deadline = DateTimeOffset.UtcNow.AddSeconds(3);
                while (headers.Rows.Count != 2 && DateTimeOffset.UtcNow < deadline)
                {
                    await Task.Delay(10).ConfigureAwait(true);
                    window.UpdateLayout();
                    headers.Invalidate();
                    Dispatcher.UIThread.RunJobs();
                }

                await Assert.That(headers.Rows.Select(item => item.Node)).IsEquivalentTo(new object[] { root, first, });
                scroll.Offset = default;
                window.UpdateLayout();
                Dispatcher.UIThread.RunJobs();
                await Assert.That(headers.Rows).IsEmpty();
            }
            finally
            {
                window.Close();
            }

            return true;
        }, CancellationToken.None).ConfigureAwait(false);
    }

    [Test]
    public async Task SelectingAProjectWithManyIssuesPublishesSelectionBeforeBackgroundRowsAsync()
    {
        using var fixture = new WorkspaceFixture();
        var original = fixture.Issues.Single();
        fixture.Issues = Enumerable.Range(1, 300).Select(number => original with
        {
            Id = 1000 + number,
            Number = number,
            Url = new($"https://github.com/owner/repo/issues/{number}"),
        }).ToArray();
        var identity = await fixture.RegisterAsync().ConfigureAwait(false);
        await fixture.Service.RefreshAsync(identity, CancellationToken.None).ConfigureAwait(false);
        await DesktopHeadlessAppBuilder.DispatchAsync<bool>(async () =>
        {
            var model = new WorkspaceBrowserViewModel(fixture.Service);
            using var cancellation = new CancellationTokenSource();
            var monitor = model.MonitorAsync(cancellation.Token);
            try
            {
                var root = model.NavigationRoots;
                var entry = model.Groups.Single().AllProjects.Single();
                model.SelectEntryCommand.Execute(entry);
                await Assert.That(model.SelectedEntry).IsSameReferenceAs(entry);
                await Assert.That(model.NavigationRoots).IsSameReferenceAs(root);
                var deadline = DateTimeOffset.UtcNow.AddSeconds(10);
                while (model.VisibleIssues.Count != 300 && DateTimeOffset.UtcNow < deadline)
                {
                    await Task.Delay(10).ConfigureAwait(true);
                }

                await Assert.That(model.VisibleIssues.Count).IsEqualTo(300);
                await Assert.That(model.SelectedEntry).IsSameReferenceAs(entry);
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
    public async Task AggregateSearchPublishesOnlyLatestResultsAndReusesUnfilteredRowsAsync()
    {
        using var fixture = new WorkspaceFixture();
        await DesktopHeadlessAppBuilder.DispatchAsync<bool>(async () =>
        {
            var browser = new WorkspaceBrowserViewModel(fixture.Service);
            var command = new CommunityToolkit.Mvvm.Input.RelayCommand(() => { });
            var tasks = Enumerable.Range(1, 300).Select(id => new AggregateTaskItem($"group/project-{id}",
                $"project-{id}", $"owner/group/project-{id}",
                new(id, [new(1, "development", $"Task-{id}", "Deliver", "Context", [], [], [], "main", "commit", [], [], "Delivery"),],
                    null), new(fixture.Root, Guid.NewGuid(), new(RepositoryPlatform.GitHub, new("https://api.github.com"), id), id),
                command)).ToArray();
            var reviews = Enumerable.Range(1, 300).Select(id => new AggregateReviewItem($"group/project-{id}",
                new(id, id, id, new($"https://github.com/owner/repo/pull/{id}"), [$"candidate-{id}",]), command)).ToArray();
            browser.AggregateTasks = tasks;
            browser.AggregateReviews = reviews;
            browser.ReviewSearch = "";
            await Assert.That(browser.VisibleAggregateTasks).IsSameReferenceAs(tasks);
            await Assert.That(browser.VisibleAggregateReviews).IsSameReferenceAs(reviews);

            browser.TaskSearch = "Task-2";
            browser.ReviewSearch = "candidate-2";
            browser.TaskSearch = "Task-300";
            browser.ReviewSearch = "candidate-300";
            var deadline = DateTimeOffset.UtcNow.AddSeconds(10);
            while ((browser.VisibleAggregateTasks.Count != 1 || browser.VisibleAggregateReviews.Count != 1)
                && DateTimeOffset.UtcNow < deadline)
            {
                await Task.Delay(10).ConfigureAwait(true);
            }

            await Assert.That(browser.VisibleAggregateTasks.Single().Task.Id).IsEqualTo(300);
            await Assert.That(browser.VisibleAggregateReviews.Single().Review.Id).IsEqualTo(300);
            browser.TaskSearch = "";
            browser.ReviewSearch = "";
            await Assert.That(browser.VisibleAggregateTasks).IsSameReferenceAs(tasks);
            await Assert.That(browser.VisibleAggregateReviews).IsSameReferenceAs(reviews);
            browser.FilterTaskProjectCommand.Execute("group/project-300");
            await Assert.That(browser.VisibleAggregateTasks.Single().Task.Id).IsEqualTo(300);
            browser.ClearTaskSearchCommand.Execute(null);
            await Assert.That(browser.VisibleAggregateTasks).IsSameReferenceAs(tasks);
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
            var model = new WorkspaceViewModel(new DesktopChatFixture(),
                runtime, fixture.Service, appearance);
            var window = new MainWindow() { DataContext = model, };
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
                window.MouseMove(new Point(1, 1));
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
                var toggleIcons = chatToggle.GetVisualDescendants().OfType<MaterialIcon>().ToArray();
                await Assert.That(toggleIcons.Length).IsEqualTo(2);
                await Assert.That(toggleIcons[0].Kind).IsEqualTo(MaterialIconKind.ChatProcessing);
                await Assert.That(toggleIcons[1].Kind).IsEqualTo(MaterialIconKind.ChatProcessingOutline);
                await Assert.That(toggleIcons[0].IsVisible).IsFalse();
                await Assert.That(toggleIcons[1].IsVisible).IsTrue();
                chatToggle.Command.Execute(null);
                Dispatcher.UIThread.RunJobs();
                await Assert.That(model.ShowChat).IsTrue();
                await Assert.That(chatSplitView.IsPaneOpen).IsTrue();
                await Assert.That(chatSplitView.OpenPaneLength).IsEqualTo(380);
                await Assert.That(toggleIcons[0].IsVisible).IsTrue();
                await Assert.That(toggleIcons[1].IsVisible).IsFalse();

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
            }
            finally
            {
                await DesktopHeadlessAppBuilder.CloseMainWindowAsync(window).ConfigureAwait(true);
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

    private sealed class ScopedPreparationFixture : ITaskService
    {
        public string? PreparedRoot { get; private set; }

        public RepositoryIdentity? PreparedProject { get; private set; }

        public IReadOnlyList<TaskIssueSelection> PreparedIssues { get; private set; } = [];

        public bool Queued { get; private set; }

        public Task<TaskProjectView> ReadAsync(RepositoryIdentity project, CancellationToken cancellationToken)
        {
            return Task.FromResult(new TaskProjectView([], [], [], []));
        }

        public Task<TaskPreparation> PrepareAsync(RepositoryIdentity project, IReadOnlyList<TaskIssueSelection> selection, bool queue,
            CancellationToken cancellationToken)
        {
            throw new NotSupportedException();
        }

        public Task<TaskPreparation> PrepareInWorkspaceAsync(string root, Guid projectStateId, RepositoryIdentity project,
            IReadOnlyList<TaskIssueSelection> selection, bool queue, CancellationToken cancellationToken)
        {
            PreparedRoot = root;
            PreparedProject = project;
            PreparedIssues = selection;
            Queued = queue;
            return Task.FromResult(new TaskPreparation(Guid.NewGuid(), selection, "main", queue, PreparationStatus.Prepared,
                [], [], [], null, null));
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
}