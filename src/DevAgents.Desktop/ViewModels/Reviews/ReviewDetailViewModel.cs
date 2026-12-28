// -----------------------------------------------------------------------
// <copyright file="ReviewDetailViewModel.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Globalization;

using Avalonia.Threading;

using CommunityToolkit.Mvvm.ComponentModel;

using DevAgents.Application.Contracts.Dtos;
using DevAgents.Application.Contracts.Services;

namespace DevAgents.Desktop.ViewModels;

internal sealed partial class ReviewDetailViewModel : ObservableObject
{
    private readonly IReviewWorkflowService? _workflowService;

    private readonly Action<string> _setStatus;

    private CancellationTokenSource? _loadCts;

    private long _bindGeneration;

    private ProjectObservation? _project;

    private ObservedReview? _source;

    private ManagedReview? _managed;

    private bool _stateLoadedForCurrentTarget;

    public ReviewDetailViewModel(IReviewWorkflowService? workflowService, Action<string> setStatus)
    {
        _workflowService = workflowService;
        _setStatus = setStatus;
        if (_workflowService is null)
        {
            return;
        }

        _workflowService.WorkflowChanged += OnServiceWorkflowChanged;
    }

    private void OnServiceWorkflowChanged(object? sender, ReviewWorkflowChangedEventArgs args)
    {
        Dispatcher.UIThread.Post(() =>
        {
            if (_project is null
                || _source is null
                || _project.Registration.ProjectStateId != args.ProjectStateId
                || _source.PullRequest.Number != args.PullRequestNumber)
            {
                return;
            }

            LiveExecutionStatus = args.Status;
            LiveStageMessage = args.Message ?? "";
            _ = LoadStateAsync();
        });
    }

    [ObservableProperty]
    public partial int SelectedTabIndex { get; set; }

    partial void OnSelectedTabIndexChanged(int value)
    {
        if (value == 1
            && _stateLoadedForCurrentTarget
            && DiffFiles.Count == 0
            && !IsLoadingDiff
            && string.IsNullOrWhiteSpace(DiffUnavailableReason))
        {
            _ = LoadDiffSnapshotAsync();
        }
    }

    [ObservableProperty]
    [NotifyPropertyChangedFor(
        nameof(HasRounds),
        nameof(HasNewCommitsSinceLatestRound),
        nameof(NewCommitsBannerText),
        nameof(LatestHeadShaText),
        nameof(BaseShaText),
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
        nameof(HasIsolatedWorktree))]
    public partial ReviewWorkspaceState? WorkspaceState { get; set; }

    public bool HasRounds
    {
        get
        {
            return WorkspaceState?.Rounds.Count > 0;
        }
    }

    public bool HasNewCommitsSinceLatestRound
    {
        get
        {
            return WorkspaceState?.HasNewCommitsSinceLatestRound ?? false;
        }
    }

    public string NewCommitsBannerText
    {
        get
        {
            if (WorkspaceState is not { HasNewCommitsSinceLatestRound: true, LatestRound: { } latest, })
            {
                return "";
            }

            return string.Create(CultureInfo.InvariantCulture,
                $"New commits pushed since r{latest.RoundNumber} ({ShortSha(latest.HeadSha)} → {ShortSha(WorkspaceState.LatestObservedHeadSha)})");
        }
    }

    public string BaseShaText
    {
        get
        {
            if (CurrentSnapshot is { BaseSha.Length: > 0, } snap)
            {
                return ShortSha(snap.BaseSha);
            }

            return SelectedRound is { BaseSha.Length: > 0, } round
                ? ShortSha(round.BaseSha)
                : "—";
        }
    }

    public string LatestHeadShaText
    {
        get
        {
            var sha = SelectedRound?.HeadSha ?? _source?.PullRequest.HeadSha ?? CurrentSnapshot?.HeadSha;
            return !string.IsNullOrWhiteSpace(sha) ? ShortSha(sha) : "—";
        }
    }

    public void Bind(ProjectObservation? project, ObservedReview? source, ManagedReview? managed, bool workspaceReady = true)
    {
        var sameTarget = _project?.Registration.Identity == project?.Registration.Identity
            && _source?.PullRequest.Id == source?.PullRequest.Id
            && string.Equals(_source?.PullRequest.HeadSha, source?.PullRequest.HeadSha, StringComparison.OrdinalIgnoreCase);

        _project = project;
        _source = source;
        _managed = managed;

        if (sameTarget)
        {
            if (workspaceReady && (!_stateLoadedForCurrentTarget || HasWorkflowError))
            {
                WorkflowError = "";
                _stateLoadedForCurrentTarget = true;
                _ = LoadStateAsync();
            }

            return;
        }

        ResetInternal(clearTabIndex: true);
        if (project is null || source is null || !workspaceReady)
        {
            return;
        }

        _stateLoadedForCurrentTarget = true;
        _ = LoadStateAsync();
    }

    public void Reset()
    {
        _project = null;
        _source = null;
        _managed = null;
        ResetInternal(clearTabIndex: true);
    }

    private void ResetInternal(bool clearTabIndex)
    {
        unchecked
        {
            _bindGeneration++;
        }

        _loadCts?.Cancel();
        _loadCts?.Dispose();
        _loadCts = null;
        _stateLoadedForCurrentTarget = false;

        if (clearTabIndex)
        {
            SelectedTabIndex = 0;
        }

        WorkspaceState = null;
        CurrentSnapshot = null;
        ResetDiff();
        ResetWorkflow();
    }

    private bool TryGetContext(out IReviewWorkflowService service, out ProjectObservation project, out ObservedReview source)
    {
        if (_workflowService is not null && _project is not null && _source is not null)
        {
            service = _workflowService;
            project = _project;
            source = _source;
            return true;
        }

        service = null!;
        project = null!;
        source = null!;
        return false;
    }

    private static string ShortSha(string? sha)
    {
        if (string.IsNullOrWhiteSpace(sha))
        {
            return "—";
        }

        return sha.Length > 8 ? sha[..8] : sha;
    }
}