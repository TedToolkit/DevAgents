// -----------------------------------------------------------------------
// <copyright file="WorkspaceBrowserViewModel.BulkActions.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

using DevAgents.Application.Contracts.Dtos;
using DevAgents.Application.Contracts.Services;
using DevAgents.Desktop.Models;
using DevAgents.Desktop.Services;

namespace DevAgents.Desktop.ViewModels;

internal sealed partial class WorkspaceBrowserViewModel
{
    private readonly IBulkActionService? _bulkActions;

    private BulkActionPreview? _awaitingConfirmation;

    private BulkActionScope? _feedbackScope;

    private BulkActionProgress? _latestProgress;

    private IReadOnlyList<BulkActionItemResult>? _completedResults;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(BulkChoices))]
    [NotifyPropertyChangedFor(nameof(CanPrepareIssues))]
    [NotifyCanExecuteChangedFor(nameof(ExecuteBulkActionCommand))]
    public partial IReadOnlyList<BulkActionPreview> BulkPreviews { get; private set; } = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanPrepareIssues))]
    [NotifyCanExecuteChangedFor(nameof(ExecuteBulkActionCommand))]
    public partial bool BulkPending { get; private set; }

    [ObservableProperty]
    public partial string? BulkConfirmationText { get; private set; }

    [ObservableProperty]
    public partial BulkActionProgress? BulkProgress { get; private set; }

    [ObservableProperty]
    public partial string? BulkSummary { get; private set; }

    [ObservableProperty]
    public partial IReadOnlyList<BulkActionItemResult> BulkResults { get; private set; } = [];

    [ObservableProperty]
    public partial string? BulkDetails { get; private set; }

    public IReadOnlyList<BulkActionChoice> BulkChoices
    {
        get
        {
            return BulkPreviews.Select(preview => new BulkActionChoice(preview, ExecuteBulkActionCommand,
                $"{BulkLabel(preview.Operation)} · {preview.EligibleCount} {Localization.Selection.Eligible} · "
                + $"{preview.IneligibleCount} {Localization.Selection.Ineligible}",
                BulkExplanation(preview.Operation, preview.DisabledReason))).ToArray();
        }
    }

    internal static string? BulkExplanation(BulkOperation operation, string? reason)
    {
        return reason switch
        {
            BulkReason.CLOSED => Localization.Tasks.PrepareOpenIssues,
            BulkReason.REFRESH => Localization.Tasks.PrepareRefreshIssues,
            BulkReason.LOADING => Localization.Tasks.PrepareBusyLoading,
            BulkReason.PREPARING => Localization.Tasks.PreparingIssueDisabledHint,
            BulkReason.PREREQUISITES => Localization.Disabled.TaskPrerequisiteCancelled,
            BulkReason.STATE => $"{BulkLabel(operation)} · {Localization.Selection.ReasonState}",
            BulkReason.UNAVAILABLE => Localization.Selection.ReasonUnavailable,
            BulkReason.COVERED => Localization.Selection.ReasonCovered,
            BulkReason.BRANCH => Localization.Selection.ReasonBranch,
            BulkReason.CONFIRMATION => Localization.Selection.ReasonConfirmation,
            BulkReason.CHANGED => Localization.Selection.ReasonChanged,
            BulkReason.DECLINED => Localization.Selection.ReasonDeclined,
            BulkReason.PENDING => Localization.Selection.ReasonPending,
            BulkReason.UNAUTHORIZED => Localization.Selection.ReasonUnauthorized,
            BulkReason.NO_RESULT => Localization.Selection.ReasonNoResult,
            BulkReason.FAILED => Localization.Selection.ReasonFailed,
            _ => reason,
        };
    }

    private static string BulkLabel(BulkOperation operation)
    {
        return operation switch
        {
            BulkOperation.IssuePrepareOnly => Localization.Tasks.PrepareOnly,
            BulkOperation.IssuePrepareAndQueue => Localization.Tasks.PrepareAndQueue,
            BulkOperation.TaskStartOrQueue => Localization.Selection.StartOrQueue,
            BulkOperation.TaskPause or BulkOperation.ReviewPause => Localization.Reviews.Pause,
            BulkOperation.TaskValidate => Localization.Tasks.ValidateTask,
            BulkOperation.TaskCancel => Localization.Selection.CancelTasks,
            BulkOperation.ReviewStart => Localization.Reviews.Start,
            BulkOperation.ReviewSyncSnapshot => Localization.Reviews.SyncSnapshot,
            BulkOperation.ReviewCancel => Localization.Selection.CancelReviews,
            _ => throw new ArgumentOutOfRangeException(nameof(operation)),
        };
    }

    partial void OnPreparationGranularityChanged(TaskPreparationGranularity value)
    {
        SelectionRevision++;
    }

    partial void OnSelectionRevisionChanged(int value)
    {
        if (_bulkActions is null || _taskService is null || _reviewWorkflow is null)
        {
            return;
        }

        UpdateBulkFeedback();
        DeclineBulkAction();
        BulkPreviews = [];
        if (SelectedCount == 0)
        {
            return;
        }

        _backgroundScope.Run(async token =>
        {
            await Task.Yield();
            if (value != SelectionRevision || token.IsCancellationRequested)
            {
                return;
            }

            var targets = SelectedBulkTargets().ToArray();
            try
            {
                var previews = await Task.Run(() => _bulkActions.Preview(targets), token).ConfigureAwait(true);
                if (!token.IsCancellationRequested && value == SelectionRevision)
                {
                    BulkPreviews = previews;
                }
            }
            catch (Exception error) when (error is not OutOfMemoryException && !token.IsCancellationRequested)
            {
                if (value == SelectionRevision)
                {
                    BulkSummary = error.Message;
                }
            }
        });
    }

    private IEnumerable<BulkActionTarget> SelectedBulkTargets()
    {
        var issueStates = new Dictionary<Guid, (HashSet<TaskIssueSelection> Preparing, HashSet<TaskIssueSelection> Covered)>();
        var tasksByProject = new Dictionary<Guid, PreparedTask[]>();
        foreach (var row in MatchingRows(SelectedProjectTab).Where(IsRowSelected).DistinctBy(IdentityFor))
        {
            if (row is ObservedIssue issue && IssueProject(issue) is { } project)
            {
                var owner = project.Registration;
                var source = issue.Reference;
                if (!issueStates.TryGetValue(owner.ProjectStateId, out var state))
                {
                    var preparing = PreparationQueue.Items.Where(item => item.Project == owner.Identity
                        && (item.ProjectStateId is null || item.ProjectStateId == owner.ProjectStateId))
                        .SelectMany(item => item.Sources).ToHashSet();
                    var projectTasks = IsAggregateScope
                        ? AggregateTasks.Where(item => item.Selection.ProjectStateId == owner.ProjectStateId).Select(item => item.Task)
                        : ProjectTasks.Where(item => !item.IsSample).Select(item => item.Task);
                    var covered = projectTasks.Where(task => task.RetainsIssueCoverage)
                        .SelectMany(task => task.Current.Sources).Select(item => item.Source).ToHashSet();
                    state = (preparing, covered);
                    issueStates.Add(owner.ProjectStateId, state);
                }

                yield return new(BulkTargetKind.Issue, owner.Identity, issue.Issue.Number, DefaultBranch: owner.LastKnownDefaultBranch,
                    ProjectStateId: owner.ProjectStateId, EntityId: issue.Issue.Id, Issue: issue.Issue,
                    WorkspaceRoot: IsAggregateScope ? _issueOwners[ProjectRows.IssueIdentity(issue)].Root.Path : RootDirectory,
                    IssueRevision: issue.Revision,
                    SyncState: project.Issues.State, IsStartupPreview: project.IsStartupPreview,
                    IsPreparing: state.Preparing.Contains(source), HasTaskCoverage: state.Covered.Contains(source),
                    IsSample: _taskService?.IsPreview == true, Granularity: PreparationGranularity);
            }
            else if (row is ObservedReview review && ReviewProject(review)?.Registration is { } registration)
            {
                yield return new(BulkTargetKind.Review, registration.Identity, review.PullRequest.Number,
                    ReviewStatus: ResolveObservedReviewStatus(review), ProjectStateId: registration.ProjectStateId,
                    EntityId: review.PullRequest.Id,
                    WorkspaceRoot: IsAggregateScope ? _reviewOwners[ProjectRows.ReviewIdentity(review)].Root.Path : RootDirectory,
                    PullRequest: review.PullRequest, IsAggregate: IsAggregateScope);
            }
            else if (SelectionKey(row) is { } key)
            {
                if (!tasksByProject.TryGetValue(key.ProjectStateId, out var tasks))
                {
                    tasks = ProjectTasksForSelection(key);
                    tasksByProject.Add(key.ProjectStateId, tasks);
                }

                var task = row is TaskOverview overview ? overview.Task : ((AggregateTaskItem)row).Task;
                var status = row switch
                {
                    TaskOverview item => TaskStatusPresentation.Resolve(item),
                    AggregateTaskItem { IsRunning: true, } item => TaskStatusPresentation.Resolve(item),
                    _ => TaskStatusPresentation.Resolve(task, tasks),
                };
                yield return new(BulkTargetKind.Task, key.Project, key.TaskId, status,
                    HasConfirmationItems: task.Current.ConfirmationItems is { Count: > 0, },
                    HasCancelledPrerequisites: task.Current.Prerequisites.Any(p => tasks.Any(other =>
                        other.Id == p.TaskId && other.LastControlAction == TaskControlAction.Cancel)),
                    ProjectStateId: key.ProjectStateId, EntityId: key.TaskId, WorkspaceRoot: key.Root);
            }
        }
    }

    private bool CanExecuteBulkAction(BulkActionPreview? preview)
    {
        if (BulkPending || preview is not { IsEnabled: true, } || !BulkPreviews.Any(item => ReferenceEquals(item, preview)))
        {
            return false;
        }

        return SelectedProjectTab != ProjectTabIndex.ISSUES || (!TaskBusy && IsScopeReadyForPrepare);
    }

    [RelayCommand(CanExecute = nameof(CanExecuteBulkAction))]
    private void ExecuteBulkAction(BulkActionPreview? preview)
    {
        if (preview is null || !CanExecuteBulkAction(preview))
        {
            return;
        }

        BulkPending = true;
        if (preview.RequiresConfirmation)
        {
            _awaitingConfirmation = preview;
            BulkConfirmationText = $"{BulkLabel(preview.Operation)} ({preview.EligibleCount})?";
            return;
        }

        _backgroundScope.Run(token => DispatchBulkAsync(preview, false, token));
    }

    [RelayCommand]
    private void DeclineBulkAction()
    {
        if (_awaitingConfirmation is null)
        {
            return;
        }

        _awaitingConfirmation = null;
        BulkConfirmationText = null;
        BulkPending = false;
    }

    [RelayCommand]
    private void ConfirmBulkAction()
    {
        if (_awaitingConfirmation is not { } preview)
        {
            return;
        }

        _awaitingConfirmation = null;
        BulkConfirmationText = null;
        _backgroundScope.Run(token => DispatchBulkAsync(preview, true, token));
    }

    private readonly record struct BulkActionScope(long Generation, string? Root, Guid? ProjectStateId,
        string? GroupKey, bool IsAggregate, int Tab);

    private BulkActionScope CaptureBulkActionScope()
    {
        return new(_workspaceGeneration, RootDirectory, SelectedProject?.Registration.ProjectStateId,
            SelectedGroup?.Key, IsAggregateScope, SelectedProjectTab);
    }

    private void UpdateBulkFeedback()
    {
        // Returning to the same workspace can have a new refresh generation.
        var current = CaptureBulkActionScope();
        if (_feedbackScope is not { } scope || _latestProgress is not { } progress)
        {
            return;
        }

        if (scope != current with { Generation = scope.Generation, })
        {
            BulkProgress = null;
            BulkSummary = null;
            BulkResults = [];
            BulkDetails = null;
        }
        else if (_completedResults is { } results)
        {
            if (!ReferenceEquals(BulkResults, results))
            {
                ShowBulkResults(progress.Operation, results);
            }
        }
        else
        {
            ShowBulkProgress(progress);
        }
    }

    private async Task DispatchBulkAsync(BulkActionPreview preview, bool confirmed, CancellationToken cancellationToken)
    {
        var scope = CaptureBulkActionScope();
        var granularity = PreparationGranularity;
        BulkResults = [];
        BulkDetails = null;
        BulkSummary = null;
        _feedbackScope = scope;
        _completedResults = null;
        _latestProgress = new(preview.Operation, preview.SelectedCount, 0, 0, 0);
        UpdateBulkFeedback();
        var acceptProgressUpdates = true;
        try
        {
            if (preview.Operation is BulkOperation.IssuePrepareOnly or BulkOperation.IssuePrepareAndQueue
                && !await FlushIssueAnnotationsAsync().ConfigureAwait(true))
            {
                BulkSummary = Localization.Issues.AnnotationSaveFailed;
                return;
            }

            var progress = new Progress<BulkActionProgress>(value =>
            {
                if (!acceptProgressUpdates)
                {
                    return;
                }

                _latestProgress = value;
                UpdateBulkFeedback();
            });
            var results = await _bulkActions!.ExecuteAsync(preview, confirmed, _taskService!, _reviewWorkflow!,
                granularity, progress, cancellationToken).ConfigureAwait(true);
            acceptProgressUpdates = false;
            _completedResults = results;
            UpdateBulkFeedback();
            if (scope != CaptureBulkActionScope())
            {
                return;
            }

            BulkPreviews = [];
            await RefreshBulkRowsAsync(scope, results, cancellationToken).ConfigureAwait(true);

            if (scope == CaptureBulkActionScope())
            {
                SelectionRevision++;
            }
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            if (scope == CaptureBulkActionScope())
            {
                BulkSummary = exception.Message;
            }
        }
        finally
        {
            acceptProgressUpdates = false;
            if (_completedResults is null)
            {
                _latestProgress = null;
                BulkProgress = null;
            }

            BulkPending = false;
        }
    }

    private async Task RefreshBulkRowsAsync(BulkActionScope scope, IReadOnlyList<BulkActionItemResult> results,
        CancellationToken cancellationToken)
    {
        if (SelectedProjectTab == ProjectTabIndex.REVIEWS)
        {
            foreach (var target in results.Where(item => item.Outcome == BulkActionOutcome.Succeeded)
                .Select(item => item.Target).DistinctBy(item => item.ProjectStateId))
            {
                if (scope == CaptureBulkActionScope() && SameWorkspacePath(target.WorkspaceRoot, _workspace.State.Root)
                    && _workspace.State.Projects.Any(item => item.Registration.Identity == target.Project
                        && item.Registration.ProjectStateId == target.ProjectStateId))
                {
                    await LoadProjectReviewSummariesAsync(target.Project).ConfigureAwait(true);
                }
            }
        }
        else if (IsAggregateScope)
        {
            foreach (var target in results.Select(item => item.Target)
                .DistinctBy(item => (item.WorkspaceRoot, item.ProjectStateId)))
            {
                if (scope == CaptureBulkActionScope() && target.WorkspaceRoot is { } root && target.ProjectStateId is { } id)
                {
                    await RefreshCatalogProjectTasksAsync(root, id, target.Project, cancellationToken).ConfigureAwait(true);
                }
            }
        }
        else
        {
            await LoadTaskDataAsync().ConfigureAwait(true);
        }
    }

    private void ShowBulkResults(BulkOperation operation, IReadOnlyList<BulkActionItemResult> results)
    {
        ShowBulkProgress(new(operation, results.Count,
            results.Count(item => item.Outcome == BulkActionOutcome.Succeeded),
            results.Count(item => item.Outcome == BulkActionOutcome.Failed),
            results.Count(item => item.Outcome == BulkActionOutcome.Skipped)));
        BulkDetails = string.Join(Environment.NewLine, results.Where(item => item.Outcome != BulkActionOutcome.Succeeded)
            .Select(item =>
            {
                var outcome = item.Outcome == BulkActionOutcome.Failed ? Localization.Selection.Failed : Localization.Selection.Skipped;
                var explanation = BulkExplanation(operation, item.Reason);
                return $"{ChatProjectName(item.Target.Project)} #{item.Target.Number} · {outcome} · {explanation}";
            }));
        BulkResults = results;
    }

    private void ShowBulkProgress(BulkActionProgress progress)
    {
        BulkProgress = progress;
        var success = progress.Operation is BulkOperation.TaskStartOrQueue
            or BulkOperation.ReviewStart or BulkOperation.IssuePrepareAndQueue
            ? Localization.Selection.Accepted
            : Localization.Selection.Succeeded;
        var processed = progress.Succeeded + progress.Failed + progress.Skipped;
        BulkSummary = $"{BulkLabel(progress.Operation)} · {processed}/{progress.Total} · {progress.Succeeded} {success} · "
            + $"{progress.Failed} {Localization.Selection.Failed} · {progress.Skipped} {Localization.Selection.Skipped}";
    }
}