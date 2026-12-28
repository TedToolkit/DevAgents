// -----------------------------------------------------------------------
// <copyright file="ReviewDetailViewModel.Workflow.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Collections.ObjectModel;
using System.Globalization;

using Avalonia.Media;

using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

using DevAgents.Application.Contracts.Dtos;
using DevAgents.Desktop.Services;

using Material.Icons;

namespace DevAgents.Desktop.ViewModels;

internal sealed partial class ReviewDetailViewModel
{
    public ObservableCollection<ReviewRoundListItem> Rounds { get; } = [];

    public ObservableCollection<ReviewFindingTriageItem> TriageFindings { get; } = [];

    public ObservableCollection<ReviewThreadTriageItem> TriageThreads { get; } = [];

    public ObservableCollection<string> MissingItems { get; } = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(
        nameof(HasSelectedRound),
        nameof(IsViewingHistoricalRound),
        nameof(CanEditSelectedRound),
        nameof(CanRunAiReview),
        nameof(CanPublishSelectedRound),
        nameof(SelectedRoundLabel),
        nameof(StageSyncCompleted),
        nameof(StageAiCompleted),
        nameof(StageTriageCompleted),
        nameof(StagePublishedCompleted),
        nameof(SelectedRoundDiagnostic),
        nameof(HasSelectedRoundDiagnostic),
        nameof(PublicationReceiptSummary),
        nameof(HasPublicationReceipt),
        nameof(HasIsolatedWorktree),
        nameof(ShowEmptyFindingsState))]
    public partial ReviewRound? SelectedRound { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(
        nameof(ExecutionStatus),
        nameof(ExecutionStatusText),
        nameof(ExecutionStatusDescription),
        nameof(ExecutionStatusIcon),
        nameof(ExecutionStatusBrush),
        nameof(PrimaryActionText),
        nameof(PrimaryActionIcon),
        nameof(PrimaryActionBrush),
        nameof(CanRunPrimaryAction),
        nameof(CanCancelReview),
        nameof(IsExecutionActive),
        nameof(ShowEmptyFindingsState))]
    public partial ReviewExecutionStatus? LiveExecutionStatus { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasLiveStageMessage))]
    public partial string LiveStageMessage { get; set; } = "";

    public bool HasLiveStageMessage
    {
        get
        {
            return !string.IsNullOrWhiteSpace(LiveStageMessage);
        }
    }

    public ReviewExecutionStatus ExecutionStatus
    {
        get
        {
            return LiveExecutionStatus ?? WorkspaceState?.ExecutionStatus ?? ReviewExecutionStatus.Idle;
        }
    }

    public string ExecutionStatusText
    {
        get
        {
            return ReviewStatusPresentation.Text(ExecutionStatus);
        }
    }

    public string ExecutionStatusDescription
    {
        get
        {
            return ReviewStatusPresentation.Description(ExecutionStatus);
        }
    }

    public MaterialIconKind ExecutionStatusIcon
    {
        get
        {
            return ReviewStatusPresentation.Icon(ExecutionStatus);
        }
    }

    public IBrush ExecutionStatusBrush
    {
        get
        {
            return ReviewStatusPresentation.Brush(ExecutionStatus);
        }
    }

    public string PrimaryActionText
    {
        get
        {
            return ReviewStatusPresentation.PrimaryActionText(ExecutionStatus);
        }
    }

    public MaterialIconKind PrimaryActionIcon
    {
        get
        {
            return ReviewStatusPresentation.PrimaryActionIcon(ExecutionStatus);
        }
    }

    public IBrush PrimaryActionBrush
    {
        get
        {
            return ReviewStatusPresentation.PrimaryActionBrush(ExecutionStatus);
        }
    }

    public bool CanRunPrimaryAction
    {
        get
        {
            return ReviewStatusPresentation.CanRunPrimary(ExecutionStatus) && !IsBusy;
        }
    }

    public bool CanCancelReview
    {
        get
        {
            return ReviewStatusPresentation.CanCancel(ExecutionStatus) && !IsBusy;
        }
    }

    public bool IsExecutionActive
    {
        get
        {
            return IsBusy || ExecutionStatus is ReviewExecutionStatus.Queued
                or ReviewExecutionStatus.Running
                or ReviewExecutionStatus.Publishing;
        }
    }

    public bool ShowEmptyFindingsState
    {
        get
        {
            return !HasSelectedRound && !IsExecutionActive;
        }
    }

    public bool HasIsolatedWorktree
    {
        get
        {
            return !string.IsNullOrWhiteSpace(SelectedRound?.WorktreePath)
                || !string.IsNullOrWhiteSpace(WorkspaceState?.LatestRound?.WorktreePath);
        }
    }

    [ObservableProperty]
    [NotifyPropertyChangedFor(
        nameof(CanEditSelectedRound),
        nameof(CanRunAiReview),
        nameof(CanPublishSelectedRound),
        nameof(CanRunPrimaryAction),
        nameof(CanCancelReview),
        nameof(IsExecutionActive),
        nameof(ShowEmptyFindingsState))]
    public partial bool IsBusy { get; set; }

    [ObservableProperty]
    public partial string BusyMessage { get; set; } = "";

    [ObservableProperty]
    public partial string TriageSummary { get; set; } = "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(
        nameof(IsVerdictComment),
        nameof(IsVerdictRequestChanges),
        nameof(IsVerdictApprove))]
    public partial ReviewVerdict SelectedVerdict { get; set; } = ReviewVerdict.Comment;

    [ObservableProperty]
    public partial bool IsStaleHeadWarningVisible { get; set; }

    [ObservableProperty]
    public partial string StaleHeadMessage { get; set; } = "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasWorkflowError))]
    public partial string WorkflowError { get; set; } = "";

    public bool HasWorkflowError
    {
        get
        {
            return !string.IsNullOrWhiteSpace(WorkflowError);
        }
    }

    public bool HasSelectedRound
    {
        get
        {
            return SelectedRound is not null;
        }
    }

    public bool IsViewingHistoricalRound
    {
        get
        {
            return SelectedRound is { } round
                && WorkspaceState?.LatestRound is { } latest
                && round.RoundNumber != latest.RoundNumber;
        }
    }

    public bool CanEditSelectedRound
    {
        get
        {
            return !IsBusy
                && SelectedRound is { } round
                && round.Stage != ReviewRoundStage.Published
                && !IsViewingHistoricalRound;
        }
    }

    public bool CanRunAiReview
    {
        get
        {
            return !IsBusy
                && SelectedRound is { } round
                && round.Stage is ReviewRoundStage.Synced or ReviewRoundStage.Failed or ReviewRoundStage.Triage
                && !IsViewingHistoricalRound;
        }
    }

    public bool CanPublishSelectedRound
    {
        get
        {
            return !IsBusy
                && SelectedRound is { } round
                && round.Stage is ReviewRoundStage.Triage or ReviewRoundStage.Synced
                && !IsViewingHistoricalRound;
        }
    }

    public string SelectedRoundLabel
    {
        get
        {
            return SelectedRound is { } round
                ? string.Create(CultureInfo.InvariantCulture, $"r{round.RoundNumber} · {round.Stage}")
                : "No review round yet";
        }
    }

    public bool StageSyncCompleted
    {
        get
        {
            return SelectedRound is not null;
        }
    }

    public bool StageAiCompleted
    {
        get
        {
            return SelectedRound is { Stage: ReviewRoundStage.Triage or ReviewRoundStage.Publishing or ReviewRoundStage.Published, };
        }
    }

    public bool StageTriageCompleted
    {
        get
        {
            return SelectedRound is { Stage: ReviewRoundStage.Published, };
        }
    }

    public bool StagePublishedCompleted
    {
        get
        {
            return SelectedRound is { Stage: ReviewRoundStage.Published, Receipt: not null, };
        }
    }

    public string SelectedRoundDiagnostic
    {
        get
        {
            return SelectedRound?.Diagnostic ?? "";
        }
    }

    public bool HasSelectedRoundDiagnostic
    {
        get
        {
            return !string.IsNullOrWhiteSpace(SelectedRound?.Diagnostic);
        }
    }

    public string PublicationReceiptSummary
    {
        get
        {
            if (SelectedRound?.Receipt is not { } receipt)
            {
                return "";
            }

            var text = string.Create(CultureInfo.InvariantCulture,
                $"Published {receipt.Verdict} at {ShortSha(receipt.PublishedHeadSha)} · {receipt.PublishedFindingCount} comment(s), {receipt.FallbackGeneralCount} general fallback(s), {receipt.ResolvedThreadCount} thread(s) resolved.");
            if (receipt.FailedThreadResolutions.Count > 0)
            {
                text = $"{text} ({receipt.FailedThreadResolutions.Count} thread resolution(s) failed)";
            }

            return text;
        }
    }

    public bool HasPublicationReceipt
    {
        get
        {
            return SelectedRound?.Receipt is not null;
        }
    }

    public bool IsVerdictComment
    {
        get
        {
            return SelectedVerdict == ReviewVerdict.Comment;
        }
    }

    public bool IsVerdictRequestChanges
    {
        get
        {
            return SelectedVerdict == ReviewVerdict.RequestChanges;
        }
    }

    public bool IsVerdictApprove
    {
        get
        {
            return SelectedVerdict == ReviewVerdict.Approve;
        }
    }

    public bool HasTriageFindings
    {
        get
        {
            return TriageFindings.Count > 0;
        }
    }

    public bool HasTriageThreads
    {
        get
        {
            return TriageThreads.Count > 0;
        }
    }

    public bool HasMissingItems
    {
        get
        {
            return MissingItems.Count > 0;
        }
    }

    public string AiSummaryText
    {
        get
        {
            return SelectedRound?.AiSummary?.Trim() ?? "";
        }
    }

    public bool HasAiSummary
    {
        get
        {
            return !string.IsNullOrWhiteSpace(SelectedRound?.AiSummary);
        }
    }

    public string AssessmentCountsText
    {
        get
        {
            return string.Create(
                CultureInfo.InvariantCulture,
                $"{TriageFindings.Count} finding(s) · {MissingItems.Count} missing · {TriageThreads.Count} thread(s)");
        }
    }

    public string PublishSelectionSummary
    {
        get
        {
            var findings = TriageFindings.Count(f => f.IsSelected && !f.IsDismissed);
            var threads = TriageThreads.Count(t => t.SelectedToResolve);
            return string.Create(CultureInfo.InvariantCulture, $"{findings} finding(s) · {threads} thread(s) to resolve");
        }
    }

    [RelayCommand]
    private void SelectVerdict(ReviewVerdict verdict)
    {
        if (!CanEditSelectedRound)
        {
            return;
        }

        SelectedVerdict = verdict;
    }

    [RelayCommand]
    private void SelectRound(ReviewRoundListItem? item)
    {
        if (item is null)
        {
            return;
        }

        SelectRoundNumber(item.RoundNumber);
    }

    [RelayCommand]
    private async Task SyncSnapshotAsync()
    {
        if (!TryGetContext(out var service, out var project, out var source) || IsBusy)
        {
            return;
        }

        IsBusy = true;
        BusyMessage = "Syncing PR/MR snapshot...";
        WorkflowError = "";
        IsStaleHeadWarningVisible = false;

        try
        {
            _loadCts ??= new();
            var (state, snapshot, round) = await service.SyncSnapshotRoundAsync(
                project.Registration.Identity, source.PullRequest, _loadCts.Token).ConfigureAwait(true);

            ApplyWorkspaceState(state, selectRoundNumber: round.RoundNumber);
            ApplySnapshotToDiff(snapshot);
            _setStatus($"Synced r{round.RoundNumber} ({snapshot.Files.Count} file(s), {snapshot.Threads.Count} thread(s)).");
        }
        catch (OperationCanceledException)
        {
            // Ignore cancellation.
        }
        catch (Exception ex) when (ex is InvalidOperationException or HttpRequestException or NotSupportedException)
        {
            WorkflowError = ex.Message;
        }
        finally
        {
            IsBusy = false;
            BusyMessage = "";
        }
    }

    [RelayCommand]
    private async Task RunAiReviewAsync()
    {
        if (!TryGetContext(out var service, out var project, out var source) || IsBusy)
        {
            return;
        }

        var roundNumber = SelectedRound?.RoundNumber ?? 0;
        if (roundNumber <= 0)
        {
            await SyncSnapshotAsync().ConfigureAwait(true);
            roundNumber = SelectedRound?.RoundNumber ?? 0;
            if (roundNumber <= 0)
            {
                return;
            }
        }

        IsBusy = true;
        BusyMessage = string.Create(CultureInfo.InvariantCulture, $"Running AI Review for r{roundNumber}...");
        WorkflowError = "";

        try
        {
            _loadCts ??= new();
            var state = await service.RunAiReviewAsync(
                project.Registration.Identity, source.PullRequest, roundNumber, _loadCts.Token).ConfigureAwait(true);

            ApplyWorkspaceState(state, selectRoundNumber: roundNumber);
            ProjectAnnotationsOntoDiff();
            _setStatus($"AI Review finished for r{roundNumber}.");
        }
        catch (OperationCanceledException)
        {
            // Ignore cancellation.
        }
        catch (Exception ex) when (ex is InvalidOperationException or InvalidDataException or HttpRequestException or NotSupportedException)
        {
            WorkflowError = ex.Message;
        }
        finally
        {
            IsBusy = false;
            BusyMessage = "";
        }
    }

    [RelayCommand]
    private Task ApplyPrimaryActionAsync()
    {
        return ExecutionStatus is ReviewExecutionStatus.Queued or ReviewExecutionStatus.Running
            ? PauseReviewAsync()
            : StartReviewAsync();
    }

    [RelayCommand]
    private async Task StartReviewAsync()
    {
        if (!TryGetContext(out var service, out var project, out var source))
        {
            return;
        }

        WorkflowError = "";
        IsStaleHeadWarningVisible = false;
        try
        {
            _loadCts ??= new();
            var state = await service.StartReviewAsync(
                project.Registration.Identity, source.PullRequest, _loadCts.Token).ConfigureAwait(true);
            LiveExecutionStatus = state.ExecutionStatus;
            ApplyWorkspaceState(state, selectRoundNumber: state.LatestRound?.RoundNumber);
            _setStatus("Started review.");
        }
        catch (OperationCanceledException)
        {
            // Ignore cancellation.
        }
        catch (Exception ex) when (ex is InvalidOperationException or HttpRequestException or NotSupportedException)
        {
            WorkflowError = ex.Message;
        }
    }

    [RelayCommand]
    private async Task PauseReviewAsync()
    {
        if (!TryGetContext(out var service, out var project, out var source))
        {
            return;
        }

        WorkflowError = "";
        try
        {
            _loadCts ??= new();
            var state = await service.PauseReviewAsync(
                project.Registration.Identity, source.PullRequest, _loadCts.Token).ConfigureAwait(true);
            LiveExecutionStatus = state.ExecutionStatus;
            ApplyWorkspaceState(state, selectRoundNumber: state.LatestRound?.RoundNumber);
            _setStatus("Paused review.");
        }
        catch (OperationCanceledException)
        {
            // Ignore cancellation.
        }
        catch (Exception ex) when (ex is InvalidOperationException or NotSupportedException)
        {
            WorkflowError = ex.Message;
        }
    }

    [RelayCommand]
    private async Task CancelReviewAsync()
    {
        if (!TryGetContext(out var service, out var project, out var source))
        {
            return;
        }

        WorkflowError = "";
        try
        {
            _loadCts ??= new();
            var state = await service.CancelReviewAsync(
                project.Registration.Identity, source.PullRequest, _loadCts.Token).ConfigureAwait(true);
            LiveExecutionStatus = state.ExecutionStatus;
            ApplyWorkspaceState(state, selectRoundNumber: state.LatestRound?.RoundNumber);
            _setStatus("Cancelled review.");
        }
        catch (OperationCanceledException)
        {
            // Ignore cancellation.
        }
        catch (Exception ex) when (ex is InvalidOperationException or NotSupportedException)
        {
            WorkflowError = ex.Message;
        }
    }

    [RelayCommand]
    private Task ReReviewAsync()
    {
        return StartReviewAsync();
    }

    [RelayCommand]
    private async Task SaveTriageAsync()
    {
        if (!TryGetContext(out var service, out var project, out var source)
            || SelectedRound is not { } round
            || !CanEditSelectedRound)
        {
            return;
        }

        IsBusy = true;
        BusyMessage = "Saving triage edits...";
        WorkflowError = "";

        try
        {
            var update = BuildTriageUpdate(round.RoundNumber);
            _loadCts ??= new();
            var state = await service.SaveTriageAsync(
                project.Registration.Identity, source.PullRequest, update, _loadCts.Token).ConfigureAwait(true);

            ApplyWorkspaceState(state, selectRoundNumber: round.RoundNumber);
            ProjectAnnotationsOntoDiff();
            _setStatus($"Saved triage for r{round.RoundNumber}.");
        }
        catch (Exception ex) when (ex is InvalidOperationException or IOException)
        {
            WorkflowError = ex.Message;
        }
        finally
        {
            IsBusy = false;
            BusyMessage = "";
        }
    }

    [RelayCommand]
    private Task PublishReviewAsync()
    {
        return PublishInternalAsync(allowForceWhenHeadChanged: false);
    }

    [RelayCommand]
    private Task ForcePublishAfterStaleHeadAsync()
    {
        return PublishInternalAsync(allowForceWhenHeadChanged: true);
    }

    [RelayCommand]
    private void DismissStaleHeadWarning()
    {
        IsStaleHeadWarningVisible = false;
        StaleHeadMessage = "";
    }

    private async Task PublishInternalAsync(bool allowForceWhenHeadChanged)
    {
        if (!TryGetContext(out var service, out var project, out var source)
            || SelectedRound is not { } round
            || !CanPublishSelectedRound)
        {
            return;
        }

        IsBusy = true;
        BusyMessage = "Publishing review and resolving threads...";
        WorkflowError = "";

        try
        {
            var findings = TriageFindings.Select(f => f.ToInput()).ToArray();
            var threadIds = TriageThreads.Where(t => t.SelectedToResolve).Select(t => t.ThreadId).ToArray();
            var request = new ReviewPublishRequest(
                round.RoundNumber,
                round.HeadSha,
                TriageSummary,
                SelectedVerdict,
                findings,
                threadIds,
                allowForceWhenHeadChanged);

            _loadCts ??= new();
            var result = await service.PublishAndResolveAsync(
                project.Registration.Identity, source.PullRequest, request, _loadCts.Token).ConfigureAwait(true);

            if (result.IsStaleHead)
            {
                IsStaleHeadWarningVisible = true;
                StaleHeadMessage = result.Message;
                var refreshed = await service.ReadStateAsync(
                    project.Registration.Identity, source.PullRequest, _loadCts.Token).ConfigureAwait(true);
                ApplyWorkspaceState(refreshed, selectRoundNumber: round.RoundNumber);
                return;
            }

            IsStaleHeadWarningVisible = false;
            StaleHeadMessage = "";
            var updatedState = await service.ReadStateAsync(
                project.Registration.Identity, source.PullRequest, _loadCts.Token).ConfigureAwait(true);
            ApplyWorkspaceState(updatedState, selectRoundNumber: round.RoundNumber);
            ProjectAnnotationsOntoDiff();
            _setStatus(result.Message);
        }
        catch (OperationCanceledException)
        {
            // Ignore cancellation.
        }
        catch (Exception ex) when (ex is InvalidOperationException or HttpRequestException or NotSupportedException)
        {
            WorkflowError = ex.Message;
        }
        finally
        {
            IsBusy = false;
            BusyMessage = "";
        }
    }

    private async Task LoadStateAsync()
    {
        if (!TryGetContext(out var service, out var project, out var source))
        {
            return;
        }

        var generation = _bindGeneration;
        try
        {
            _loadCts ??= new();
            var state = await service.ReadStateAsync(
                project.Registration.Identity, source.PullRequest, _loadCts.Token).ConfigureAwait(true);
            if (generation != _bindGeneration)
            {
                return;
            }

            ApplyWorkspaceState(state);
        }
        catch (OperationCanceledException)
        {
            // Ignore cancellation.
        }
        catch (Exception ex) when (ex is InvalidOperationException or IOException)
        {
            if (generation == _bindGeneration)
            {
                WorkflowError = ex.Message;
            }
        }
    }

    private void ApplyWorkspaceState(ReviewWorkspaceState state, int? selectRoundNumber = null)
    {
        WorkspaceState = state;
        LiveExecutionStatus = state.ExecutionStatus;
        var targetNumber = selectRoundNumber ?? state.LatestRound?.RoundNumber ?? 0;
        SelectRoundNumber(targetNumber);
    }

    private void SelectRoundNumber(int roundNumber)
    {
        var rounds = WorkspaceState?.Rounds ?? [];
        var selected = rounds.FirstOrDefault(r => r.RoundNumber == roundNumber)
            ?? (rounds.Count > 0 ? rounds[^1] : null);
        SelectedRound = selected;

        var roundList = rounds.Select(r => new ReviewRoundListItem(r, selected?.RoundNumber == r.RoundNumber)).ToArray();
        WorkspaceNavigationBuilder.Reconcile(Rounds, roundList);

        RebuildTriageItems();
        ProjectAnnotationsOntoDiff();
    }

    private void RebuildTriageItems()
    {
        TriageFindings.Clear();
        TriageThreads.Clear();
        MissingItems.Clear();

        if (SelectedRound is not { } round)
        {
            TriageSummary = "";
            SelectedVerdict = ReviewVerdict.Comment;
            NotifyAssessmentProperties();
            return;
        }

        TriageSummary = string.IsNullOrWhiteSpace(round.TriageSummary) ? round.AiSummary : round.TriageSummary;
        SelectedVerdict = round.SelectedVerdict;

        foreach (var finding in round.Findings)
        {
            TriageFindings.Add(new ReviewFindingTriageItem(finding, NotifyPublishSelectionChanged));
        }

        if (round.MissingItems is { Count: > 0, })
        {
            foreach (var item in round.MissingItems)
            {
                MissingItems.Add(item);
            }
        }

        var evalById = round.ThreadEvaluations.ToDictionary(e => e.ThreadId, StringComparer.Ordinal);
        foreach (var thread in round.ThreadsSnapshot.Where(t => t.State == ReviewThreadState.Open))
        {
            evalById.TryGetValue(thread.ThreadId, out var eval);
            TriageThreads.Add(new ReviewThreadTriageItem(thread, eval, NotifyPublishSelectionChanged));
        }

        NotifyAssessmentProperties();
    }

    private void NotifyAssessmentProperties()
    {
        OnPropertyChanged(nameof(HasTriageFindings));
        OnPropertyChanged(nameof(HasTriageThreads));
        OnPropertyChanged(nameof(HasMissingItems));
        OnPropertyChanged(nameof(HasAiSummary));
        OnPropertyChanged(nameof(AiSummaryText));
        OnPropertyChanged(nameof(AssessmentCountsText));
        OnPropertyChanged(nameof(PublishSelectionSummary));
    }

    private void NotifyPublishSelectionChanged()
    {
        OnPropertyChanged(nameof(PublishSelectionSummary));
    }

    private ReviewTriageUpdate BuildTriageUpdate(int roundNumber)
    {
        var findings = TriageFindings.Select(f => f.ToInput()).ToArray();
        var threads = TriageThreads.ToDictionary(t => t.ThreadId, t => t.SelectedToResolve, StringComparer.Ordinal);
        return new(roundNumber, TriageSummary, SelectedVerdict, findings, threads);
    }

    private void ResetWorkflow()
    {
        Rounds.Clear();
        TriageFindings.Clear();
        TriageThreads.Clear();
        MissingItems.Clear();
        SelectedRound = null;
        LiveExecutionStatus = null;
        LiveStageMessage = "";
        TriageSummary = "";
        SelectedVerdict = ReviewVerdict.Comment;
        IsBusy = false;
        BusyMessage = "";
        IsStaleHeadWarningVisible = false;
        StaleHeadMessage = "";
        WorkflowError = "";
        NotifyAssessmentProperties();
    }
}