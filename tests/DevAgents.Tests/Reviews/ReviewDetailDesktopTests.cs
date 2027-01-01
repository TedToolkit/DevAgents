// -----------------------------------------------------------------------
// <copyright file="ReviewDetailDesktopTests.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using Avalonia.Controls;
using Avalonia.Threading;
using Avalonia.VisualTree;

using DevAgents.Application.Contracts.Dtos;
using DevAgents.Application.Contracts.Services;
using DevAgents.Desktop.Controls;
using DevAgents.Desktop.ViewModels;
using DevAgents.Desktop.Views;

namespace DevAgents.Tests;

internal sealed class ReviewDetailDesktopTests
{
    [Test]
    public async Task ReviewDetailTabsShowDiffTreeInlineAnnotationsJumpToDiffStaleWarningAndReReviewAsync()
    {
        using var fixture = new WorkspaceFixture();
        var pr = new NativePullRequest(
            401, 21, "PR with diff and AI review", "Detailed **markdown** body",
            new("https://github.com/owner/repo/pull/21"), "open",
            "feat/review-ui", "development", "sha-new", false,
            [new(7, "owner"),], [], [], null, DateTimeOffset.UtcNow, new(8, "author1"));
        fixture.PullRequests = [pr,];
        await fixture.RegisterAsync().ConfigureAwait(false);
        var registered = fixture.Service.State.Projects.Single().Registration;
        var projectId = registered.Identity;

        var stubService = new StubReviewWorkflowService(registered.ProjectStateId, projectId, pr);

        await DesktopHeadlessAppBuilder.DispatchAsync<bool>(async () =>
        {
            var browser = new WorkspaceBrowserViewModel(fixture.Service, reviewWorkflow: stubService);
            var notifiedSummary = browser.ReviewSummary;
            browser.PropertyChanged += (_, args) =>
            {
                if (args.PropertyName != nameof(browser.ReviewSummary))
                {
                    return;
                }

                notifiedSummary = browser.ReviewSummary;
            };
            using var cancellation = new CancellationTokenSource();
            var monitor = browser.MonitorAsync(cancellation.Token);
            var view = new WorkspaceBrowserView() { DataContext = browser, };
            var window = new Window() { Content = view, Width = 1280, Height = 800, };
            window.Show();
            try
            {
                browser.ShowApplicationHomeCommand.Execute(null);
                browser.SelectedProjectTab = DevAgents.Desktop.Models.ProjectTabIndex.REVIEWS;
                Dispatcher.UIThread.RunJobs();
                window.UpdateLayout();

                // Reviews list row mirrors Tasks list: status icon, inline ReviewActionButton, filter & flow buttons
                var queryEditor = view.GetVisualDescendants().OfType<ReviewQueryEditor>().Single();
                await Assert.That(queryEditor.FindControl<Button>("ReviewStatusFilterButton")).IsNotNull();
                await Assert.That(queryEditor.FindControl<Button>("ReviewStatusFlowButton")).IsNotNull();

                var reviewsView = view.GetVisualDescendants().OfType<ProjectReviewsView>().Single();
                var rowAction = reviewsView.GetVisualDescendants().OfType<ReviewActionButton>().Single();
                var rowPrimaryButton = rowAction.GetVisualDescendants().OfType<Button>()
                    .Single(button => button.Name == "PrimaryReviewActionButton");
                await Assert.That(rowPrimaryButton.IsEnabled).IsTrue();

                // Filtering by status & archive works cleanly and ShowAll restores the row
                browser.OpenArchivedReviewsCommand.Execute(null);
                Dispatcher.UIThread.RunJobs();
                await Assert.That(browser.VisibleObservedReviews.Count).IsEqualTo(0);

                browser.OpenReviewsByStatusCommand.Execute(ReviewExecutionStatus.ReadyForTriage);
                Dispatcher.UIThread.RunJobs();
                await Assert.That(browser.VisibleObservedReviews.Count).IsEqualTo(1);

                browser.ReviewSearch = "author:someone ";
                Dispatcher.UIThread.RunJobs();
                await Assert.That(browser.ReviewQueryChips.Count).IsEqualTo(1);
                var statusChip = queryEditor.GetVisualDescendants().OfType<Button>()
                    .Single(button => button.Command == browser.ReviewFilter.ClearStatusCommand);
                await Assert.That(statusChip.IsVisible).IsTrue();
                statusChip.Command!.Execute(null);
                await Assert.That(browser.ReviewFilter.HasStatus).IsFalse();
                await Assert.That(browser.ReviewQueryChips.Count).IsEqualTo(1);
                browser.ReviewSearch = "";
                browser.ReviewFilter.SelectArchiveCommand.Execute(DevAgents.Desktop.Models.ArchiveFilter.All);
                Dispatcher.UIThread.RunJobs();
                await Assert.That(browser.VisibleObservedReviews.Count).IsEqualTo(1);

                var overviewStates = new List<bool>();
                var reviewDetailStates = new List<bool>();
                browser.PropertyChanged += (_, args) =>
                {
                    if (args.PropertyName == nameof(WorkspaceBrowserViewModel.ShowProjectOverview))
                    {
                        overviewStates.Add(browser.ShowProjectOverview);
                    }
                    else if (args.PropertyName == nameof(WorkspaceBrowserViewModel.IsReviewDetailOpen))
                    {
                        reviewDetailStates.Add(browser.IsReviewDetailOpen);
                    }
                };

                var openTask = browser.OpenScopeReviewAsync(browser.VisibleObservedReviews.Single());
                await Assert.That(browser.IsReviewDetailOpen).IsTrue();
                await Assert.That(browser.ShowProjectOverview).IsFalse();
                await openTask.ConfigureAwait(true);

                await Assert.That(reviewDetailStates).DoesNotContain(false);
                await Assert.That(overviewStates).DoesNotContain(true);
                await Assert.That(browser.ReviewDetail.HasWorkflowError).IsFalse();
                await Assert.That(browser.ReviewDetail.ShowEmptyFindingsState).IsFalse();
                await Task.Delay(50).ConfigureAwait(true);
                Dispatcher.UIThread.RunJobs();
                window.UpdateLayout();

                var detailView = view.GetVisualDescendants().OfType<ReviewDetailView>().Single();
                var reviewMarkdown = detailView.FindControl<MarkdownDocumentView>("ReviewBodyMarkdown");
                await Assert.That(reviewMarkdown).IsNotNull();
                await Assert.That((reviewMarkdown!.Parent as Border)?.Classes.Contains("panel") ?? false).IsFalse();

                // Markdown links must render with opaque foreground in both Light and Dark themes
                var app = Avalonia.Application.Current!;
                foreach (var variant in new[] { Avalonia.Styling.ThemeVariant.Light, Avalonia.Styling.ThemeVariant.Dark, })
                {
                    await Assert.That(app.TryGetResource("SystemAccentColorDark2", variant, out var dark2)
                        && dark2 is Avalonia.Media.Color { A: 255, }).IsTrue();
                    await Assert.That(app.TryGetResource("SystemAccentColorLight2", variant, out var light2)
                        && light2 is Avalonia.Media.Color { A: 255, }).IsTrue();
                }

                var linkProbe = new MarkdownDocumentView()
                {
                    Markdown = "See ([d9aef4c](https://example.com/commit/d9aef4c))",
                    IsVirtualizationEnabled = false,
                };
                var probeWindow = new Window() { Content = linkProbe, Width = 600, Height = 200, };
                probeWindow.Show();
                try
                {
                    await Task.Delay(80).ConfigureAwait(true);
                    Dispatcher.UIThread.RunJobs();
                    probeWindow.UpdateLayout();
                    var linkBrush = linkProbe.GetVisualDescendants()
                        .OfType<TextBlock>()
                        .SelectMany(tb => FlattenInlines(tb.Inlines))
                        .FirstOrDefault(inline => inline.Text?.Contains("d9aef4c", StringComparison.Ordinal) == true)
                        ?.Foreground as Avalonia.Media.ISolidColorBrush
                        ?? linkProbe.GetVisualDescendants()
                            .OfType<TextBlock>()
                            .FirstOrDefault(tb => tb.Text?.Contains("d9aef4c", StringComparison.Ordinal) == true)
                            ?.Foreground as Avalonia.Media.ISolidColorBrush;
                    await Assert.That(linkBrush).IsNotNull();
                    await Assert.That(linkBrush!.Color.A).IsEqualTo((byte)255);
                }
                finally
                {
                    probeWindow.Close();
                }

                var tabs = detailView.FindControl<TabControl>("ReviewDetailTabs")!;
                await Assert.That(tabs.ItemCount).IsEqualTo(3);

                // New commits since r1 banner is visible because initial state r1 has sha-old while PR has sha-new
                await Assert.That(browser.ReviewDetail.HasNewCommitsSinceLatestRound).IsTrue();

                // Switch to Changes tab -> lazy loads snapshot & builds file tree + inline annotations
                browser.ReviewDetail.SelectedTabIndex = 1;
                await Task.Delay(60).ConfigureAwait(true);
                Dispatcher.UIThread.RunJobs();
                window.UpdateLayout();

                var diffViewer = detailView.FindControl<CodeDiffViewer>("ReviewDiffViewer")!;
                await Assert.That(diffViewer.ShowFileTree).IsTrue();
                await Assert.That(diffViewer.FindControl<StackPanel>("LoadingDiffIndicator")).IsNotNull();
                await Assert.That(diffViewer.FindControl<StackPanel>("UnavailableReasonIndicator")).IsNotNull();
                await Assert.That(diffViewer.IsWordWrapEnabled).IsFalse();
                await Assert.That(diffViewer.CodeLineTextWrapping).IsEqualTo(Avalonia.Media.TextWrapping.NoWrap);
                await Assert.That(diffViewer.DiffHorizontalScrollBarVisibility)
                    .IsEqualTo(Avalonia.Controls.Primitives.ScrollBarVisibility.Auto);

                diffViewer.IsWordWrapEnabled = true;
                await Assert.That(diffViewer.CodeLineTextWrapping).IsEqualTo(Avalonia.Media.TextWrapping.Wrap);
                await Assert.That(diffViewer.DiffHorizontalScrollBarVisibility)
                    .IsEqualTo(Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled);

                var statusButton = detailView.FindControl<Button>("ReviewDetailStatusButton");
                await Assert.That(statusButton).IsNotNull();
                await Assert.That(detailView.GetVisualDescendants().OfType<ReviewActionButton>().Any()).IsTrue();
                await Assert.That(notifiedSummary).IsSameReferenceAs(browser.ReviewSummary);
                await Assert.That(browser.ReviewSummary.ActiveTotal).IsEqualTo(1);
                await Assert.That(browser.ReviewSummary.HasHighlights).IsTrue();
                await Assert.That(browser.ReviewSummary.HasArchived).IsFalse();
                await Assert.That(browser.ReviewSummary.Active.Sum(choice => choice.Count)).IsEqualTo(1);
                await Assert.That(browser.ReviewSummary.Highlights.Single().Count).IsEqualTo(1);
                await Assert.That(browser.ReviewDetail.DiffFiles.Count).IsEqualTo(1);
                await Assert.That(browser.ReviewDetail.SelectedDiffFile).IsEqualTo(browser.ReviewDetail.DiffFiles[0]);
                await Assert.That(browser.ReviewDetail.DiffFiles[0].FindingCount).IsEqualTo(1);
                await Assert.That(browser.ReviewDetail.DiffFiles[0].OpenThreadCount).IsEqualTo(1);
                var sampleLeaf = DevAgents.Desktop.Services.CodeDiffFileTreeBuilder.FindFileNode(
                    browser.ReviewDetail.FileTreeItems, "src/Sample.cs");
                await Assert.That(sampleLeaf).IsNotNull();
                await Assert.That(sampleLeaf!.InsertionsText).IsEqualTo("+1");
                await Assert.That(sampleLeaf.FindingCount).IsEqualTo(1);
                await Assert.That(sampleLeaf.OpenThreadCount).IsEqualTo(1);
                var initialLine = browser.ReviewDetail.DiffFiles.Single().Lines.Single(line => line.NewLineNumber == 2);
                await Assert.That(initialLine.Annotations!.Select(annotation => annotation.Id)).IsEquivalentTo(["f-1", "th-1",]);
                sampleLeaf.ToggleViewedCommand.Execute(null);
                await Assert.That(browser.ReviewDetail.DiffFiles[0].IsViewed).IsTrue();
                await Assert.That(browser.ReviewDetail.ViewedProgressText).Contains("1 / 1");

                // Switch to Review tab and test Jump-to-Diff
                browser.ReviewDetail.SelectedTabIndex = 2;
                Dispatcher.UIThread.RunJobs();
                window.UpdateLayout();

                await Assert.That(browser.ReviewDetail.TriageFindings.Count).IsEqualTo(1);
                await Assert.That(browser.ReviewDetail.TriageThreads.Count).IsEqualTo(1);
                await Assert.That(browser.ReviewDetail.HasAiSummary).IsTrue();
                await Assert.That(browser.ReviewDetail.HasMissingItems).IsTrue();
                await Assert.That(browser.ReviewDetail.MissingItems.Count).IsEqualTo(1);
                await Assert.That(browser.ReviewDetail.TriageFindings[0].CategoryLabel.Length).IsGreaterThan(0);

                browser.ReviewDetail.JumpToFindingInDiffCommand.Execute(browser.ReviewDetail.TriageFindings[0]);
                Dispatcher.UIThread.RunJobs();
                await Assert.That(browser.ReviewDetail.SelectedTabIndex).IsEqualTo(1);
                await Assert.That(browser.ReviewDetail.SelectedTreeFilePath).IsEqualTo("src/Sample.cs");

                // Stale-head warning on publish
                browser.ReviewDetail.SelectedTabIndex = 2;
                await browser.ReviewDetail.PublishReviewCommand.ExecuteAsync(null).ConfigureAwait(true);
                Dispatcher.UIThread.RunJobs();
                await Assert.That(browser.ReviewDetail.IsStaleHeadWarningVisible).IsTrue();

                // One-click Re-review creates r2
                await browser.ReviewDetail.ReReviewCommand.ExecuteAsync(null).ConfigureAwait(true);
                Dispatcher.UIThread.RunJobs();
                await Assert.That(browser.ReviewDetail.Rounds.Count).IsEqualTo(2);
                await Assert.That(browser.ReviewDetail.SelectedRound?.RoundNumber).IsEqualTo(2);

                var updatedLine = browser.ReviewDetail.DiffFiles.Single().Lines.Single(line => line.NewLineNumber == 2);
                await Assert.That(updatedLine.Annotations!.Single().Id).IsEqualTo("th-1");
                var updatedLeaf = DevAgents.Desktop.Services.CodeDiffFileTreeBuilder.FindFileNode(
                    browser.ReviewDetail.FileTreeItems, "src/Sample.cs");
                await Assert.That(updatedLeaf!.FindingCount).IsEqualTo(0);
                await Assert.That(updatedLeaf.OpenThreadCount).IsEqualTo(1);

                // Shared CodeDiffFileTreeBuilder compresses single-child folders and tracks IsViewed & line stats
                var treeItems = DevAgents.Desktop.Services.CodeDiffFileTreeBuilder.Build(
                [
                    new(new("src/App/Controls/Diff.cs", TaskDeliveryDiffFileStatus.Modified, 2, 1)) { IsViewed = true, },
                ]);
                await Assert.That(treeItems.Count).IsEqualTo(1);
                await Assert.That(treeItems[0].IsDirectory).IsTrue();
                await Assert.That(treeItems[0].Name).IsEqualTo("src/App/Controls");
                await Assert.That(treeItems[0].Children.Count).IsEqualTo(1);
                await Assert.That(treeItems[0].Children[0].IsFile).IsTrue();
                await Assert.That(treeItems[0].Children[0].IsViewed).IsTrue();
                await Assert.That(treeItems[0].Children[0].InsertionsText).IsEqualTo("+2");
                await Assert.That(treeItems[0].Children[0].DeletionsText).IsEqualTo("-1");
            }
            finally
            {
                await cancellation.CancelAsync().ConfigureAwait(true);
                try
                {
                    await monitor.ConfigureAwait(true);
                }
                catch (OperationCanceledException)
                {
                    // Expected on shutdown.
                }

                window.Close();
            }

            return true;
        }, CancellationToken.None).ConfigureAwait(false);
    }

