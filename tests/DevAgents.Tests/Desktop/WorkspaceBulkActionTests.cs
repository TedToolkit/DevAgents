// -----------------------------------------------------------------------
// <copyright file="WorkspaceBulkActionTests.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Collections.Concurrent;
using System.Windows.Input;

using DevAgents.Application.Contracts.Dtos;
using DevAgents.Application.Contracts.Services;
using DevAgents.Application.Tasks;
using DevAgents.Desktop.Models;
using DevAgents.Desktop.ViewModels;
using DevAgents.Infrastructure.Tasks;

namespace DevAgents.Tests;

internal sealed class WorkspaceBulkActionTests
{
    [Test]
    public Task ReviewStatusChangesRefreshPreviewsWithoutChangingSelectionAsync()
    {
        return WithSelectionAsync(BulkOperation.ReviewStart, false, async (browser, service) =>
        {
            var selected = Previews(browser)[0].Items.Select(item => item.Target.Number).ToArray();
            foreach (var status in new[] { ReviewExecutionStatus.Running, ReviewExecutionStatus.ReadyForTriage, })
            {
                service.Reviews.ReportStatus(1, status);
                await EventuallyAsync(() => Previews(browser).Count == 4 && Previews(browser).All(preview =>
                    preview.Items.Single(item => item.Target.Number == 1).Target.ReviewStatus == status)).ConfigureAwait(true);
                await Assert.That(browser.SelectedCount).IsEqualTo(10);
                await Assert.That(Previews(browser)[0].Items.Select(item => item.Target.Number).ToArray()).IsEquivalentTo(selected);
            }
        });
    }

    [Test]
    public Task RestoresCompletedBatchAfterSwitchingTabsDuringDispatchAsync()
    {
        const BulkOperation operation = BulkOperation.TaskStartOrQueue;
        return WithSelectionAsync(operation, false, async (browser, service) =>
        {
            var preview = Previews(browser).Single(item => item.Operation == operation);
            browser.ExecuteBulkActionCommand.Execute(preview);
            await EventuallyAsync(() => browser.BulkProgress?.Succeeded == 1).ConfigureAwait(true);
            browser.SelectedProjectTab = ProjectTabIndex.ISSUES;
            await Assert.That(browser.BulkSummary).IsNull();
            await Assert.That(browser.BulkProgress).IsNull();
            service.Finish.TrySetResult();
            await EventuallyAsync(() => !browser.BulkPending).ConfigureAwait(true);
            await Assert.That(browser.BulkSummary).IsNull();
            await Assert.That(browser.BulkDetails).IsNull();

            browser.SelectedProjectTab = ProjectTabIndex.TASKS;
            await Assert.That(browser.BulkProgress).IsEqualTo(new BulkActionProgress(operation, 10, 6, 1, 3));
            await Assert.That(browser.BulkResults.ToArray()).IsEquivalentTo(service.Results);
            await Assert.That(browser.BulkSummary).Contains("10/10");
            await Assert.That(browser.BulkDetails).Contains("Dispatch rejected");
            await Assert.That(browser.BulkDetails).Contains("Inactive");
        });
    }

    [Test]
    public Task RefreshesEligibilityAfterDispatchAsync()
    {
        return WithSelectionAsync(BulkOperation.TaskStartOrQueue, false, async (browser, service) =>
        {
            service.DisableAfterDispatch = true;
            var preview = Previews(browser).Single(item => item.Operation == BulkOperation.TaskStartOrQueue);
            Command(browser, "ExecuteBulkActionCommand").Execute(preview);
            service.Finish.TrySetResult();
            await EventuallyAsync(() => !browser.BulkPending && Previews(browser).Any(item =>
                item.Operation == BulkOperation.TaskStartOrQueue && !item.IsEnabled)).ConfigureAwait(true);
            await Assert.That(browser.SelectedCount).IsEqualTo(10);
            await Assert.That(preview.IsEnabled).IsTrue();
        });
    }

