// -----------------------------------------------------------------------
// <copyright file="CatalogRefreshTests.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Interactivity;
using Avalonia.LogicalTree;
using Avalonia.Threading;
using Avalonia.VisualTree;

using DevAgents.Application.Contracts.Dtos;
using DevAgents.Application.Tasks;
using DevAgents.Application.Workspaces;
using DevAgents.Desktop.Controls;
using DevAgents.Desktop.Models;
using DevAgents.Desktop.ViewModels;
using DevAgents.Desktop.Views;
using DevAgents.Infrastructure.Tasks;
using DevAgents.Infrastructure.Workspaces;

using Microsoft.Extensions.Logging.Abstractions;

namespace DevAgents.Tests;

internal sealed class CatalogRefreshTests
{
    [Test]
    [Arguments(ProjectTabIndex.TASKS)]
    [Arguments(ProjectTabIndex.REVIEWS)]
    public async Task BackgroundSyncKeepsVisibleRowsAndScrollPositionAsync(int tab)
    {
        const int count = 16;
        var store = new FileTaskRepository();
        using var fixture = new WorkspaceFixture(taskPreviews: new(store));
        fixture.PullRequests = Enumerable.Range(1, count).Select(CreateReview).ToArray();
        var project = await fixture.RegisterAsync().ConfigureAwait(false);
        var stateId = fixture.Service.State.Projects.Single().Registration.ProjectStateId;
        var tasks = Enumerable.Range(1, count).Select(id => WorkspaceFixture.CreatePreviewTask(id, $"Task {id}")).ToArray();
        await store.UpdatePreviewAsync(stateId, project, fixture.Checkout, view => (view with { Tasks = tasks, }, true),
            CancellationToken.None).ConfigureAwait(false);
        await fixture.Service.CloseAsync(CancellationToken.None).ConfigureAwait(false);

        await DesktopHeadlessAppBuilder.DispatchAsync<bool>(async () =>
        {
            using var browser = new WorkspaceBrowserViewModel(fixture.Service,
                workspaceOptions: new() { SchedulerTickInterval = TimeSpan.FromMilliseconds(30), });
            using var cancellation = new CancellationTokenSource();
            var monitor = browser.MonitorAsync(cancellation.Token);
            var view = new WorkspaceBrowserView() { DataContext = browser, };
            var window = new Window() { Content = view, Width = 960, Height = 540, };
            window.Show();
            try
            {
                browser.SelectedProjectTab = tab;
                await WaitUntilAsync(() => !browser.IsCatalogLoading && browser.VisibleAggregateTasks.Count == count
                    && browser.VisibleObservedReviews.Count == count).ConfigureAwait(true);
                Dispatcher.UIThread.RunJobs();
                window.UpdateLayout();
                await Assert.That(view.FindControl<TextBlock>("TaskTabCount")!.Text).IsEqualTo("16");
                await Assert.That(view.FindControl<TextBlock>("ReviewTabCount")!.Text).IsEqualTo("16");
                var isTasks = tab == ProjectTabIndex.TASKS;
                var scroll = view.GetVisualDescendants().OfType<ScrollViewer>()
                    .Single(item => item.Name == (isTasks ? "AggregateTasksScrollViewer" : "ReviewsScrollViewer"));
                var bar = scroll.GetVisualDescendants().OfType<ScrollBar>()
                    .Single(item => item.Orientation == Avalonia.Layout.Orientation.Vertical);
                await Assert.That(bar.IsEffectivelyVisible).IsTrue();
                await Assert.That(bar.Opacity).IsEqualTo(1);
                await Assert.That(bar.IsHitTestVisible).IsTrue();
                await Assert.That(scroll.Bounds.Right).IsLessThanOrEqualTo(((Control)scroll.Parent!).Bounds.Width);
                scroll.Offset = new(0, 180);
                window.UpdateLayout();
                var offset = scroll.Offset;
                await Assert.That(offset.Y).IsGreaterThan(0);
                var list = (ItemsControl)scroll.Content!;
                var source = list.ItemsSource;
                var first = list.Items[0];
                browser.SelectedObservedReview = browser.VisibleObservedReviews[0];
                var selected = browser.SelectedObservedReview;

                // The inactive workspace has a live snapshot but no on-disk observation cache.
                fixture.IssueStarted = new(TaskCreationOptions.RunContinuationsAsynchronously);
                fixture.IssueGate = new(TaskCreationOptions.RunContinuationsAsynchronously);
                var node = browser.RegisteredWorkspaceNodes.Single();
                node.NextSynchronizationAt = DateTimeOffset.UtcNow;
                await fixture.IssueStarted.Task.WaitAsync(TimeSpan.FromSeconds(30)).ConfigureAwait(true);
                window.UpdateLayout();
                await Assert.That(list.ItemCount).IsEqualTo(count);
                await Assert.That(list.ItemsSource).IsSameReferenceAs(source);
                await Assert.That(list.Items[0]).IsSameReferenceAs(first);
                await Assert.That(scroll.Offset).IsEqualTo(offset);

                fixture.IssueGate.SetResult();
                await WaitUntilAsync(() => !browser.IsCatalogLoading).ConfigureAwait(true);
                window.UpdateLayout();
                await Assert.That(list.Items[0]).IsSameReferenceAs(first);
                await Assert.That(browser.SelectedObservedReview).IsSameReferenceAs(selected);
                await Assert.That(scroll.Offset).IsEqualTo(offset);

                fixture.PullRequests = [];
                await store.UpdatePreviewAsync(stateId, project, fixture.Checkout, view => (view with { Tasks = [], }, true),
                    CancellationToken.None).ConfigureAwait(true);
                node.NextSynchronizationAt = DateTimeOffset.UtcNow;
                await WaitUntilAsync(() => !browser.IsCatalogLoading && list.ItemCount == 0).ConfigureAwait(true);
                window.UpdateLayout();
                await Assert.That(bar.IsVisible).IsFalse();
            }
            finally
            {
                fixture.IssueGate?.TrySetResult();
                window.Close();
                await cancellation.CancelAsync().ConfigureAwait(true);
                await monitor.ConfigureAwait(true);
            }

            return true;
        }, CancellationToken.None).ConfigureAwait(false);
    }