    internal sealed class StubReviewWorkflowService : IReviewWorkflowService
    {
        private readonly ReviewSnapshot _snapshot;

        private readonly Guid _projectStateId;

        private readonly RepositoryIdentity _project;

        private ReviewWorkspaceState _state;

        public event EventHandler<ReviewWorkflowChangedEventArgs>? WorkflowChanged;

        public void ReportStatus(int number, ReviewExecutionStatus status)
        {
            WorkflowChanged?.Invoke(this, new ReviewWorkflowChangedEventArgs(_projectStateId, _project, number, status, "Updated"));
        }

        public StubReviewWorkflowService(in Guid projectStateId, RepositoryIdentity project, NativePullRequest pr)
        {
            _projectStateId = projectStateId;
            _project = project;
            const string patch = """
                @@ -1,2 +1,3 @@
                 line1
                +line2
                 line3
                """;
            var files = new ReviewDiffFile[] { new("src/Sample.cs", TaskDeliveryDiffFileStatus.Modified, 1, 0, false, false, patch), };
            var thread = new ReviewNativeThread(
                "th-1", ReviewThreadState.Open, "src/Sample.cs", ReviewDiffSide.Right, 2, 2,
                new(7, "owner"), [new("c1", new(7, "owner"), "Thread body", DateTimeOffset.UtcNow),],
                IsAuthoredByCurrentUser: true);

            _snapshot = new(pr.Number, "base-0", "sha-new", DateTimeOffset.UtcNow, files, [thread,], "Stub");

            var finding = new ReviewFinding(
                "f-1", ReviewFindingSeverity.Warning, "src/Sample.cs", ReviewDiffSide.Right, 2, 2,
                "Check line 2", "Body text", null, "fp-1", IsSelected: true,
                Category: ReviewFindingCategory.MissingRequirement);
            var eval = new ReviewThreadEvaluation("th-1", ReviewThreadEvaluationStatus.Addressed, "Addressed in line 2", true);
            var r1 = new ReviewRound(
                1, "base-0", "sha-old", ReviewRoundStage.Triage, DateTimeOffset.UtcNow, DateTimeOffset.UtcNow,
                "AI summary", "AI summary", ReviewVerdict.Comment, [finding,], [eval,], [thread,],
                [files[0].ToEntry(),],
                MissingItems: ["Add regression test for edge case",]);

            _state = new(project, pr.Id, pr.Number, pr.Url, 1, "sha-new", [r1,]);
        }