    [Test]
    [Arguments(BulkOperation.IssuePrepareOnly, false)]
    [Arguments(BulkOperation.IssuePrepareAndQueue, true)]
    [Arguments(BulkOperation.TaskStartOrQueue, false)]
    [Arguments(BulkOperation.TaskPause, true)]
    [Arguments(BulkOperation.TaskValidate, false)]
    [Arguments(BulkOperation.TaskCancel, true)]
    [Arguments(BulkOperation.ReviewStart, true)]
    [Arguments(BulkOperation.ReviewPause, false)]
    [Arguments(BulkOperation.ReviewSyncSnapshot, true)]
    [Arguments(BulkOperation.ReviewCancel, false)]
    public Task DispatchesOnlyTheChosenOperationAsync(BulkOperation operation, bool aggregate)
    {
        return WithSelectionAsync(operation, aggregate, async (browser, service) =>
        {
            var previews = Previews(browser);
            var preview = previews.Single(p => p.Operation == operation);
            await Assert.That(preview.SelectedCount).IsEqualTo(10);
            await Assert.That(preview.EligibleCount).IsEqualTo(7);
            await Assert.That(preview.IneligibleCount).IsEqualTo(3);
            var frozen = preview.Items.Select(item => item.Target).ToArray();
            await Assert.That(frozen.Distinct().Count()).IsEqualTo(10);
            await Assert.That(frozen.All(target => target.Kind == service.Kind && target.Project == service.Project)).IsTrue();
            if (service.Kind == BulkTargetKind.Issue)
            {
                await Assert.That(frozen.All(target => target.Issue is not null)).IsTrue();
            }

            var execute = Command(browser, "ExecuteBulkActionCommand");
            await Assert.That(execute.CanExecute(preview)).IsTrue();
            execute.Execute(preview);
            await Assert.That(execute.CanExecute(preview)).IsFalse();
            execute.Execute(preview);
            if (preview.RequiresConfirmation)
            {
                await Assert.That(service.Calls.IsEmpty).IsTrue();
                var prompt = Read<string>(browser, "BulkConfirmationText");
                await Assert.That(prompt.Contains("cancel", StringComparison.OrdinalIgnoreCase)).IsTrue();
                await Assert.That(prompt).Contains("7");
                Command(browser, "DeclineBulkActionCommand").Execute(null);
                await Assert.That(service.Calls.IsEmpty).IsTrue();
                await Assert.That(execute.CanExecute(preview)).IsTrue();
                execute.Execute(preview);
                var confirm = Command(browser, "ConfirmBulkActionCommand");
                confirm.Execute(null);
                confirm.Execute(null);
            }

            await EventuallyAsync(() => !service.Calls.IsEmpty).ConfigureAwait(true);
            await Assert.That(service.Calls.Count).IsEqualTo(1);
            var call = service.Calls.Single();
            await Assert.That(call.Preview.Operation).IsEqualTo(operation);
            if (preview.RequiresConfirmation)
            {
                await Assert.That(call.Confirmed).IsTrue();
            }

            if (service.Kind == BulkTargetKind.Issue)
            {
                await Assert.That(call.Granularity).IsEqualTo(TaskPreparationGranularity.OnePerIssue);
            }

            await EventuallyAsync(() => Read<BulkActionProgress>(browser, "BulkProgress")?.Succeeded == 1).ConfigureAwait(true);
            browser.ClearSelectionCommand.Execute(null);
            await Assert.That(browser.SelectedCount).IsEqualTo(0);
            await Assert.That(execute.CanExecute(preview)).IsFalse();
            service.Finish.TrySetResult();
            await EventuallyAsync(() => Read<IReadOnlyList<BulkActionItemResult>>(browser, "BulkResults")?.Count == 10)
                .ConfigureAwait(true);
            await Assert.That(service.Calls.Count).IsEqualTo(1);
            await Assert.That(call.Preview.Items.Select(item => item.Target).ToArray()).IsEquivalentTo(frozen);
            var results = Read<IReadOnlyList<BulkActionItemResult>>(browser, "BulkResults");
            await Assert.That(results.ToArray()).IsEquivalentTo(service.Results);
            await Assert.That(Read<BulkActionProgress>(browser, "BulkProgress")).IsEqualTo(new BulkActionProgress(operation, 10, 6, 1, 3));
            if (operation is not (BulkOperation.TaskStartOrQueue or BulkOperation.ReviewStart or BulkOperation.IssuePrepareAndQueue))
            {
                return;
            }

            var summary = Read<string>(browser, "BulkSummary");
            await Assert.That(summary.Contains("accept", StringComparison.OrdinalIgnoreCase)).IsTrue();
            await Assert.That(summary.Contains("agent completed", StringComparison.OrdinalIgnoreCase)).IsFalse();
        });
    }

