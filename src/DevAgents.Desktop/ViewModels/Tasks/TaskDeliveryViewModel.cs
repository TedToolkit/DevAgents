// -----------------------------------------------------------------------
// <copyright file="TaskDeliveryViewModel.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Diagnostics;
using System.Globalization;

using Avalonia.Media;
using Avalonia.Media.Immutable;

using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

using DevAgents.Application.Contracts.Dtos;
using DevAgents.Application.Contracts.Services;
using DevAgents.Desktop.Models;
using DevAgents.Desktop.Services;

using Material.Icons;

namespace DevAgents.Desktop.ViewModels;

internal sealed partial class TaskDeliveryViewModel : CodeDiffViewModel
{
    private static readonly ImmutableSolidColorBrush _mergedBadgeBrush = new(Color.Parse("#8250DF"));

    private static readonly ImmutableSolidColorBrush _successBadgeBrush = new(Color.Parse("#1F883D"));

    private static readonly ImmutableSolidColorBrush _dangerBadgeBrush = new(Color.Parse("#CF222E"));

    private static readonly ImmutableSolidColorBrush _warningBadgeBrush = new(Color.Parse("#9A6700"));

    private static readonly ImmutableSolidColorBrush _infoBadgeBrush = new(Color.Parse("#0969DA"));

    private static readonly ImmutableSolidColorBrush _neutralBadgeBrush = new(Color.Parse("#6E7781"));

    private readonly ITaskService? _taskService;

    private readonly TimeProvider _time;

    private readonly Func<string?> _getRoot;

    private readonly Func<ProjectObservation?> _getProject;

    private readonly Func<WorkspaceProjectEntry?> _getSelectedEntry;

    private readonly Func<TaskOverview?> _getSelectedTask;

    private readonly Func<Task> _refreshTasksAsync;

    private int? _loadedTaskId;

    private string? _loadedCommitSha;