        public Task<ReviewWorkspaceState> ReadStateAsync(
            RepositoryIdentity project, NativePullRequest pullRequest, CancellationToken cancellationToken)
        {
            return Task.FromResult(_state);
        }

        public Task<ReviewSnapshot> LoadDiffSnapshotAsync(
            RepositoryIdentity project, NativePullRequest pullRequest, CancellationToken cancellationToken)
        {
            return Task.FromResult(_snapshot);
        }

        public Task<(ReviewWorkspaceState State, ReviewSnapshot Snapshot, ReviewRound Round)> SyncSnapshotRoundAsync(
            RepositoryIdentity project, NativePullRequest pullRequest, CancellationToken cancellationToken)
        {
            var r2 = new ReviewRound(
                2, "base-0", "sha-new", ReviewRoundStage.Synced, DateTimeOffset.UtcNow, DateTimeOffset.UtcNow,
                "", "", ReviewVerdict.Comment, [], [], _snapshot.Threads, [_snapshot.Files[0].ToEntry(),]);
            _state = _state with
            {
                LatestObservedHeadSha = "sha-new",
                Rounds = [.. _state.Rounds, r2,],
            };
            return Task.FromResult((_state, _snapshot, r2));
        }

        public Task<ReviewWorkspaceState> RunAiReviewAsync(
            RepositoryIdentity project, NativePullRequest pullRequest, int roundNumber, CancellationToken cancellationToken)
        {
            var updatedRounds = _state.Rounds.Select(r => r.RoundNumber == roundNumber
                ? r with { Stage = ReviewRoundStage.Triage, AiSummary = "Re-reviewed", TriageSummary = "Re-reviewed", }
                : r).ToArray();
            _state = _state with { Rounds = updatedRounds, };
            return Task.FromResult(_state);
        }