    [Test]
    public Task DisabledAndSkippedReasonsUseFrenchResourcesAsync()
    {
        return WithSelectionAsync(BulkOperation.TaskPause, false, async (browser, _) =>
        {
            var previous = TedToolkit.Localizations.LocalizationSettings.Culture;
            try
            {
                TedToolkit.Localizations.LocalizationSettings.Culture = "fr-FR";
                var project = Previews(browser)[0].Items[0].Project;
                var target = new BulkActionTarget(BulkTargetKind.Task, project, 1, TaskStatus: TaskDisplayStatus.Backlog);
                var service = new DevAgents.Application.BulkActions.BulkActionService();
                var preview = service.Preview([target,]).Single(item => item.Operation == BulkOperation.TaskPause);
                var explanation = WorkspaceBrowserViewModel.BulkExplanation(preview.Operation, preview.DisabledReason);
                await Assert.That(explanation!).Contains("Indisponible dans l’état actuel.");
                var results = await service.ExecuteAsync(preview, true, (_, _) => throw new InvalidOperationException(),
                    (_, _, _) => throw new InvalidOperationException(), null, CancellationToken.None).ConfigureAwait(true);
                await Assert.That(results.Single().Outcome).IsEqualTo(BulkActionOutcome.Skipped);
                await Assert.That(WorkspaceBrowserViewModel.BulkExplanation(preview.Operation, results.Single().Reason))
                    .IsEqualTo(explanation);
            }
            finally
            {
                TedToolkit.Localizations.LocalizationSettings.Culture = previous;
            }
        });
    }

    [Test]
    public Task NoEligibleTargetsExplainWhyAndRejectDirectExecutionAsync()
    {
        return WithSelectionAsync(BulkOperation.TaskPause, false, async (browser, service) =>
        {
            var preview = Previews(browser).Single(p => p.Operation == BulkOperation.TaskPause);
            await Assert.That(preview.IneligibleCount).IsEqualTo(10);
            await Assert.That(preview.DisabledReason).IsEqualTo("Nothing running");
            var execute = Command(browser, "ExecuteBulkActionCommand");
            await Assert.That(execute.CanExecute(preview)).IsFalse();
            execute.Execute(preview);
            await Assert.That(service.Calls.IsEmpty).IsTrue();
        }, disabled: true);
    }

    [Test]
    public Task LatePreviewCannotRestoreClearedSelectionAsync()
    {
        return WithSelectionAsync(BulkOperation.IssuePrepareOnly, false, async (browser, service) =>
        {
            browser.ToggleRowCommand.Execute(browser.VisibleIssues[0]);
            await EventuallyAsync(() => service.Waiting.Task.IsCompleted).ConfigureAwait(true);
            await Assert.That(service.Returned.Task.IsCompleted).IsFalse();
            browser.ClearSelectionCommand.Execute(null);
            service.Release.Set();
            await EventuallyAsync(() => service.Returned.Task.IsCompleted).ConfigureAwait(true);
            await Task.Yield();
            await Assert.That(browser.SelectedCount).IsEqualTo(0);
            await Assert.That(Previews(browser).Count).IsEqualTo(0);
            await Assert.That(service.Calls.IsEmpty).IsTrue();
        });
    }

    /// <summary>Reads a selection bar binding before the ViewModel exposes it at compile time.</summary>
    private static T Read<T>(WorkspaceBrowserViewModel browser, string name)
        where T : class
    {
        return (T)typeof(WorkspaceBrowserViewModel).GetProperty(name)?.GetValue(browser)!;
    }

    private static ICommand Command(WorkspaceBrowserViewModel browser, string name)
    {
        return Read<ICommand>(browser, name);
    }

    private static IReadOnlyList<BulkActionPreview> Previews(WorkspaceBrowserViewModel browser)
    {
        return Read<IReadOnlyList<BulkActionPreview>>(browser, "BulkPreviews") ?? [];
    }

    internal static async Task EventuallyAsync(Func<bool> condition)
    {
        var deadline = DateTime.UtcNow.AddSeconds(5);
        while (!condition() && DateTime.UtcNow < deadline)
        {
            await Task.Delay(10).ConfigureAwait(true);
        }

        await Assert.That(condition()).IsTrue();
    }