    [Test]
    public async Task ScrollingReusesReviewControlsWithCurrentTitlesAndClickTargetsAsync()
    {
        await DesktopHeadlessAppBuilder.DispatchAsync<bool>(async () =>
        {
            using var fixture = new WorkspaceFixture();
            using var browser = new WorkspaceBrowserViewModel(fixture.Service);
            var view = new ProjectReviewsView() { DataContext = browser, };
            var list = view.FindControl<ProjectRowList>("ReviewList")!;
            var reviews = Enumerable.Range(1, 100).Select(id => new ObservedReview(CreateReview(id), $"sha{id}")).ToArray();
            list.ItemsSource = reviews;
            var window = new Window() { Content = view, Width = 840, Height = 520, };
            window.Show();
            try
            {
                var scroll = view.FindControl<ScrollViewer>("ReviewsScrollViewer")!;
                Dispatcher.UIThread.RunJobs();
                await Assert.That(list.ReservedCount).IsEqualTo(0);
                var initial = list.GetVisualDescendants().OfType<MarkdownTitle>().ToArray();
                var detached = new HashSet<MarkdownTitle>();
                var removedVisuals = new HashSet<MarkdownTitle>();
                foreach (var label in initial)
                {
                    label.DetachedFromLogicalTree += (_, _) => detached.Add(label);
                    label.DetachedFromVisualTree += (_, _) => removedVisuals.Add(label);
                }

                await Assert.That(initial.Length).IsGreaterThan(0);
                await Assert.That(initial.Length).IsLessThan(reviews.Length);
                scroll.ScrollToEnd();
                Dispatcher.UIThread.RunJobs();
                window.UpdateLayout();
                var last = list.ContainerFromIndex(reviews.Length - 1)!;
                var button = last.GetVisualDescendants().OfType<Button>().Single(item => item.Name == "ReviewTitleButton");
                await Assert.That(button.DataContext).IsSameReferenceAs(reviews[^1]);
                await Assert.That(((MarkdownTitle)button.Content!).Markdown).IsEqualTo(reviews[^1].PullRequest.Title);
                var reused = list.GetRealizedContainers().SelectMany(row => row.GetVisualDescendants().OfType<Button>())
                    .First(item => item.Content is MarkdownTitle label && initial.Contains(label));
                await Assert.That(detached.Contains((MarkdownTitle)reused.Content!)).IsFalse();
                await Assert.That(removedVisuals.Contains((MarkdownTitle)reused.Content!)).IsFalse();
                var panel = (VirtualizingStackPanel)list.ItemsPanelRoot!;
                await Assert.That(panel.GetVisualChildren().Take(panel.Children.Count).SequenceEqual(panel.Children)).IsTrue();
                await Assert.That(panel.GetVisualChildren().Count()).IsLessThanOrEqualTo(panel.Children.Count + 1);
                var current = (ObservedReview)reused.DataContext!;
                await Assert.That(current.PullRequest.Id).IsGreaterThan(initial.Length);
                await Assert.That(((MarkdownTitle)reused.Content!).Markdown).IsEqualTo(current.PullRequest.Title);
                await Assert.That(ToolTip.GetTip(reused)).IsEqualTo(current.PullRequest.Title);
                scroll.ScrollToHome();
                Dispatcher.UIThread.RunJobs();
                window.UpdateLayout();
                await Assert.That(panel.GetVisualChildren().Take(panel.Children.Count).SequenceEqual(panel.Children)).IsTrue();
                var first = list.ContainerFromIndex(0)!;
                var title = first.GetVisualDescendants().OfType<MarkdownTitle>().Single();
                await Assert.That(title.Markdown).IsEqualTo(reviews[0].PullRequest.Title);

                // Simulate a container leaving one pass before the panel needs it again.
                var generator = list.ItemContainerGenerator;
                generator.NeedsContainer(reviews[80], 80, out var key);
                var host = (RowHost)generator.CreateContainer(reviews[80], 80, key);
                generator.PrepareItemContainer(host, reviews[80], 80);
                generator.ClearItemContainer(host);
                Dispatcher.UIThread.RunJobs();
                await Assert.That(list.ReservedCount).IsEqualTo(1);
                await Assert.That(host.Row.Parent).IsSameReferenceAs(list);
                await Assert.That(host.Row.DataContext).IsNull();
                await Assert.That(host.DataContext).IsNull();
                generator.PrepareItemContainer(host, reviews[81], 81);
                await Assert.That(host.Row.DataContext).IsSameReferenceAs(reviews[81]);
                await Assert.That(list.ReservedCount).IsEqualTo(0);
                generator.ClearItemContainer(host);
                Dispatcher.UIThread.RunJobs();

                list.ItemsSource = Array.Empty<ObservedReview>();
                window.UpdateLayout();
                Dispatcher.UIThread.RunJobs();
                await Assert.That(list.GetLogicalDescendants().OfType<MarkdownTitle>().Any()).IsFalse();
                await Assert.That(detached.Count).IsEqualTo(initial.Length);
                await Assert.That(removedVisuals.Count).IsEqualTo(initial.Length);
                await Assert.That(panel.GetVisualChildren().Any()).IsFalse();
                await Assert.That(first.DataContext).IsNull();
            }
            finally
            {
                window.Close();
            }

            return true;
        }, CancellationToken.None).ConfigureAwait(false);
    }

