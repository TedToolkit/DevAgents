// -----------------------------------------------------------------------
// <copyright file="TaskDeliveryViewModel.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Globalization;
using System.Text.RegularExpressions;

using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

using DevAgents.Application.Contracts.Dtos;
using DevAgents.Application.Contracts.Services;
using DevAgents.Desktop.Models;
using DevAgents.Desktop.Services;

namespace DevAgents.Desktop.ViewModels;

internal sealed partial class TaskDeliveryViewModel : ObservableObject
{
    private const int DIFF_FILE_BATCH_SIZE = 20;

    private static readonly SemaphoreSlim _fileDiffSemaphore = new(3, 3);

    private static readonly Regex _hunkHeaderRegex = new(
        @"@@ -(\d+)(?:,\d+)? \+(\d+)(?:,\d+)? @@",
        RegexOptions.CultureInvariant | RegexOptions.Compiled);

    private readonly ITaskService? _taskService;

    private readonly TimeProvider _time;

    private readonly Func<string?> _getRoot;

    private readonly Func<ProjectObservation?> _getProject;

    private readonly Func<WorkspaceProjectEntry?> _getSelectedEntry;

    private readonly Func<TaskOverview?> _getSelectedTask;

    private readonly Func<Task> _refreshTasksAsync;

    private CancellationTokenSource? _diffCts;

    private int? _loadedTaskId;

    private string? _loadedCommitSha;

    private int _diffLoadGeneration;

    private int _filterGeneration;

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
    [NotifyPropertyChangedFor(nameof(CanOpenWorktreeFolder))]
    public partial string WorktreePath { get; set; } = "";