    internal static async Task WithSelectionAsync(BulkOperation operation, bool aggregate,
        Func<WorkspaceBrowserViewModel, ControlledBulkService, Task> check, bool disabled = false)
    {
        var store = new FileTaskRepository();
        var previews = new TaskPreviewStore(store);
        using var fixture = new WorkspaceFixture(taskPreviews: previews);
        var seed = fixture.Issues.Single();
        var ids = Enumerable.Range(1, 10).ToArray();
        fixture.Issues = ids.Select(id => seed with
        {
            Id = id,
            Number = id,
            Title = $"Item {id}",
            Url = new($"https://github.com/owner/repo/issues/{id}"),
        }).ToArray();
        fixture.PullRequests = ids.Select(id => new NativePullRequest(id, id, $"Item {id}", "Body",
            new($"https://github.com/owner/repo/pull/{id}"), "open", "feature", "development", $"sha{id}",
            false, [new(7, "owner"),], [], [], null, DateTimeOffset.UtcNow)).ToArray();
        var project = await fixture.RegisterAsync().ConfigureAwait(false);
        var state = fixture.Service.State.Projects.Single().Registration.ProjectStateId;
        var tasks = ids.Select(id => WorkspaceFixture.CreatePreviewTask(id, $"Item {id}")).ToArray();
        await store.UpdatePreviewAsync(state, project, fixture.Checkout, view => (view with { Tasks = tasks, }, true),
            CancellationToken.None).ConfigureAwait(false);
        var runtimeFixture = new RuntimeFixture();
        using var runtime = runtimeFixture.CreateService();
        var admitted = new TaskPreparationService(fixture.Service, store, runtimeFixture.CreateWorkflow(runtime), TimeProvider.System);
        var samples = new SampleTaskService(fixture.Service, admitted, previews, TimeProvider.System);

        var reviews = new ReviewDetailDesktopTests.StubReviewWorkflowService(state, project, fixture.PullRequests[0]);
        using var service = new ControlledBulkService(project, operation, disabled) { Reviews = reviews, };
        await DesktopHeadlessAppBuilder.DispatchAsync<bool>(async () =>
        {
            object[] dependencies = [fixture.Service, samples, reviews, service,];
            var constructor = typeof(WorkspaceBrowserViewModel).GetConstructors().Single();
            var arguments = constructor.GetParameters().Select(parameter =>
                dependencies.FirstOrDefault(parameter.ParameterType.IsInstanceOfType) ?? parameter.DefaultValue).ToArray();
            using var browser = (WorkspaceBrowserViewModel)constructor.Invoke(arguments);
            using var cancellation = new CancellationTokenSource();
            var monitor = browser.MonitorAsync(cancellation.Token);
            try
            {
                if (aggregate)
                {
                    browser.ShowApplicationHomeCommand.Execute(null);
                }
                else
                {
                    browser.SelectEntryCommand.Execute(browser.Groups.Single().AllProjects.Single());
                }

                browser.SelectedProjectTab = service.Kind switch
                {
                    BulkTargetKind.Issue => ProjectTabIndex.ISSUES,
                    BulkTargetKind.Task => ProjectTabIndex.TASKS,
                    _ => ProjectTabIndex.REVIEWS,
                };
                browser.PreparationGranularity = TaskPreparationGranularity.OnePerIssue;
                await browser.WaitForPendingRefreshWorkAsync().ConfigureAwait(true);
                await EventuallyAsync(() =>
                {
                    var count = service.Kind switch
                    {
                        BulkTargetKind.Issue => browser.VisibleIssues.Count,
                        BulkTargetKind.Review => browser.VisibleObservedReviews.Count,
                        _ => aggregate ? browser.VisibleAggregateTasks.Count : browser.VisibleProjectTasks.Count,
                    };
                    return browser.HasMatches && count == 10;
                }).ConfigureAwait(true);
                await Assert.That(Previews(browser).Count).IsEqualTo(0);
                browser.ToggleAllCommand.Execute(null);
                await Assert.That(browser.SelectedCount).IsEqualTo(10);
                if (arguments.Contains(service))
                {
                    await EventuallyAsync(() => Previews(browser).Count > 0).ConfigureAwait(true);
                }

                await Assert.That(Previews(browser).Select(p => p.Operation).ToArray()).IsEquivalentTo(service.Operations);
                await check(browser, service).ConfigureAwait(true);
            }
            finally
            {
                service.Release.Set();
                service.Finish.TrySetResult();
                await cancellation.CancelAsync().ConfigureAwait(true);
                await monitor.ConfigureAwait(true);
            }

            return true;
        }, CancellationToken.None).ConfigureAwait(false);
    }

