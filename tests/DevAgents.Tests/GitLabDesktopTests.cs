// -----------------------------------------------------------------------
// <copyright file="GitLabDesktopTests.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;

using DevAgents.Application.Contracts.Dtos;
using DevAgents.Desktop.ViewModels;
using DevAgents.Desktop.Views;

namespace DevAgents.Tests;

internal sealed class GitLabDesktopTests
{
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
                await Assert.That(tabs.Items.OfType<TabItem>().Take(3).All(item => item.IsEnabled)).IsTrue();

                await fixture.Service.RemoveConnectionAsync(second.Connection.Id, CancellationToken.None).ConfigureAwait(true);
                await fixture.Service.RemoveConnectionAsync(original, CancellationToken.None).ConfigureAwait(true);
                Dispatcher.UIThread.RunJobs();
                await Assert.That(model.HasConnectedProject).IsFalse();
                await Assert.That(tabs.Items.OfType<TabItem>().Take(3).All(item => !item.IsEnabled)).IsTrue();

                fixture.GitLabProvider.DeniedRepositoryToken = "blocked-scope";
                await fixture.Service.ConnectAsync("blocked-scope", true, null, CancellationToken.None, null,
                    RepositoryPlatform.GitLab, "http://192.168.1.10:8080").ConfigureAwait(true);
                Dispatcher.UIThread.RunJobs();
                await fixture.GitLabProvider.DeniedRepositoryRead.Task.WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(true);
                await Assert.That(model.HasConnectedProject).IsFalse();

                await fixture.Service.ConnectAsync("accessible-scope", true, null, CancellationToken.None, null,
                    RepositoryPlatform.GitLab, "http://192.168.1.10:8080").ConfigureAwait(true);
                Dispatcher.UIThread.RunJobs();
                Dispatcher.UIThread.RunJobs();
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