    public TaskDeliveryViewModel(
        ITaskService? taskService,
        TimeProvider time,
        Func<string?> getRoot,
        Func<ProjectObservation?> getProject,
        Func<WorkspaceProjectEntry?> getSelectedEntry,
        Func<TaskOverview?> getSelectedTask,
        Func<Task> refreshTasksAsync)
    {
        _taskService = taskService;
        _time = time;
        _getRoot = getRoot;
        _getProject = getProject;
        _getSelectedEntry = getSelectedEntry;
        _getSelectedTask = getSelectedTask;
        _refreshTasksAsync = refreshTasksAsync;
    }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsSummaryMode), nameof(IsDetailsMode), nameof(IsCodeDiffMode))]
    public partial TaskDeliverySubTab ActiveSubTab { get; set; } = TaskDeliverySubTab.Summary;

    public bool IsSummaryMode
    {
        get
        {
            return ActiveSubTab == TaskDeliverySubTab.Summary;
        }
    }

    public bool IsDetailsMode
    {
        get
        {
            return ActiveSubTab == TaskDeliverySubTab.Details;
        }
    }

    public bool IsCodeDiffMode
    {
        get
        {
            return ActiveSubTab == TaskDeliverySubTab.CodeDiff;
        }
    }

    [ObservableProperty]
    public partial Uri? RepositoryUrl { get; set; }

    [ObservableProperty]
    public partial string BranchName { get; set; } = "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasBranchUrl))]
    public partial Uri? BranchUrl { get; set; }

    public bool HasBranchUrl
    {
        get
        {
            return BranchUrl is not null;
        }
    }

    [ObservableProperty]
    public partial string TargetBranchName { get; set; } = "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasTargetBranchUrl))]
    public partial Uri? TargetBranchUrl { get; set; }

    public bool HasTargetBranchUrl
    {
        get
        {
            return TargetBranchUrl is not null;
        }
    }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasPullRequestUrl))]
    public partial Uri? PullRequestUrl { get; set; }

    public bool HasPullRequestUrl
    {
        get
        {
            return PullRequestUrl is not null;
        }
    }

    [ObservableProperty]
    public partial string PullRequestLabel { get; set; } = "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasCommit))]
    public partial string CommitShaFull { get; set; } = "";

    [ObservableProperty]
    public partial string CommitShaShort { get; set; } = "";

    public bool HasCommit
    {
        get
        {
            return !string.IsNullOrWhiteSpace(CommitShaFull);
        }
    }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasCommitUrl))]
    public partial Uri? CommitUrl { get; set; }

    public bool HasCommitUrl
    {
        get
        {
            return CommitUrl is not null;
        }
    }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasCompareUrl))]
    public partial Uri? CompareUrl { get; set; }

    public bool HasCompareUrl
    {
        get
        {
            return CompareUrl is not null;
        }
    }

    [ObservableProperty]
    public partial IBrush DeliveryPhaseBadgeBrush { get; set; } = _neutralBadgeBrush;

    [ObservableProperty]
    public partial MaterialIconKind DeliveryPhaseIcon { get; set; } = MaterialIconKind.SourcePull;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasStatusMessage))]
    public partial string StatusMessageText { get; set; } = "";

    public bool HasStatusMessage
    {
        get
        {
            return !string.IsNullOrWhiteSpace(StatusMessageText);
        }
    }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasTakeaway))]
    public partial string TakeawayText { get; set; } = "";

    public bool HasTakeaway
    {
        get
        {
            return !string.IsNullOrWhiteSpace(TakeawayText);
        }
    }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasSummaryDiffStat))]
    public partial string SummaryDiffFilesText { get; set; } = "";

    public bool HasSummaryDiffStat
    {
        get
        {
            return !string.IsNullOrWhiteSpace(SummaryDiffFilesText);
        }
    }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasSummaryInsertions))]
    public partial string SummaryDiffInsertionsText { get; set; } = "";

    public bool HasSummaryInsertions
    {
        get
        {
            return !string.IsNullOrWhiteSpace(SummaryDiffInsertionsText);
        }
    }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasSummaryDeletions))]
    public partial string SummaryDiffDeletionsText { get; set; } = "";

    public bool HasSummaryDeletions
    {
        get
        {
            return !string.IsNullOrWhiteSpace(SummaryDiffDeletionsText);
        }
    }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasWorkflowStages))]
    public partial IReadOnlyList<TaskWorkflowStageItem> WorkflowStages { get; set; } = [];

    public bool HasWorkflowStages
    {
        get
        {
            return WorkflowStages.Count > 0;
        }
    }

    public void Bind(TaskOverview? taskOverview, DeliveryDetailLevel defaultDetailLevel, bool resetDetailMode)
    {
        var task = taskOverview?.Task;
        var delivery = task?.Delivery;
        BindPreviews(delivery);
        var taskChanged = task?.Id != _loadedTaskId || delivery?.LastCommitSha != _loadedCommitSha;

        if (resetDetailMode)
        {
            ActiveSubTab = defaultDetailLevel == DeliveryDetailLevel.Details
                && delivery?.DeliveryPhase != TaskDeliveryPhases.AWAITING_APPROVAL
                ? TaskDeliverySubTab.Details
                : TaskDeliverySubTab.Summary;
        }

        if (delivery is null || task is null)
        {
            CancelDiffLoading();
            _loadedTaskId = null;
            _loadedCommitSha = null;
            ApplyPhasePresentation("");
            ResetLinks();
            StatusMessageText = "";
            TakeawayText = "";
            BindSummaryDiffStats(0, 0, 0);
            WorkflowStages = [];
            ResetArtifacts();
            ResetDiff();
            return;
        }

        var effectivePhase = !string.IsNullOrWhiteSpace(delivery.DeliveryPhase)
            ? delivery.DeliveryPhase
            : delivery.State ?? "";
        ApplyPhasePresentation(effectivePhase);
        BindLinks(task, delivery);
        BindWorkflowStages(task);

        StatusMessageText = delivery.StatusMessage?.Trim() ?? "";
        if (StatusMessageText == Localization.ProjectSettings.AwaitingApproval)
        {
            StatusMessageText = "";
        }

        var takeaway = delivery.DeliveryTakeaway?.Trim() ?? "";
        TakeawayText = !string.IsNullOrEmpty(takeaway)
            && !string.Equals(takeaway, StatusMessageText, StringComparison.OrdinalIgnoreCase)
            && !(delivery.DeliveryPhase == TaskDeliveryPhases.AWAITING_APPROVAL
                && (takeaway == task.Current.Objective || task.Current.AcceptanceCriteria.Any(item => item.Outcome == takeaway)))
            ? takeaway
            : "";

        BindSummaryDiffStats(
            delivery.DiffFilesChanged ?? 0,
            delivery.DiffInsertions ?? 0,
            delivery.DiffDeletions ?? 0);

        BindArtifacts(delivery.Artifacts);

        if (!taskChanged)
        {
            return;
        }

        CancelDiffLoading();
        _loadedTaskId = task.Id;
        _loadedCommitSha = delivery.LastCommitSha;
        ResetDiff();
        if (!IsCodeDiffMode)
        {
            return;
        }

        _ = LoadDiffSummaryAsync();
    }

    [RelayCommand]
    private void SelectSummaryMode()
    {
        ActiveSubTab = TaskDeliverySubTab.Summary;
    }

    [RelayCommand]
    private void SelectDetailsMode()
    {
        ActiveSubTab = TaskDeliverySubTab.Details;
    }

    [RelayCommand]
    private void SelectCodeDiffMode()
    {
        ActiveSubTab = TaskDeliverySubTab.CodeDiff;
        if (HasDiffFiles || IsLoadingDiff || !string.IsNullOrEmpty(DiffUnavailableReason))
        {
            return;
        }

        _ = LoadDiffSummaryAsync();
    }

    [RelayCommand]
    private static void OpenUrl(Uri? url)
    {
        if (url is null)
        {
            return;
        }

        OpenWithShell(url.AbsoluteUri);
    }

    private void ApplyPhasePresentation(string phase)
    {
        (DeliveryPhaseBadgeBrush, DeliveryPhaseIcon) = phase.Trim().ToUpperInvariant() switch
        {
            "MERGED" => (_mergedBadgeBrush, MaterialIconKind.SourceMerge),
            "READYFORREVIEW" or "OPEN" => (_successBadgeBrush, MaterialIconKind.SourcePull),
            "DELIVEREDDIRECT" or "DELIVEREDLOCAL" or "COMPLETEDINVESTIGATION"
                => (_successBadgeBrush, MaterialIconKind.CheckCircleOutline),
            "CLOSEDUNMERGED" or "CLOSED" or "MERGEBLOCKED"
                => (_dangerBadgeBrush, MaterialIconKind.CloseCircleOutline),
            "AWAITINGAPPROVAL" or "WAITINGFORCHECKS" or "CONFLICTREWORK" or "FUNCTIONALCONFLICTESCALATED"
                => (_warningBadgeBrush, MaterialIconKind.AlertCircleOutline),
            "QUEUEDFORINTEGRATION" or "INTEGRATING"
                => (_infoBadgeBrush, MaterialIconKind.Refresh),
            _ => (_neutralBadgeBrush, MaterialIconKind.SourcePull),
        };
    }

    private void BindLinks(PreparedTask task, TaskDeliveryRecord delivery)
    {
        var entry = _getSelectedEntry();
        RepositoryUrl = WorkspaceNavigationBuilder.GetRepositoryUrl(entry);

        BranchName = delivery.BranchName;
        var branchRemoteDeleted = delivery.RemoteBranchDeleted == true
            || delivery.DeliveryPhase is TaskDeliveryPhases.DELIVERED_DIRECT;
        BranchUrl = branchRemoteDeleted ? null : WorkspaceNavigationBuilder.GetBranchUrl(entry, delivery.BranchName);

        TargetBranchName = task.Current.TargetBranch;
        TargetBranchUrl = WorkspaceNavigationBuilder.GetBranchUrl(entry, task.Current.TargetBranch);

        PullRequestUrl = delivery.PullRequestUrl;
        PullRequestLabel = delivery.PullRequestNumber is { } prNumber
            ? string.Create(CultureInfo.InvariantCulture, $"#{prNumber}")
            : delivery.PullRequestUrl?.AbsoluteUri ?? "";

        CommitShaFull = delivery.LastCommitSha ?? "";
        CommitShaShort = CommitShaFull.Length > 8 ? CommitShaFull[..8] : CommitShaFull;
        CommitUrl = WorkspaceNavigationBuilder.GetCommitUrl(entry, delivery.LastCommitSha);
        CompareUrl = WorkspaceNavigationBuilder.GetCompareUrl(entry, delivery.BaseCommitSha, delivery.LastCommitSha);
    }

    private void ResetLinks()
    {
        RepositoryUrl = null;
        BranchName = "";
        BranchUrl = null;
        TargetBranchName = "";
        TargetBranchUrl = null;
        PullRequestUrl = null;
        PullRequestLabel = "";
        CommitShaFull = "";
        CommitShaShort = "";
        CommitUrl = null;
        CompareUrl = null;
    }

    private void BindWorkflowStages(PreparedTask task)
    {
        var revision = task.WorkflowRevisions?.LastOrDefault(r => r.DefinitionRevision == task.Current.Revision)
            ?? (task.WorkflowRevisions is { Count: > 0, } revisions ? revisions[^1] : null);
        if (revision is null)
        {
            WorkflowStages = [];
            return;
        }

        var ordered = new List<TaskWorkflowStageItem>();
        var before = revision.Stages.TakeWhile(s => s.Kind is not
            (TaskWorkflowStageKind.Verification or TaskWorkflowStageKind.Review or TaskWorkflowStageKind.Delivery)).ToArray();
        foreach (var stage in before)
        {
            ordered.Add(new(stage, profile: revision.Profile));
        }

        foreach (var slice in revision.Slices)
        {
            var sliceProfile = slice.Profile ?? revision.Profile;
            foreach (var stage in slice.Stages)
            {
                ordered.Add(new(stage, profile: sliceProfile, sliceContext: slice.Title));
            }
        }

        foreach (var stage in revision.Stages.Skip(before.Length))
        {
            ordered.Add(new(stage, profile: revision.Profile));
        }

        var withAttempts = ordered.Where(item => item.HasAttempts).ToArray();
        WorkflowStages = withAttempts.Length > 0 ? withAttempts : ordered;
    }

    private void BindSummaryDiffStats(int filesChanged, int insertions, int deletions)
    {
        if (filesChanged <= 0)
        {
            SummaryDiffFilesText = "";
            SummaryDiffInsertionsText = "";
            SummaryDiffDeletionsText = "";
            return;
        }

        SummaryDiffFilesText = string.Create(CultureInfo.InvariantCulture, $"{filesChanged} file(s)");
        SummaryDiffInsertionsText = insertions > 0 ? string.Create(CultureInfo.InvariantCulture, $"+{insertions}") : "";
        SummaryDiffDeletionsText = deletions > 0 ? string.Create(CultureInfo.InvariantCulture, $"-{deletions}") : "";
    }

    private bool TryGetActiveTaskContext(
        out ITaskService taskService,
        out string root,
        out ProjectRegistration registration,
        out PreparedTask task)
    {
        if (_taskService is { } service
            && _getRoot() is { } rootDir
            && _getProject()?.Registration is { } reg
            && _getSelectedTask()?.Task is { } activeTask)
        {
            taskService = service;
            root = rootDir;
            registration = reg;
            task = activeTask;
            return true;
        }

        taskService = null!;
        root = "";
        registration = null!;
        task = null!;
        return false;
    }

    private static void OpenWithShell(string path)
    {
        using var process = Process.Start(new ProcessStartInfo(path) { UseShellExecute = true, });
    }
}