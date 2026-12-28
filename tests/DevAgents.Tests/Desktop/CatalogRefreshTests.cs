// -----------------------------------------------------------------------
// <copyright file="CatalogRefreshTests.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using Avalonia.Controls;
using Avalonia.Threading;
using Avalonia.VisualTree;

using DevAgents.Application.Contracts.Dtos;
using DevAgents.Desktop.Models;
using DevAgents.Desktop.ViewModels;
using DevAgents.Desktop.Views;
using DevAgents.Infrastructure.Tasks;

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
        fixture.PullRequests = Enumerable.Range(1, count).Select(id => new NativePullRequest(
            id, id, $"Review {id}", "Body", new($"https://github.com/owner/repo/pull/{id}"), "open",
            "feature", "development", $"sha{id}", false, [new(7, "owner"),], [], [], null, DateTimeOffset.UtcNow)).ToArray();
        var project = await fixture.RegisterAsync().ConfigureAwait(false);
        var stateId = fixture.Service.State.Projects.Single().Registration.ProjectStateId;
        var tasks = Enumerable.Range(1, count).Select(id => new TaskOverview(
            new(-id, [new(1, "development", $"Task {id}", "Deliver", "Context", [], [], [], "main", "commit", [], [], "Delivery"),]),
            PreparedTaskStatus.Ready, null, IsSample: true)).ToArray();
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
                var isTasks = tab == ProjectTabIndex.TASKS;
                var scroll = view.GetVisualDescendants().OfType<ScrollViewer>()
                    .Single(item => item.Name == (isTasks ? "AggregateTasksScrollViewer" : "ReviewsScrollViewer"));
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
                await fixture.IssueStarted.Task.WaitAsync(TimeSpan.FromSeconds(10)).ConfigureAwait(true);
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

    private static async Task WaitUntilAsync(Func<bool> condition)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        while (!condition())
        {
            await Task.Delay(20, timeout.Token).ConfigureAwait(true);
        }
    }
}