        public Task<ReviewWorkspaceState> StartReviewAsync(
            RepositoryIdentity project, NativePullRequest pullRequest, CancellationToken cancellationToken)
        {
            var nextRoundNumber = _state.Rounds.Count + 1;
            var nextRound = new ReviewRound(
                nextRoundNumber, "base-0", "sha-new", ReviewRoundStage.Triage, DateTimeOffset.UtcNow, DateTimeOffset.UtcNow,
                "Re-reviewed", "Re-reviewed", ReviewVerdict.Comment, [], [], _snapshot.Threads, [_snapshot.Files[0].ToEntry(),]);
            _state = _state with
            {
                LatestObservedHeadSha = "sha-new",
                Rounds = [.. _state.Rounds, nextRound,],
            };
            WorkflowChanged?.Invoke(
                this,
                new ReviewWorkflowChangedEventArgs(
                    _projectStateId, project, pullRequest.Number, ReviewExecutionStatus.ReadyForTriage, "Done"));
            return Task.FromResult(_state);
        }

        public Task<ReviewWorkspaceState> PauseReviewAsync(
            RepositoryIdentity project, NativePullRequest pullRequest, CancellationToken cancellationToken)
        {
            return Task.FromResult(_state);
        }

        public Task<ReviewWorkspaceState> CancelReviewAsync(
            RepositoryIdentity project, NativePullRequest pullRequest, CancellationToken cancellationToken)
        {
            return Task.FromResult(_state);
        }