    internal sealed class ControlledBulkService(RepositoryIdentity project, BulkOperation operation, bool disabled)
        : IBulkActionService, IDisposable
    {
        public RepositoryIdentity Project { get; } = project;

        public required ReviewDetailDesktopTests.StubReviewWorkflowService Reviews { get; init; }

        public BulkTargetKind Kind { get; } = operation switch
        {
            BulkOperation.IssuePrepareOnly or BulkOperation.IssuePrepareAndQueue => BulkTargetKind.Issue,
            BulkOperation.TaskStartOrQueue or BulkOperation.TaskPause or BulkOperation.TaskValidate or BulkOperation.TaskCancel
                => BulkTargetKind.Task,
            _ => BulkTargetKind.Review,
        };

        public BulkOperation[] Operations
        {
            get
            {
                return Kind switch
                {
                    BulkTargetKind.Issue => [BulkOperation.IssuePrepareOnly, BulkOperation.IssuePrepareAndQueue,],
                    BulkTargetKind.Task =>
                    [
                        BulkOperation.TaskStartOrQueue, BulkOperation.TaskPause, BulkOperation.TaskValidate, BulkOperation.TaskCancel,
                    ],
                    _ =>
                    [
                        BulkOperation.ReviewStart, BulkOperation.ReviewPause, BulkOperation.ReviewSyncSnapshot, BulkOperation.ReviewCancel,
                    ],
                };
            }
        }

        public ConcurrentQueue<(BulkActionPreview Preview, bool Confirmed, TaskPreparationGranularity Granularity)> Calls { get; } = [];

        public bool DisableAfterDispatch { get; set; }

        public TaskCompletionSource Finish { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public TaskCompletionSource Waiting { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public TaskCompletionSource Returned { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public ManualResetEventSlim Release { get; } = new();

        public BulkActionItemResult[] Results { get; private set; } = [];

        public IReadOnlyList<BulkActionPreview> Preview(IReadOnlyList<BulkActionTarget> targets)
        {
            if (targets.Count == 0)
            {
                return [];
            }

            var eligible = disabled || (DisableAfterDispatch && Finish.Task.IsCompleted) ? 0 : Math.Min(7, targets.Count);
            var decisions = targets.Select((target, index) => new BulkActionDecision(target,
                index < eligible ? null : "Inactive", target.TargetBranch ?? target.DefaultBranch)).ToArray();
            var previews = Operations.Select(action => new BulkActionPreview(action, decisions, eligible,
                action is BulkOperation.TaskCancel or BulkOperation.ReviewCancel, disabled ? "Nothing running" : null)).ToArray();
            if (targets.Count == 9)
            {
                Waiting.TrySetResult();
                _ = Release.Wait(TimeSpan.FromSeconds(5));
                Returned.TrySetResult();
            }

            return previews;
        }

        public async Task<IReadOnlyList<BulkActionItemResult>> ExecuteAsync(
            BulkActionPreview preview, bool confirmed, ITaskService tasks, IReviewWorkflowService reviews,
            TaskPreparationGranularity granularity, IProgress<BulkActionProgress>? progress, CancellationToken cancellationToken)
        {
            Calls.Enqueue((preview, confirmed, granularity));
            progress?.Report(new(preview.Operation, 10, 1, 0, 0));
            await Finish.Task.WaitAsync(cancellationToken).ConfigureAwait(false);
            Results = preview.Items.Select((item, index) => new BulkActionItemResult(item.Target,
                item.IsEligible switch
                {
                    false => BulkActionOutcome.Skipped,
                    true when index == 1 => BulkActionOutcome.Failed,
                    _ => BulkActionOutcome.Succeeded,
                },
                index == 1 ? "Dispatch rejected" : item.Reason)).ToArray();
            progress?.Report(new(preview.Operation, 10, 6, 1, 3));
            return Results;
        }

        public void Dispose()
        {
            Release.Dispose();
        }
    }
}