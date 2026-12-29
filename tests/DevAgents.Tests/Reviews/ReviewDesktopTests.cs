// -----------------------------------------------------------------------
// <copyright file="ReviewDesktopTests.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using Avalonia.Controls;
using Avalonia.Threading;
using Avalonia.VisualTree;

using DevAgents.Application.Contracts.Dtos;
using DevAgents.Desktop.Services;
using DevAgents.Desktop.ViewModels;
using DevAgents.Desktop.Views;

namespace DevAgents.Tests;

internal sealed class ReviewDesktopTests
{
    [Test]
    public async Task RefreshRetainsEquivalentReviewRowsAcrossReorderingAndRevisionChangesAsync()
    {
        var first = new ManagedReview(1, 201, 11, new("https://github.com/owner/repo/pull/11"), ["a",]);
        var second = new ManagedReview(2, 202, 12, new("https://github.com/owner/repo/pull/12"), ["b",]);
        ManagedReview[] previous = [first, second,];
        var refreshed = first with { CandidateRevisions = ["a",], };
        var unchanged = ProjectRows.Retain(previous, [refreshed, second,], item => item.Id, ProjectRows.SameReview);
        await Assert.That(unchanged).IsSameReferenceAs(previous);

        var revised = second with { CandidateRevisions = ["b", "c",], };
        var updated = ProjectRows.Retain(previous, [refreshed, revised,], item => item.Id, ProjectRows.SameReview);
        await Assert.That(updated[0]).IsSameReferenceAs(first);
        await Assert.That(updated[1]).IsSameReferenceAs(revised);
        await Assert.That(previous[1]).IsSameReferenceAs(second);

        var expanded = ProjectRows.Retain(updated, [refreshed, second, revised with { Id = 3, },], item => item.Id, ProjectRows.SameReview);
        await Assert.That(expanded[0]).IsSameReferenceAs(first);
        await Assert.That(expanded[1]).IsSameReferenceAs(second);
        await Assert.That(expanded[2].Id).IsEqualTo(3);

        var reordered = ProjectRows.Retain(previous, [revised, refreshed,], item => item.Id, ProjectRows.SameReview);
        await Assert.That(reordered[0]).IsSameReferenceAs(revised);
        await Assert.That(reordered[1]).IsSameReferenceAs(first);
        await Assert.That(ProjectRows.Same(previous, reordered, ProjectRows.SameReview)).IsFalse();
    }

    [Test]
    public async Task ReviewsTabDefaultsToReviewerAtMeAndOpensReviewDetailWithBackForwardAsync()
    {
        using var fixture = new WorkspaceFixture();
        var mine = new NativePullRequest(
            201, 11, "My review PR", "PR body markdown", new("https://github.com/owner/repo/pull/11"), "open",
            "feat/mine", "development", "sha11", false,
            [new(7, "owner"),], [], [new(3, "enhancement", "a2eeef"),], null, DateTimeOffset.UtcNow, new(8, "author1"));
        var others = mine with
        {
            Id = 202,
            Number = 12,
            Title = "Other review PR",
            Url = new("https://github.com/owner/repo/pull/12"),
            Reviewers = [new(9, "someone-else"),],
        };
        fixture.PullRequests = [mine, others,];
        await fixture.RegisterAsync().ConfigureAwait(false);

        await DesktopHeadlessAppBuilder.DispatchAsync<bool>(async () =>
        {
            var browser = new WorkspaceBrowserViewModel(fixture.Service);
            using var cancellation = new CancellationTokenSource();
            var monitor = browser.MonitorAsync(cancellation.Token);
            var view = new WorkspaceBrowserView() { DataContext = browser, };
            var window = new Window() { Content = view, Width = 960, Height = 540, };
            window.Show();
            try
            {
                browser.ShowApplicationHomeCommand.Execute(null);
                browser.SelectedProjectTab = DevAgents.Desktop.Models.ProjectTabIndex.REVIEWS;
                Dispatcher.UIThread.RunJobs();
                window.UpdateLayout();

                await Assert.That(browser.ReviewSearch).IsEqualTo(ReviewQuery.DEFAULT_QUERY);
                await Assert.That(browser.VisibleObservedReviews.Single().PullRequest.Number).IsEqualTo(11);

                var editor = view.GetVisualDescendants().OfType<ReviewQueryEditor>().Single();
                var chip = editor.GetVisualDescendants().OfType<Button>()
                    .Single(button => button.IsVisible && button.Classes.Contains("queryChip"));
                await Assert.That(((QueryChip)chip.DataContext!).Token.Value).IsEqualTo("@me");

                chip.Command!.Execute(chip.CommandParameter);
                await Assert.That(browser.ReviewQueryChips).IsEmpty();
                Dispatcher.UIThread.RunJobs();
                window.UpdateLayout();
                await Assert.That(browser.VisibleObservedReviews.Count).IsEqualTo(2);

                var branchButton = view.GetVisualDescendants().OfType<Button>()
                    .First(button => button.Name == "ReviewRowBranchButton");
                var branchTexts = branchButton.GetVisualDescendants().OfType<TextBlock>()
                    .Select(text => text.Text)
                    .OfType<string>()
                    .Where(text => !string.IsNullOrEmpty(text))
                    .ToArray();
                await Assert.That(branchTexts).IsEquivalentTo(["development",]);

                branchButton.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
                Dispatcher.UIThread.RunJobs();
                await Assert.That(browser.ReviewSearch).Contains("base:development");

                await browser.OpenScopeReviewAsync(browser.VisibleObservedReviews.First(item => item.PullRequest.Number == 11))
                    .ConfigureAwait(true);
                Dispatcher.UIThread.RunJobs();
                window.UpdateLayout();
                await Assert.That(browser.IsReviewDetailOpen).IsTrue();
                await Assert.That(browser.ShowProjectOverview).IsFalse();
                await Assert.That(browser.ReviewDetailReference).IsEqualTo("PR #11");
                await Assert.That(browser.CanNavigateBack).IsTrue();
                await Assert.That(browser.ReviewDetailSourceBranchUrl)
                    .IsEqualTo(new Uri("https://github.com/owner/repo/tree/feat/mine"));
                await Assert.That(browser.ReviewDetailTargetBranchUrl)
                    .IsEqualTo(new Uri("https://github.com/owner/repo/tree/development"));

                var detailView = view.GetVisualDescendants().OfType<ReviewDetailView>().Single();
                var detailSourceBranch = detailView.FindControl<Button>("ReviewDetailSourceBranchButton")!;
                var detailTargetBranch = detailView.FindControl<Button>("ReviewDetailTargetBranchButton")!;
                await Assert.That(detailSourceBranch.IsVisible).IsTrue();
                await Assert.That(detailSourceBranch.IsEnabled).IsTrue();
                await Assert.That(detailTargetBranch.IsVisible).IsTrue();
                await Assert.That(detailTargetBranch.IsEnabled).IsTrue();

                await browser.NavigateBackCommand.ExecuteAsync(null).ConfigureAwait(true);
                Dispatcher.UIThread.RunJobs();
                await Assert.That(browser.IsReviewDetailOpen).IsFalse();
                await Assert.That(browser.ShowProjectOverview).IsTrue();
                await Assert.That(browser.CanNavigateForward).IsTrue();

                await browser.NavigateForwardCommand.ExecuteAsync(null).ConfigureAwait(true);
                Dispatcher.UIThread.RunJobs();
                await Assert.That(browser.IsReviewDetailOpen).IsTrue();
                return true;
            }
            finally
            {
                await cancellation.CancelAsync().ConfigureAwait(true);
                await monitor.ConfigureAwait(true);
                window.Close();
            }
        }, CancellationToken.None).ConfigureAwait(false);
    }