        public IReadOnlyList<ReviewExecutionSummary> GetExecutionSummaries(Guid? projectStateId = null)
        {
            return
            [
                new ReviewExecutionSummary(
                    _projectStateId,
                    _project,
                    21,
                    _state.ExecutionStatus,
                    _state.LatestRound?.RoundNumber,
                    "Ready",
                    DateTimeOffset.UtcNow),
            ];
        }

        public Task<IReadOnlyList<ReviewExecutionSummary>> LoadProjectSummariesAsync(
            RepositoryIdentity project, CancellationToken cancellationToken)
        {
            return Task.FromResult(GetExecutionSummaries(_projectStateId));
        }

        public Task<ReviewWorkspaceState> SaveTriageAsync(
            RepositoryIdentity project, NativePullRequest pullRequest, ReviewTriageUpdate update, CancellationToken cancellationToken)
        {
            return Task.FromResult(_state);
        }

        public Task<ReviewPublishResult> PublishAndResolveAsync(
            RepositoryIdentity project, NativePullRequest pullRequest, ReviewPublishRequest request, CancellationToken cancellationToken)
        {
            var round = _state.Rounds.Single(r => r.RoundNumber == request.RoundNumber);
            if (!request.AllowForceWhenHeadChanged)
            {
                return Task.FromResult(new ReviewPublishResult(false, true, "sha-new", round, "Remote head changed."));
            }

            return Task.FromResult(new ReviewPublishResult(true, false, "sha-new", round, "Published."));
        }
    }

    private static IEnumerable<Avalonia.Controls.Documents.Run> FlattenInlines(
        Avalonia.Controls.Documents.InlineCollection? inlines)
    {
        if (inlines is null)
        {
            yield break;
        }

        foreach (var inline in inlines)
        {
            if (inline is Avalonia.Controls.Documents.Run run)
            {
                yield return run;
            }
            else if (inline is Avalonia.Controls.Documents.Span span)
            {
                foreach (var nested in FlattenInlines(span.Inlines))
                {
                    yield return nested;
                }
            }
        }
    }
}