// -----------------------------------------------------------------------
// <copyright file="TaskDeliveryViewModel.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Diagnostics;
using System.Globalization;
using System.Text.RegularExpressions;

using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

using DevAgents.Application.Contracts.Dtos;
using DevAgents.Application.Contracts.Services;
using DevAgents.Desktop.Models;

namespace DevAgents.Desktop.ViewModels;

internal sealed partial class TaskDeliveryViewModel : ObservableObject
{
    private static readonly Regex _hunkHeaderRegex = new(
        @"@@ -(\d+)(?:,\d+)? \+(\d+)(?:,\d+)? @@",
        RegexOptions.CultureInvariant | RegexOptions.Compiled);

    private readonly ITaskService? _taskService;

    private readonly TimeProvider _time;

    private readonly Func<string?> _getRoot;

    private readonly Func<ProjectObservation?> _getProject;

    private readonly Func<TaskOverview?> _getSelectedTask;

    private readonly Func<Task> _refreshTasksAsync;

    private CancellationTokenSource? _diffCts;

    private int? _loadedTaskId;

    private string? _loadedCommitSha;

    private int _diffLoadGeneration;

    public TaskDeliveryViewModel(
        ITaskService? taskService,
        TimeProvider time,
        Func<string?> getRoot,
        Func<ProjectObservation?> getProject,
        Func<TaskOverview?> getSelectedTask,
        Func<Task> refreshTasksAsync)
    {
        _taskService = taskService;
        _time = time;
        _getRoot = getRoot;
        _getProject = getProject;
        _getSelectedTask = getSelectedTask;
        _refreshTasksAsync = refreshTasksAsync;
    }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsSummaryMode), nameof(IsDetailsMode))]
    public partial DeliveryDetailLevel SelectedDetailMode { get; set; } = DeliveryDetailLevel.Summary;

    public bool IsSummaryMode
    {
        get
        {
            return SelectedDetailMode == DeliveryDetailLevel.Summary;
        }
    }

    public bool IsDetailsMode
    {
        get
        {
            return SelectedDetailMode == DeliveryDetailLevel.Details;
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
    [NotifyPropertyChangedFor(nameof(HasDiffFiles), nameof(FilteredDiffFiles))]
    public partial IReadOnlyList<TaskDeliveryDiffFileItem> DiffFiles { get; set; } = [];

    public bool HasDiffFiles
    {
        get
        {
            return DiffFiles.Count > 0;
        }
    }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(FilteredDiffFiles))]
    public partial string DiffFilterText { get; set; } = "";

    public IReadOnlyList<TaskDeliveryDiffFileItem> FilteredDiffFiles
    {
        get
        {
            if (string.IsNullOrWhiteSpace(DiffFilterText))
            {
                return DiffFiles;
            }

            var filter = DiffFilterText.Trim();
            return DiffFiles.Where(f => f.Path.Contains(filter, StringComparison.OrdinalIgnoreCase)).ToArray();
        }
    }

    [ObservableProperty]
    public partial TaskDeliveryDiffFileItem? SelectedDiffFile { get; set; }

    [ObservableProperty]
    public partial IReadOnlyList<TaskDeliveryDiffLineItem> DiffLines { get; set; } = [];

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
    public partial bool IsFileDiffTruncated { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasFileDiffNotice))]
    public partial string FileDiffNotice { get; set; } = "";

    public bool HasFileDiffNotice
    {
        get
        {
            return !string.IsNullOrWhiteSpace(FileDiffNotice);
        }
    }

    [ObservableProperty]
    public partial bool IsActionBusy { get; set; }

    partial void OnSelectedDiffFileChanged(TaskDeliveryDiffFileItem? value)
    {
        if (value is null)
        {
            DiffLines = [];
            IsFileDiffTruncated = false;
            FileDiffNotice = "";
            return;
        }

        _ = LoadFileDiffAsync(value.Path, loadFull: false);
    }

    public void Bind(TaskOverview? taskOverview, DeliveryDetailLevel defaultDetailLevel, bool resetDetailMode)
    {
        var task = taskOverview?.Task;
        var delivery = task?.Delivery;
        var taskChanged = task?.Id != _loadedTaskId || delivery?.LastCommitSha != _loadedCommitSha;

        if (resetDetailMode)
        {
            SelectedDetailMode = defaultDetailLevel;
        }

        if (delivery is null || task is null)
        {
            CancelDiffLoading();
            _loadedTaskId = null;
            _loadedCommitSha = null;
            TakeawayText = "";
            DiffStatText = "";
            ResetArtifacts();
            ResetDiff();
            return;
        }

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
        if (!IsDetailsMode)
        {
            return;
        }

        _ = LoadDiffSummaryAsync();
    }

    [RelayCommand]
    private void SelectSummaryMode()
    {
        SelectedDetailMode = DeliveryDetailLevel.Summary;
    }

    [RelayCommand]
    private void SelectDetailsMode()
    {
        SelectedDetailMode = DeliveryDetailLevel.Details;
        if (HasDiffFiles || IsLoadingDiff || !string.IsNullOrEmpty(DiffUnavailableReason))
        {
            return;
        }

        _ = LoadDiffSummaryAsync();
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

    [RelayCommand]
    private Task LoadFullFileDiffAsync()
    {
        return SelectedDiffFile is { } file
            ? LoadFileDiffAsync(file.Path, loadFull: true)
            : Task.CompletedTask;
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
        DiffFiles = [];
        DiffFilterText = "";
        SelectedDiffFile = null;
        DiffLines = [];
        IsLoadingDiff = false;
        DiffUnavailableReason = "";
        IsFileDiffTruncated = false;
        FileDiffNotice = "";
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
            var summary = await _taskService.ReadDeliveryDiffSummaryAsync(
                root, registration.ProjectStateId, registration.Identity, task.Id, cts.Token)
                .ConfigureAwait(true);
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

            DiffFiles = summary.Files.Select(f => new TaskDeliveryDiffFileItem(f)).ToArray();
            if (string.IsNullOrWhiteSpace(DiffStatText) && summary.Files.Count > 0)
            {
                DiffStatText = string.Create(CultureInfo.InvariantCulture,
                    $"{summary.Files.Count} file(s) · +{summary.TotalInsertions} / -{summary.TotalDeletions}");
            }

            if (DiffFiles.Count > 0)
            {
                SelectedDiffFile = DiffFiles[0];
            }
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

    private async Task LoadFileDiffAsync(string filePath, bool loadFull)
    {
        if (_taskService is null || _getRoot() is not { } root
            || _getProject()?.Registration is not { } registration
            || _getSelectedTask()?.Task is not { } task)
        {
            return;
        }

        var generation = _diffLoadGeneration;
        var token = _diffCts?.Token ?? CancellationToken.None;
        try
        {
            var diff = await _taskService.ReadDeliveryFileDiffAsync(
                root, registration.ProjectStateId, registration.Identity, task.Id, filePath, loadFull, token)
                .ConfigureAwait(true);
            if (_diffLoadGeneration != generation || token.IsCancellationRequested)
            {
                return;
            }

            IsFileDiffTruncated = diff.IsTruncated;
            FileDiffNotice = diff.Notice ?? "";
            DiffLines = diff.IsBinary ? [] : ParseUnifiedDiffLines(diff.UnifiedDiff);
        }
        catch (OperationCanceledException)
        {
            // Ignore cancellation.
        }
        catch (Exception ex) when (ex is IOException or InvalidOperationException or UnauthorizedAccessException)
        {
            if (_diffLoadGeneration == generation)
            {
                FileDiffNotice = ex.Message;
                DiffLines = [];
            }
        }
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
                || line.StartsWith("--- ", StringComparison.Ordinal)
                || line.StartsWith("+++ ", StringComparison.Ordinal))
            {
                items.Add(new(TaskDeliveryDiffLineKind.FileHeader, line, ""));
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

                items.Add(new(TaskDeliveryDiffLineKind.HunkHeader, line, "@@"));
                continue;
            }

            if (line.StartsWith('+', StringComparison.Ordinal))
            {
                var num = newLine > 0 ? newLine++.ToString(CultureInfo.InvariantCulture) : "+";
                items.Add(new(TaskDeliveryDiffLineKind.Added, line, num));
                continue;
            }

            if (line.StartsWith('-', StringComparison.Ordinal))
            {
                var num = oldLine > 0 ? oldLine++.ToString(CultureInfo.InvariantCulture) : "-";
                items.Add(new(TaskDeliveryDiffLineKind.Removed, line, num));
                continue;
            }

            var ctxNum = newLine > 0 ? newLine++.ToString(CultureInfo.InvariantCulture) : "";
            if (oldLine > 0)
            {
                oldLine++;
            }

            items.Add(new(TaskDeliveryDiffLineKind.Context, line, ctxNum));
        }

        return items;
    }

    private static void OpenWithShell(string path)
    {
        using var process = Process.Start(new ProcessStartInfo(path) { UseShellExecute = true, });
    }
}