    [Test]
    public async Task RecycledIssueCheckboxFollowsTheSelectedIssueAsync()
    {
        await DesktopHeadlessAppBuilder.DispatchAsync<bool>(async () =>
        {
            using var fixture = new WorkspaceFixture();
            using var browser = new WorkspaceBrowserViewModel(fixture.Service) { IsOpen = true, };
            var issue = fixture.Issues.Single();
            browser.VisibleIssues.AddRange(Enumerable.Range(1, 80).Select(id => new ObservedIssue(issue with
            {
                Id = id,
                Number = id,
                Title = $"Issue {id}",
                Labels = id <= 40 ? [new(id, $"label-{id}", "123456"), new(81, "extra", "223344"),]
                    : [new(id, $"label-{id}", "654321"),],
                Url = new($"https://github.com/owner/repo/issues/{id}"),
            }, $"revision-{id}", true)));
            var view = new WorkspaceBrowserView() { DataContext = browser, };
            var window = new Window() { Content = view, Width = 960, Height = 540, };
            window.Show();
            try
            {
                Dispatcher.UIThread.RunJobs();
                var scroll = view.FindControl<ScrollViewer>("IssuesScrollViewer")!;
                var list = view.FindControl<ItemsControl>("IssueList")!;
                var boxes = list.GetVisualDescendants().OfType<CheckBox>().Where(box => box.Name == "IssueSelectionCheckBox").ToArray();
                var labels = list.GetVisualDescendants().OfType<Button>().Where(button => button.Tag is "label").ToArray();
                await Assert.That(labels.Length).IsEqualTo(2 * boxes.Length);
                foreach (var box in boxes)
                {
                    browser.SetIssueChecked((ObservedIssue)box.DataContext!, true);
                }

                await Assert.That(boxes.Length).IsGreaterThan(0);
                await Assert.That(boxes.All(box => box.IsChecked == true)).IsTrue();
                scroll.ScrollToEnd();
                Dispatcher.UIThread.RunJobs();
                window.UpdateLayout();
                var recycled = list.GetRealizedContainers().SelectMany(row => row.GetVisualDescendants().OfType<CheckBox>())
                    .First(box => boxes.Contains(box));
                await Assert.That(recycled.IsChecked).IsFalse();
                var rebound = list.GetRealizedContainers().First(row => row.GetVisualDescendants().Contains(recycled));
                var badge = rebound.GetVisualDescendants().OfType<Button>().Single(button => button.Tag is "label");
                var number = ((ObservedIssue)recycled.DataContext!).Issue.Number;
                await Assert.That(labels.Contains(badge)).IsTrue();
                await Assert.That(badge.CommandParameter).IsEqualTo($"label-{number}");
                await Assert.That(badge.GetVisualDescendants().OfType<TextBlock>().Single().Text).IsEqualTo($"label-{number}");
                scroll.ScrollToHome();
                Dispatcher.UIThread.RunJobs();
                window.UpdateLayout();
                var first = list.ContainerFromIndex(0)!.GetVisualDescendants().OfType<CheckBox>()
                    .Single(box => box.Name == "IssueSelectionCheckBox");
                await Assert.That(first.IsChecked).IsTrue();
                var restored = list.ContainerFromIndex(0)!.GetVisualDescendants().OfType<Button>()
                    .Where(button => button.Tag is "label").Select(button => button.CommandParameter).ToArray();
                await Assert.That(restored is ["label-1", "extra"]).IsTrue();
                await Assert.That(browser.PreparationSelection.Count).IsEqualTo(boxes.Length);

                var original = list.ContainerFromIndex(0)!.GetVisualDescendants().OfType<Button>()
                    .First(button => button.Tag is "label");
                var metadata = (RowMetadata)original.Parent!;
                metadata.Values = [];
                await Assert.That(original.DataContext).IsNull();
                await Assert.That(metadata.ItemCount).IsEqualTo(0);
                metadata.Values = [new NativeLabel(82, "changed", "123456"),];
                window.UpdateLayout();
                await Assert.That(metadata.GetVisualDescendants().Contains(original)).IsTrue();
                original.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                await Assert.That(browser.Search).IsEqualTo("assignee:@me label:changed ");
            }
            finally
            {
                window.Close();
            }

            return true;
        }, CancellationToken.None).ConfigureAwait(false);
    }