    public bool CanOpenWorktreeFolder
    {
        get
        {
            return !string.IsNullOrWhiteSpace(WorktreePath) && Directory.Exists(WorktreePath);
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
    [NotifyPropertyChangedFor(nameof(HasDiffStat))]
    public partial string DiffStatText { get; set; } = "";

    public bool HasDiffStat
    {
        get
        {
            return !string.IsNullOrWhiteSpace(DiffStatText);
        }
    }

    [ObservableProperty]
    public partial bool HasArtifacts { get; set; }

    [ObservableProperty]
    public partial bool IsArtifactsCleaned { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(PinButtonText))]
    public partial bool IsPinned { get; set; }

    public string PinButtonText
    {
        get
        {
            return IsPinned ? Localization.Tasks.DeliveryUnpin : Localization.Tasks.DeliveryPin;
        }
    }

    [ObservableProperty]
    public partial bool IsReviewed { get; set; }

    [ObservableProperty]
    public partial bool CanMarkReviewed { get; set; }

    [ObservableProperty]
    public partial bool CanCleanArtifacts { get; set; }

    [ObservableProperty]
    public partial bool CanOpenArtifactsFolder { get; set; }

    [ObservableProperty]
    public partial string ArtifactBadgeText { get; set; } = "";

    [ObservableProperty]
    public partial string ArtifactLifecycleText { get; set; } = "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasStagingWarning))]
    public partial string StagingWarning { get; set; } = "";

    public bool HasStagingWarning
    {
        get
        {
            return !string.IsNullOrWhiteSpace(StagingWarning);
        }
    }

    [ObservableProperty]
    public partial IReadOnlyList<TaskDeliveryArtifactGroupItem> ArtifactGroups { get; set; } = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasCleanedManifest))]
    public partial IReadOnlyList<TaskDeliveryArtifactItem> CleanedManifestEntries { get; set; } = [];

    public bool HasCleanedManifest
    {
        get
        {
            return IsArtifactsCleaned && CleanedManifestEntries.Count > 0;
        }
    }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasDiffFiles), nameof(HasMultipleDiffFiles), nameof(ViewedProgressText))]
    public partial IReadOnlyList<TaskDeliveryDiffFileItem> DiffFiles { get; set; } = [];

    public ObservableCollection<TaskDeliveryDiffFileItem> FilteredDiffFiles { get; } = [];

    public bool HasDiffFiles
    {
        get
        {
            return DiffFiles.Count > 0;
        }
    }

    public bool HasMultipleDiffFiles
    {
        get
        {
            return DiffFiles.Count > 1;
        }
    }

    [ObservableProperty]
    public partial string DiffFilterText { get; set; } = "";

    partial void OnDiffFilterTextChanged(string value)
    {
        ApplyDiffFilter();
    }

    [ObservableProperty]
    public partial string TotalInsertionsText { get; set; } = "";

    [ObservableProperty]
    public partial string TotalDeletionsText { get; set; } = "";

    [ObservableProperty]
    public partial string DiffSummaryFilesText { get; set; } = "";

    public string ViewedProgressText
    {
        get
        {
            if (DiffFiles.Count == 0)
            {
                return "";
            }

            var viewed = DiffFiles.Count(f => f.IsViewed);
            return string.Create(CultureInfo.InvariantCulture, $"{viewed} / {DiffFiles.Count} {Localization.Tasks.DeliveryViewed}");
        }
    }

    [ObservableProperty]
    public partial bool IsLoadingDiff { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasDiffUnavailableReason))]
    public partial string DiffUnavailableReason { get; set; } = "";

    public bool HasDiffUnavailableReason
    {
        get
        {
            return !string.IsNullOrWhiteSpace(DiffUnavailableReason);
        }
    }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasWorkflowStages), nameof(WorkflowStageCountText))]
    public partial IReadOnlyList<TaskWorkflowStageItem> WorkflowStages { get; set; } = [];

    public bool HasWorkflowStages
    {
        get
        {
            return WorkflowStages.Count > 0;
        }
    }

    public string WorkflowStageCountText
    {
        get
        {
            return WorkflowStages.Count > 0
                ? string.Create(CultureInfo.InvariantCulture, $"{WorkflowStages.Count}")
                : "";
        }
    }

    [ObservableProperty]
    public partial bool IsActionBusy { get; set; }

    public void Bind(TaskOverview? taskOverview, DeliveryDetailLevel defaultDetailLevel, bool resetDetailMode)
    {
        var task = taskOverview?.Task;
        var delivery = task?.Delivery;
        var taskChanged = task?.Id != _loadedTaskId || delivery?.LastCommitSha != _loadedCommitSha;

        if (resetDetailMode)
        {
            ActiveSubTab = defaultDetailLevel == DeliveryDetailLevel.Details
                ? TaskDeliverySubTab.Details
                : TaskDeliverySubTab.Summary;
        }

        if (delivery is null || task is null)
        {
            CancelDiffLoading();
            _loadedTaskId = null;
            _loadedCommitSha = null;
            ResetLinks();
            TakeawayText = "";
            DiffStatText = "";
            WorkflowStages = [];
            ResetArtifacts();
            ResetDiff();
            return;
        }

        BindLinks(task, delivery);
        BindWorkflowStages(task);

        TakeawayText = string.IsNullOrWhiteSpace(delivery.DeliveryTakeaway)
            ? (delivery.StatusMessage ?? "")
            : delivery.DeliveryTakeaway;

        DiffStatText = delivery.DiffFilesChanged is > 0
            ? string.Create(CultureInfo.InvariantCulture,
                $"{delivery.DiffFilesChanged} file(s) · +{delivery.DiffInsertions ?? 0} / -{delivery.DiffDeletions ?? 0}")
            : "";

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

    [RelayCommand]
    private void OpenWorktreeFolder()
    {
        if (!CanOpenWorktreeFolder)
        {
            return;
        }

        OpenWithShell(WorktreePath);
    }

    [RelayCommand]
    private static void OpenLocalDiffFile(TaskDeliveryDiffFileItem? item)
    {
        if (item?.CanOpenLocalFile != true || string.IsNullOrWhiteSpace(item.LocalFilePath))
        {
            return;
        }

        OpenWithShell(item.LocalFilePath);
    }

    [RelayCommand]
    private void ExpandAllDiffFiles()
    {
        foreach (var file in FilteredDiffFiles)
        {
            file.IsExpanded = true;
        }
    }

    [RelayCommand]
    private void CollapseAllDiffFiles()
    {
        foreach (var file in FilteredDiffFiles)
        {
            file.IsExpanded = false;
        }
    }

    [RelayCommand]
    private static void JumpToDiffFile(TaskDeliveryDiffFileItem? item)
    {
        if (item is null)
        {
            return;
        }

        item.IsExpanded = true;
    }

    [RelayCommand]
    private Task LoadFullFileDiffAsync(TaskDeliveryDiffFileItem? item)
    {
        return item is null ? Task.CompletedTask : LoadFileDiffAsync(item, loadFull: true);
    }

    [RelayCommand]
    private async Task MarkReviewedAsync()
    {
        if (_taskService is null || IsActionBusy || _getRoot() is not { } root
            || _getProject()?.Registration.Identity is not { } project
            || _getSelectedTask()?.Task is not { } task)
        {
            return;
        }

        IsActionBusy = true;
        try
        {
            var updated = await _taskService.MarkDeliveryReviewedAsync(
                root, _getProject()!.Registration.ProjectStateId, project, task.Id, CancellationToken.None)
                .ConfigureAwait(true);
            if (updated?.Delivery is not null)
            {
                BindArtifacts(updated.Delivery.Artifacts);
            }

            await _refreshTasksAsync().ConfigureAwait(true);
        }
        finally
        {
            IsActionBusy = false;
        }
    }

    [RelayCommand]
    private async Task TogglePinAsync()
    {
        if (_taskService is null || IsActionBusy || _getRoot() is not { } root
            || _getProject()?.Registration.Identity is not { } project
            || _getSelectedTask()?.Task is not { } task)
        {
            return;
        }

        IsActionBusy = true;
        try
        {
            var updated = await _taskService.SetDeliveryPinnedAsync(
                root, _getProject()!.Registration.ProjectStateId, project, task.Id, !IsPinned, CancellationToken.None)
                .ConfigureAwait(true);
            if (updated?.Delivery is not null)
            {
                BindArtifacts(updated.Delivery.Artifacts);
            }

            await _refreshTasksAsync().ConfigureAwait(true);
        }
        finally
        {
            IsActionBusy = false;
        }
    }

    [RelayCommand]
    private async Task CleanArtifactsAsync()
    {
        if (_taskService is null || IsActionBusy || _getRoot() is not { } root
            || _getProject()?.Registration.Identity is not { } project
            || _getSelectedTask()?.Task is not { } task)
        {
            return;
        }

        IsActionBusy = true;
        try
        {
            var updated = await _taskService.CleanDeliveryArtifactsAsync(
                root, _getProject()!.Registration.ProjectStateId, project, task.Id, CancellationToken.None)
                .ConfigureAwait(true);
            if (updated?.Delivery is not null)
            {
                BindArtifacts(updated.Delivery.Artifacts);
            }

            await _refreshTasksAsync().ConfigureAwait(true);
        }
        finally
        {
            IsActionBusy = false;
        }
    }

    [RelayCommand]
    private void OpenArtifactsFolder()
    {
        var storageDir = _getSelectedTask()?.Task.Delivery?.Artifacts?.StorageDirectory;
        if (string.IsNullOrWhiteSpace(storageDir) || !Directory.Exists(storageDir))
        {
            return;
        }

        OpenWithShell(storageDir);
    }

    [RelayCommand]
    private static void OpenArtifactFile(TaskDeliveryArtifactItem? item)
    {
        if (item?.IsAvailable != true || !File.Exists(item.FullPath))
        {
            return;
        }

        OpenWithShell(item.FullPath);
    }

    [RelayCommand]
    private static void RevealArtifactFile(TaskDeliveryArtifactItem? item)
    {
        if (item?.IsAvailable != true || !File.Exists(item.FullPath))
        {
            return;
        }

        if (OperatingSystem.IsWindows())
        {
            using var process = Process.Start(new ProcessStartInfo("explorer.exe")
            {
                Arguments = $"/select,\"{item.FullPath}\"",
                UseShellExecute = true,
            });
            return;
        }

        var parent = Path.GetDirectoryName(item.FullPath);
        if (string.IsNullOrWhiteSpace(parent) || !Directory.Exists(parent))
        {
            return;
        }

        OpenWithShell(parent);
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
        WorktreePath = delivery.WorktreePath;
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
        WorktreePath = "";
    }

    private void BindArtifacts(TaskDeliveryArtifactSummary? artifacts)
    {
        if (artifacts is null)
        {
            ResetArtifacts();
            return;
        }

        HasArtifacts = true;
        IsArtifactsCleaned = artifacts.IsCleaned;
        IsPinned = artifacts.IsPinned;
        IsReviewed = artifacts.ReviewedAt.HasValue;
        CanMarkReviewed = !artifacts.ReviewedAt.HasValue;
        CanCleanArtifacts = !artifacts.IsCleaned && artifacts.FileCount > 0;
        CanOpenArtifactsFolder = !artifacts.IsCleaned && Directory.Exists(artifacts.StorageDirectory);
        StagingWarning = artifacts.StagingWarning ?? "";

        var sizeText = TaskDeliveryArtifactItem.FormatBytes(artifacts.TotalSizeBytes);
        ArtifactBadgeText = artifacts.IsCleaned
            ? string.Create(CultureInfo.InvariantCulture, $"{artifacts.Entries?.Count ?? artifacts.FileCount} item(s) · cleaned")
            : string.Create(CultureInfo.InvariantCulture, $"{artifacts.FileCount} item(s) · {sizeText}");

        ArtifactLifecycleText = FormatLifecycleText(artifacts);

        var items = (artifacts.Entries ?? [])
            .Select(entry =>
            {
                var fullPath = Path.Combine(artifacts.StorageDirectory, entry.RelativePath.Replace('/', Path.DirectorySeparatorChar));
                var available = !artifacts.IsCleaned && File.Exists(fullPath);
                return new TaskDeliveryArtifactItem(entry, fullPath, available);
            })
            .ToArray();

        if (artifacts.IsCleaned)
        {
            ArtifactGroups = [];
            CleanedManifestEntries = items;
        }
        else
        {
            CleanedManifestEntries = [];
            ArtifactGroups = items
                .GroupBy(item => item.Entry.Category)
                .OrderBy(group => group.Key)
                .Select(group => new TaskDeliveryArtifactGroupItem(
                    group.Key,
                    CategoryTitle(group.Key),
                    group.ToArray()))
                .ToArray();
        }
    }

    private void ResetArtifacts()
    {
        HasArtifacts = false;
        IsArtifactsCleaned = false;
        IsPinned = false;
        IsReviewed = false;
        CanMarkReviewed = false;
        CanCleanArtifacts = false;
        CanOpenArtifactsFolder = false;
        ArtifactBadgeText = "";
        ArtifactLifecycleText = "";
        StagingWarning = "";
        ArtifactGroups = [];
        CleanedManifestEntries = [];
    }

    private void ResetDiff()
    {
        unchecked
        {
            _filterGeneration++;
        }

        DiffFiles = [];
        FilteredDiffFiles.Clear();
        DiffFilterText = "";
        TotalInsertionsText = "";
        TotalDeletionsText = "";
        DiffSummaryFilesText = "";
        IsLoadingDiff = false;
        DiffUnavailableReason = "";
    }

    private string FormatLifecycleText(TaskDeliveryArtifactSummary artifacts)
    {
        if (artifacts.IsCleaned)
        {
            return artifacts.CleanupReason switch
            {
                TaskDeliveryArtifactCleanupReason.Reviewed => Localization.Tasks.DeliveryCleanupReviewed,
                TaskDeliveryArtifactCleanupReason.Expired => Localization.Tasks.DeliveryCleanupExpired,
                TaskDeliveryArtifactCleanupReason.QuotaExceeded => Localization.Tasks.DeliveryCleanupQuota,
                TaskDeliveryArtifactCleanupReason.Replaced => Localization.Tasks.DeliveryCleanupReplaced,
                _ => Localization.Tasks.DeliveryCleanupManual,
            };
        }

        if (artifacts.IsPinned)
        {
            return Localization.Tasks.DeliveryPinnedBadge;
        }

        var reviewPart = artifacts.ReviewedAt.HasValue
            ? Localization.Tasks.DeliveryReviewedBadge
            : Localization.Tasks.DeliveryUnreviewedBadge;
        if (artifacts.ExpiresAt is not { } expiresAt)
        {
            return reviewPart;
        }

        var remaining = expiresAt - _time.GetUtcNow();
        if (remaining <= TimeSpan.Zero)
        {
            return $"{reviewPart} · {Localization.Tasks.DeliveryExpiringSoon}";
        }

        var hours = Math.Max(1, (int)Math.Ceiling(remaining.TotalHours));
        var expiresText = Localization.Tasks.DeliveryExpiresInHours.Replace(
            "{0}", hours.ToString(CultureInfo.InvariantCulture), StringComparison.Ordinal);
        return $"{reviewPart} · {expiresText}";
    }

    private static string CategoryTitle(TaskDeliveryArtifactCategory category)
    {
        return category switch
        {
            TaskDeliveryArtifactCategory.CompiledOutput => Localization.Tasks.DeliveryCategoryCompiled,
            TaskDeliveryArtifactCategory.VerificationReport => Localization.Tasks.DeliveryCategoryReports,
            TaskDeliveryArtifactCategory.LogsAndMedia => Localization.Tasks.DeliveryCategoryLogsMedia,
            TaskDeliveryArtifactCategory.DiffPatch => Localization.Tasks.DeliveryCategoryDiffPatch,
            _ => Localization.Tasks.DeliveryCategoryOther,
        };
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

    private async Task LoadDiffSummaryAsync()
    {
        if (_taskService is null || _getRoot() is not { } root
            || _getProject()?.Registration is not { } registration
            || _getSelectedTask()?.Task is not { } task)
        {
            return;
        }

        CancelDiffLoading();
        var cts = new CancellationTokenSource();
        _diffCts = cts;
        var generation = unchecked(++_diffLoadGeneration);
        IsLoadingDiff = true;
        DiffUnavailableReason = "";

        try
        {
            var entry = _getSelectedEntry();
            var delivery = task.Delivery;
            var blobRevision = !string.IsNullOrWhiteSpace(delivery?.LastCommitSha)
                ? delivery.LastCommitSha
                : delivery?.BranchName;

            var (summary, prepared) = await Task.Run(async () =>
            {
                var diffSummary = await _taskService.ReadDeliveryDiffSummaryAsync(
                    root, registration.ProjectStateId, registration.Identity, task.Id, cts.Token)
                    .ConfigureAwait(false);
                if (!diffSummary.IsAvailable)
                {
                    return (
                        diffSummary,
                        Array.Empty<(TaskDeliveryDiffFileEntry File, Uri? RemoteUrl, string? LocalPath, bool CanOpenLocal)>());
                }

                var checkoutRoot = !string.IsNullOrWhiteSpace(delivery?.WorktreePath) && Directory.Exists(delivery.WorktreePath)
                    ? delivery.WorktreePath
                    : registration.CheckoutPath;

                var entries = diffSummary.Files.Select(file =>
                {
                    var remoteUrl = file.Status == TaskDeliveryDiffFileStatus.Deleted
                        ? null
                        : WorkspaceNavigationBuilder.GetBlobUrl(entry, blobRevision, file.Path);
                    var localPath = !string.IsNullOrWhiteSpace(checkoutRoot)
                        ? Path.Combine(checkoutRoot, file.Path.Replace('/', Path.DirectorySeparatorChar))
                        : null;
                    var canOpenLocal = !string.IsNullOrWhiteSpace(localPath) && File.Exists(localPath);
                    return (File: file, RemoteUrl: remoteUrl, LocalPath: localPath, CanOpenLocal: canOpenLocal);
                }).ToArray();

                return (diffSummary, entries);
            }, cts.Token).ConfigureAwait(true);

            if (_diffLoadGeneration != generation || cts.IsCancellationRequested)
            {
                return;
            }

            if (!summary.IsAvailable)
            {
                DiffFiles = [];
                DiffUnavailableReason = summary.UnavailableReason ?? Localization.Tasks.DeliveryDiffUnavailable;
                return;
            }

            var items = prepared.Select(p => new TaskDeliveryDiffFileItem(
                p.File,
                p.RemoteUrl,
                p.LocalPath,
                item => _ = LoadFileDiffAsync(item, loadFull: false),
                () => OnPropertyChanged(nameof(ViewedProgressText)),
                p.CanOpenLocal)).ToArray();

            DiffFiles = items;
            TotalInsertionsText = string.Create(CultureInfo.InvariantCulture, $"+{summary.TotalInsertions}");
            TotalDeletionsText = string.Create(CultureInfo.InvariantCulture, $"-{summary.TotalDeletions}");
            DiffSummaryFilesText = string.Create(CultureInfo.InvariantCulture,
                $"{items.Length} {Localization.Tasks.DeliveryFilesChanged}");
            if (string.IsNullOrWhiteSpace(DiffStatText) && items.Length > 0)
            {
                DiffStatText = string.Create(CultureInfo.InvariantCulture,
                    $"{items.Length} file(s) · +{summary.TotalInsertions} / -{summary.TotalDeletions}");
            }

            await PopulateFilteredDiffFilesAsync(items, generation, cts.Token).ConfigureAwait(true);
        }
        catch (OperationCanceledException)
        {
            // Cancelled due to selection change.
        }
        catch (Exception ex) when (ex is IOException or InvalidOperationException or UnauthorizedAccessException)
        {
            if (_diffLoadGeneration == generation)
            {
                DiffUnavailableReason = ex.Message;
            }
        }
        finally
        {
            if (_diffLoadGeneration == generation)
            {
                IsLoadingDiff = false;
            }
        }
    }

    private async Task LoadFileDiffAsync(TaskDeliveryDiffFileItem item, bool loadFull)
    {
        if (_taskService is null || _getRoot() is not { } root
            || _getProject()?.Registration is not { } registration
            || _getSelectedTask()?.Task is not { } task)
        {
            return;
        }

        var generation = _diffLoadGeneration;
        var token = _diffCts?.Token ?? CancellationToken.None;
        item.IsLoading = true;
        try
        {
            var (diff, lines) = await Task.Run(async () =>
            {
                await _fileDiffSemaphore.WaitAsync(token).ConfigureAwait(false);
                try
                {
                    var fileDiff = await _taskService.ReadDeliveryFileDiffAsync(
                        root, registration.ProjectStateId, registration.Identity, task.Id, item.Path, loadFull, token)
                        .ConfigureAwait(false);
                    IReadOnlyList<TaskDeliveryDiffLineItem> parsedLines = fileDiff.IsBinary
                        ? []
                        : ParseUnifiedDiffLines(fileDiff.UnifiedDiff);
                    return (fileDiff, parsedLines);
                }
                finally
                {
                    _fileDiffSemaphore.Release();
                }
            }, token).ConfigureAwait(true);

            if (_diffLoadGeneration != generation || token.IsCancellationRequested)
            {
                return;
            }

            item.IsBinary = diff.IsBinary;
            item.IsTruncated = diff.IsTruncated;
            item.Notice = diff.Notice ?? "";
            item.Lines = lines;
            item.IsLoaded = true;
        }
        catch (OperationCanceledException)
        {
            // Ignore cancellation.
        }
        catch (Exception ex) when (ex is IOException or InvalidOperationException or UnauthorizedAccessException)
        {
            if (_diffLoadGeneration == generation)
            {
                item.Notice = ex.Message;
                item.Lines = [];
            }
        }
        finally
        {
            if (_diffLoadGeneration == generation)
            {
                item.IsLoading = false;
            }
        }
    }

    private void ApplyDiffFilter()
    {
        var filterGeneration = unchecked(++_filterGeneration);
        var matching = GetMatchingDiffFiles(DiffFiles);
        FilteredDiffFiles.Clear();
        if (matching.Count <= DIFF_FILE_BATCH_SIZE)
        {
            foreach (var item in matching)
            {
                FilteredDiffFiles.Add(item);
            }

            return;
        }

        _ = StreamFilteredDiffFilesAsync(matching, filterGeneration, _diffLoadGeneration, _diffCts?.Token ?? CancellationToken.None);
    }

    private async Task PopulateFilteredDiffFilesAsync(
        IReadOnlyList<TaskDeliveryDiffFileItem> items,
        int loadGeneration,
        CancellationToken token)
    {
        var filterGeneration = unchecked(++_filterGeneration);
        var matching = GetMatchingDiffFiles(items);
        FilteredDiffFiles.Clear();
        await StreamFilteredDiffFilesCoreAsync(matching, filterGeneration, loadGeneration, token).ConfigureAwait(true);
    }

    private async Task StreamFilteredDiffFilesAsync(
        IReadOnlyList<TaskDeliveryDiffFileItem> matching,
        int filterGeneration,
        int loadGeneration,
        CancellationToken token)
    {
        try
        {
            await StreamFilteredDiffFilesCoreAsync(matching, filterGeneration, loadGeneration, token).ConfigureAwait(true);
        }
        catch (OperationCanceledException)
        {
            // Ignore cancellation.
        }
    }

    private async Task StreamFilteredDiffFilesCoreAsync(
        IReadOnlyList<TaskDeliveryDiffFileItem> matching,
        int filterGeneration,
        int loadGeneration,
        CancellationToken token)
    {
        for (var i = 0; i < matching.Count; i++)
        {
            if (_diffLoadGeneration != loadGeneration || _filterGeneration != filterGeneration || token.IsCancellationRequested)
            {
                return;
            }

            FilteredDiffFiles.Add(matching[i]);
            if ((i + 1) % DIFF_FILE_BATCH_SIZE == 0 && i + 1 < matching.Count)
            {
                await Task.Delay(1, token).ConfigureAwait(true);
            }
        }
    }

    private IReadOnlyList<TaskDeliveryDiffFileItem> GetMatchingDiffFiles(IReadOnlyList<TaskDeliveryDiffFileItem> items)
    {
        if (string.IsNullOrWhiteSpace(DiffFilterText))
        {
            return items;
        }

        var filter = DiffFilterText.Trim();
        return items.Where(f => f.DisplayPath.Contains(filter, StringComparison.OrdinalIgnoreCase)).ToArray();
    }

    private void CancelDiffLoading()
    {
        unchecked
        {
            _diffLoadGeneration++;
        }

        _diffCts?.Cancel();
        _diffCts?.Dispose();
        _diffCts = null;
    }

    private static List<TaskDeliveryDiffLineItem> ParseUnifiedDiffLines(string unifiedDiff)
    {
        if (string.IsNullOrEmpty(unifiedDiff))
        {
            return [];
        }

        var lines = unifiedDiff.Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n');
        var items = new List<TaskDeliveryDiffLineItem>(lines.Length);
        var oldLine = 0;
        var newLine = 0;

        foreach (var line in lines)
        {
            if (line.StartsWith("diff --git ", StringComparison.Ordinal)
                || line.StartsWith("index ", StringComparison.Ordinal)
                || line.StartsWith("new file mode ", StringComparison.Ordinal)
                || line.StartsWith("deleted file mode ", StringComparison.Ordinal)
                || line.StartsWith("similarity index ", StringComparison.Ordinal)
                || line.StartsWith("rename from ", StringComparison.Ordinal)
                || line.StartsWith("rename to ", StringComparison.Ordinal)
                || line.StartsWith("--- ", StringComparison.Ordinal)
                || line.StartsWith("+++ ", StringComparison.Ordinal))
            {
                continue;
            }

            if (line.StartsWith("@@", StringComparison.Ordinal))
            {
                var match = _hunkHeaderRegex.Match(line);
                if (match.Success)
                {
                    oldLine = int.Parse(match.Groups[1].Value, CultureInfo.InvariantCulture);
                    newLine = int.Parse(match.Groups[2].Value, CultureInfo.InvariantCulture);
                }

                items.Add(new(TaskDeliveryDiffLineKind.HunkHeader, "...", "...", "", line));
                continue;
            }

            if (line.StartsWith('+', StringComparison.Ordinal))
            {
                var num = newLine > 0 ? newLine++.ToString(CultureInfo.InvariantCulture) : "";
                var code = line.Length > 1 ? line[1..] : "";
                items.Add(new(TaskDeliveryDiffLineKind.Added, "", num, "+", code));
                continue;
            }

            if (line.StartsWith('-', StringComparison.Ordinal))
            {
                var num = oldLine > 0 ? oldLine++.ToString(CultureInfo.InvariantCulture) : "";
                var code = line.Length > 1 ? line[1..] : "";
                items.Add(new(TaskDeliveryDiffLineKind.Removed, num, "", "-", code));
                continue;
            }

            if (line.StartsWith("\\ No newline at end of file", StringComparison.Ordinal))
            {
                items.Add(new(TaskDeliveryDiffLineKind.HunkHeader, "", "", "\\", line));
                continue;
            }

            var oldCtx = oldLine > 0 ? oldLine++.ToString(CultureInfo.InvariantCulture) : "";
            var newCtx = newLine > 0 ? newLine++.ToString(CultureInfo.InvariantCulture) : "";
            var ctxCode = line.Length > 1 && line[0] == ' ' ? line[1..] : line;
            items.Add(new(TaskDeliveryDiffLineKind.Context, oldCtx, newCtx, " ", ctxCode));
        }

        return items;
    }

    private static void OpenWithShell(string path)
    {
        using var process = Process.Start(new ProcessStartInfo(path) { UseShellExecute = true, });
    }
}