    [Test]
    public async Task ReviewDetailUpdatesHeaderBreadcrumbsAndNavigatesBackToReviewsListAsync()
    {
        using var fixture = new WorkspaceFixture();
        var review = new NativePullRequest(
            201, 11, "My review PR", "PR body markdown", new("https://github.com/owner/repo/pull/11"), "open",
            "feat/mine", "development", "sha11", false,
            [new(7, "owner"),], [], [], null, DateTimeOffset.UtcNow, new(8, "author1"));
        fixture.PullRequests = [review,];
        await fixture.RegisterAsync().ConfigureAwait(false);

        await DesktopHeadlessAppBuilder.DispatchAsync<bool>(async () =>
        {
            using var runtime = new RuntimeFixture().CreateService();
            using var appearance = new AppearanceFixture().CreateService();
            var model = new WorkspaceViewModel(new DesktopChatFixture(), runtime, fixture.Service, appearance);
            var window = new MainWindow() { DataContext = model, };
            var closed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            window.Closed += (_, _) => closed.TrySetResult();
            window.Show();
            try
            {
                await model.Browser.OpenFolderAsync(fixture.Root).ConfigureAwait(true);
                model.Browser.SelectProjectCommand.Execute(fixture.Service.State.Projects.Single());
                model.Browser.SelectedProjectTab = DevAgents.Desktop.Models.ProjectTabIndex.REVIEWS;
                Dispatcher.UIThread.RunJobs();
                window.UpdateLayout();

                await Assert.That(model.HeaderBreadcrumbs[^1].Label).IsEqualTo(DevAgents.Desktop.Localization.Nav.Reviews);
                await Assert.That(model.HeaderBreadcrumbs[^1].IsLink).IsFalse();

                var observed = model.Browser.VisibleObservedReviews.Single();
                await model.Browser.OpenScopeReviewAsync(observed).ConfigureAwait(true);
                Dispatcher.UIThread.RunJobs();
                window.UpdateLayout();

                await Assert.That(model.Browser.IsReviewDetailOpen).IsTrue();
                await Assert.That(model.HeaderBreadcrumbs[^1].Label).IsEqualTo("PR #11");
                await Assert.That(model.HeaderBreadcrumbs[^1].IsLink).IsFalse();
                await Assert.That(model.HeaderBreadcrumbs[^1].HasIcon).IsTrue();
                await Assert.That(model.HeaderBreadcrumbs[^2].Label).IsEqualTo(DevAgents.Desktop.Localization.Nav.Reviews);
                await Assert.That(model.HeaderBreadcrumbs[^2].IsLink).IsTrue();

                var siblings = await model.HeaderBreadcrumbs[^1].Siblings!.Invoke().ConfigureAwait(true);
                await Assert.That(siblings.Select(item => item.Label)).Contains("#11 My review PR");

                model.HeaderBreadcrumbs[^2].Navigate!.Execute(null);
                Dispatcher.UIThread.RunJobs();
                window.UpdateLayout();

                await Assert.That(model.Browser.IsReviewDetailOpen).IsFalse();
                await Assert.That(model.HeaderBreadcrumbs[^1].Label).IsEqualTo(DevAgents.Desktop.Localization.Nav.Reviews);
                await Assert.That(model.HeaderBreadcrumbs[^1].IsLink).IsFalse();
                return true;
            }
            finally
            {
                model.Dispose();
                window.Close();
                await closed.Task.ConfigureAwait(true);
            }
        }, CancellationToken.None).ConfigureAwait(false);
    }
}