    [Test]
    public async Task ReopenedSummaryNavigatesFromBothHeaderAndStatusAsync()
    {
        var store = new FileTaskRepository();
        var previews = new TaskPreviewStore(store);
        using var fixture = new WorkspaceFixture(taskPreviews: previews);
        var project = await fixture.RegisterAsync().ConfigureAwait(false);
        var state = fixture.Service.State.Projects.Single().Registration.ProjectStateId;
        var task = WorkspaceFixture.CreatePreviewTask(1, "Test summary");
        await store.UpdatePreviewAsync(state, project, fixture.Checkout, view => (view with { Tasks = [task,], }, true),
            CancellationToken.None).ConfigureAwait(false);
        await fixture.Service.CloseAsync(CancellationToken.None).ConfigureAwait(false);
        await DesktopHeadlessAppBuilder.DispatchAsync<bool>(async () =>
        {
            using var appearance = new AppearanceFixture().CreateService();
            using var runtime = new RuntimeFixture().CreateService();
            using var model = new WorkspaceViewModel(new DesktopChatFixture(), runtime, fixture.Service, appearance);
            var window = new MainWindow() { DataContext = model, };
            window.Show();
            try
            {
                var browser = model.Browser;
                await WaitUntilAsync(() => browser.TaskSummary.HasActive).ConfigureAwait(true);
                var button = window.StatusBar.FindControl<Button>("TaskStatusSummaryButton")!;
                var popup = (Flyout)button.Flyout!;
                popup.ShowAt(button);
                Dispatcher.UIThread.RunJobs();
                var content = (Control)popup.Content!;
                var status = browser.TaskSummary.Active.Single(item => item.HasCount).Status;
                var active = content.GetVisualDescendants().OfType<Button>()
                    .Single(row => Equals(row.CommandParameter, status));
                await Assert.That(active.IsEffectivelyEnabled).IsTrue();
                active.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                await Assert.That(popup.IsOpen).IsFalse();
                await Assert.That(browser.SelectedProjectTab).IsEqualTo(ProjectTabIndex.TASKS);
                await Assert.That(browser.TaskFilter.Status).IsEqualTo(status);

                popup.ShowAt(button);
                Dispatcher.UIThread.RunJobs();
                await Assert.That(popup.Content).IsSameReferenceAs(content);
                var header = content.GetVisualDescendants().OfType<Button>()
                    .Single(item => item.Name == "InteractiveHeader" && item.IsEffectivelyEnabled);
                header.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                await Assert.That(popup.IsOpen).IsFalse();
                await Assert.That(browser.TaskFilter.Status).IsNull();
                await Assert.That(browser.TaskFilter.Archive).IsEqualTo(ArchiveFilter.Active);
            }
            finally
            {
                await DesktopHeadlessAppBuilder.CloseMainWindowAsync(window).ConfigureAwait(true);
            }

            return true;
        }, CancellationToken.None).ConfigureAwait(false);
    }

    [Test]
    public async Task OpenProjectKeepsSelectedTaskAndReviewDuringSlowRefreshAsync()
    {
        var store = new FileTaskRepository();
        var previews = new TaskPreviewStore(store);
        using var fixture = new WorkspaceFixture(taskPreviews: previews);
        fixture.PullRequests = [CreateReview(1),];
        var project = await fixture.RegisterAsync().ConfigureAwait(false);
        var runtimeFixture = new RuntimeFixture();
        using var runtime = runtimeFixture.CreateService();
        var admitted = new TaskPreparationService(fixture.Service, store, runtimeFixture.CreateWorkflow(runtime), TimeProvider.System);
        var samples = new SampleTaskService(fixture.Service, admitted, previews, TimeProvider.System);
        var source = fixture.Service.State.Projects.Single().Issues.Issues.Single().Reference;
        await samples.PrepareGroupedAsync(project, [source,], false, CancellationToken.None).ConfigureAwait(false);

        await DesktopHeadlessAppBuilder.DispatchAsync<bool>(async () =>
        {
            using var browser = new WorkspaceBrowserViewModel(fixture.Service, tasks: samples);
            using var cancellation = new CancellationTokenSource();
            var monitor = browser.MonitorAsync(cancellation.Token);
            try
            {
                browser.SelectEntryCommand.Execute(browser.Groups.Single().AllProjects.Single());
                await browser.WaitForPendingRefreshWorkAsync().ConfigureAwait(true);
                await WaitUntilAsync(() => browser.VisibleProjectTasks.Count > 0 && browser.VisibleObservedReviews.Count == 1)
                    .ConfigureAwait(true);
                var task = browser.VisibleProjectTasks[0];
                var review = browser.VisibleObservedReviews[0];
                browser.SelectedTask = task;
                browser.SelectedObservedReview = review;
                fixture.IssueStarted = new(TaskCreationOptions.RunContinuationsAsynchronously);
                fixture.IssueGate = new(TaskCreationOptions.RunContinuationsAsynchronously);
                var refresh = fixture.Service.RefreshAsync(project, cancellation.Token);
                await fixture.IssueStarted.Task.WaitAsync(TimeSpan.FromSeconds(30)).ConfigureAwait(true);
                await Assert.That(browser.VisibleProjectTasks[0]).IsSameReferenceAs(task);
                await Assert.That(browser.VisibleObservedReviews[0]).IsSameReferenceAs(review);
                fixture.IssueGate.SetResult();
                await refresh.ConfigureAwait(true);
                await browser.RefreshTaskDataAsync().ConfigureAwait(true);
                Dispatcher.UIThread.RunJobs();
                await Assert.That(browser.SelectedTask).IsSameReferenceAs(task);
                await Assert.That(browser.SelectedObservedReview).IsSameReferenceAs(review);
            }
            finally
            {
                fixture.IssueGate?.TrySetResult();
                await cancellation.CancelAsync().ConfigureAwait(true);
                await monitor.ConfigureAwait(true);
            }

            return true;
        }, CancellationToken.None).ConfigureAwait(false);
    }

    [Test]
    public async Task DiskRefreshKeepsLiveReviewsOnlyWhileTheConnectionIsValidAsync()
    {
        var store = new FileTaskRepository();
        using var fixture = new WorkspaceFixture(taskPreviews: new(store));
        fixture.PullRequests = [CreateReview(1),];
        var project = await fixture.RegisterAsync().ConfigureAwait(false);
        var service = fixture.Service;
        var root = service.State.Root!;
        var snapshot = await service.ReadCatalogPreviewAsync(root, CancellationToken.None).ConfigureAwait(false);
        var stateId = snapshot.Projects.Single().Project.Registration.ProjectStateId;
        await service.CloseAsync(CancellationToken.None).ConfigureAwait(false);
        await service.LoadConnectionsAsync(CancellationToken.None).ConfigureAwait(false);
        var task = WorkspaceFixture.CreatePreviewTask(1, "Local edit");
        await store.UpdatePreviewAsync(stateId, project, fixture.Checkout, view => (view with { Tasks = [task,], }, true),
            CancellationToken.None).ConfigureAwait(false);

        var refreshed = await service.ReadCatalogContentAsync(root, snapshot, CancellationToken.None).ConfigureAwait(false);
        await Assert.That(refreshed.Projects.Single().Tasks.Single().Current.Title).IsEqualTo("Local edit");
        await Assert.That(refreshed.Projects.Single().Project.Reviews?.Reviews.Single().PullRequest.Number).IsEqualTo(1);

        var otherGeneration = snapshot with
        {
            Projects = [snapshot.Projects.Single() with { CredentialGeneration = Guid.NewGuid(), },],
        };
        var replaced = await service.ReadCatalogContentAsync(root, otherGeneration, CancellationToken.None).ConfigureAwait(false);
        await Assert.That(replaced.Projects.Single().Project.Reviews).IsNull();

        var registration = snapshot.Projects.Single().Project.Registration;
        await RepositoryLocalProjectStore.WriteAsync(fixture.Checkout, registration with { ConnectionId = Guid.NewGuid(), },
            CancellationToken.None).ConfigureAwait(false);
        var rebound = await service.ReadCatalogContentAsync(root, refreshed, CancellationToken.None).ConfigureAwait(false);
        await Assert.That(rebound.Projects.Single().Project.Reviews).IsNull();
        await RepositoryLocalProjectStore.WriteAsync(fixture.Checkout, registration, CancellationToken.None).ConfigureAwait(false);

        fixture.EndCredentialSessions();
        var revoked = await service.ReadCatalogContentAsync(root, refreshed, CancellationToken.None).ConfigureAwait(false);
        await Assert.That(revoked.Projects.Single().Project.Reviews).IsNull();
        await Assert.That(revoked.Projects.Single().Project.Issues.State).IsEqualTo(IssueSyncState.Disconnected);
    }

    [Test]
    [Arguments(-1, 1)]
    [Arguments(1, 0)]
    public async Task DiskRefreshUsesTheLatestCompletedReviewListAsync(int cacheOffsetSeconds, int expectedCount)
    {
        using var fixture = new WorkspaceFixture() { PullRequests = [CreateReview(1),], };
        await fixture.RegisterAsync().ConfigureAwait(false);
        var root = fixture.Service.State.Root!;
        var snapshot = await fixture.Service.ReadCatalogPreviewAsync(root, CancellationToken.None).ConfigureAwait(false);
        var preview = snapshot.Projects.Single();
        var project = preview.Project;
        var generation = preview.CredentialGeneration!.Value;
        var finished = project.Reviews!.FinishedAt!.Value.AddSeconds(cacheOffsetSeconds);
        await fixture.Service.CloseAsync(CancellationToken.None).ConfigureAwait(false);

        using var cache = new WorkspaceCacheStore(Path.Combine(root, "cache"));
        var cached = new CachedProjectObservation(project.Registration.Identity, null, project.Issues, null, generation)
        { Reviews = new(IssueSyncState.Fresh, [], finished, finished, null, null), };
        await cache.WriteAsync(fixture.Checkout, project.Registration, generation, cached, CancellationToken.None)
            .ConfigureAwait(false);
        using var service = new WorkspaceService(fixture.Store, fixture, [fixture,], fixture, fixture,
            NullLogger<WorkspaceService>.Instance, fixture.CatalogStore, cache);
        var refreshed = await service.ReadCatalogContentAsync(root, snapshot, CancellationToken.None).ConfigureAwait(false);
        var reviews = refreshed.Projects.Single().Project.Reviews;
        await Assert.That(reviews?.Reviews.Count).IsEqualTo(expectedCount);
        await Assert.That(reviews?.State).IsEqualTo(IssueSyncState.Stale);
    }

    private static NativePullRequest CreateReview(int id)
    {
        return new(id, id, $"Review {id}", "Body", new($"https://github.com/owner/repo/pull/{id}"), "open",
            "feature", "development", $"sha{id}", false, [new(7, "owner"),], [], [], null, DateTimeOffset.UtcNow);
    }

    private static async Task WaitUntilAsync(Func<bool> condition)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        while (!condition())
        {
            await Task.Delay(20, timeout.Token).ConfigureAwait(true);
        }
    }
}