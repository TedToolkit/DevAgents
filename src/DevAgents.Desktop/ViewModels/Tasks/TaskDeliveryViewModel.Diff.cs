// -----------------------------------------------------------------------
// <copyright file="TaskDeliveryViewModel.Diff.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Collections.ObjectModel;

using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

using DevAgents.Application.Contracts.Dtos;
using DevAgents.Desktop.Models;
using DevAgents.Desktop.Services;

namespace DevAgents.Desktop.ViewModels;

internal sealed partial class TaskDeliveryViewModel
{
    private const int DIFF_FILE_BATCH_SIZE = 20;

    private static readonly SemaphoreSlim _fileDiffSemaphore = new(3, 3);

    private CancellationTokenSource? _diffCts;

    private int _diffLoadGeneration;

    private int _filterGeneration;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasDiffFiles), nameof(HasMultipleDiffFiles), nameof(ViewedProgressText))]
    public partial IReadOnlyList<TaskDeliveryDiffFileItem> DiffFiles { get; set; } = [];

    public ObservableCollection<TaskDeliveryDiffFileItem> FilteredDiffFiles { get; } = [];

    public ObservableCollection<CodeDiffFileTreeItem> FileTreeItems { get; } = [];

    [ObservableProperty]
    public partial bool IsFileTreeExpanded { get; set; } = true;

    [ObservableProperty]
    public partial string? SelectedTreeFilePath { get; set; }

    [ObservableProperty]
    public partial TaskDeliveryDiffFileItem? SelectedDiffFile { get; set; }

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
            return CodeDiffNavigationHelper.FormatViewedProgress(DiffFiles);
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
    private void ToggleFileTree()
    {
        IsFileTreeExpanded = !IsFileTreeExpanded;
    }

    [RelayCommand]
    private void SelectTreeFile(CodeDiffFileTreeItem? treeItem)
    {
        if (treeItem?.IsDirectory != false)
        {
            return;
        }

        if (!string.IsNullOrWhiteSpace(DiffFilterText)
            && !treeItem.FullPath.Contains(DiffFilterText.Trim(), StringComparison.OrdinalIgnoreCase))
        {
            DiffFilterText = "";
        }

        var target = treeItem.File ?? CodeDiffNavigationHelper.FindFileByPath(DiffFiles, treeItem.FullPath);
        SelectFile(target);
    }

    [RelayCommand]
    private void SelectPreviousDiffFile()
    {
        StepSelectedDiffFile(-1);
    }

    [RelayCommand]
    private void SelectNextDiffFile()
    {
        StepSelectedDiffFile(1);
    }

    [RelayCommand]
    private Task LoadFullFileDiffAsync(TaskDeliveryDiffFileItem? item)
    {
        return item is null ? Task.CompletedTask : LoadFileDiffAsync(item, loadFull: true);
    }

    private void ResetDiff()
    {
        unchecked
        {
            _filterGeneration++;
        }

        DiffFiles = [];
        FilteredDiffFiles.Clear();
        FileTreeItems.Clear();
        DiffFilterText = "";
        TotalInsertionsText = "";
        TotalDeletionsText = "";
        DiffSummaryFilesText = "";
        IsLoadingDiff = false;
        DiffUnavailableReason = "";
        SelectedTreeFilePath = null;
        SelectedDiffFile = null;
    }

    private async Task LoadDiffSummaryAsync()
    {
        if (!TryGetActiveTaskContext(out var taskService, out var root, out var registration, out var task))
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
                var diffSummary = await taskService.ReadDeliveryDiffSummaryAsync(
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

            var items = prepared.Select(p =>
            {
                TaskDeliveryDiffFileItem item = null!;
                item = new(
                    p.File,
                    p.RemoteUrl,
                    p.LocalPath,
                    requested => _ = LoadFileDiffAsync(requested, loadFull: false),
                    () =>
                    {
                        OnPropertyChanged(nameof(ViewedProgressText));
                        CodeDiffFileTreeBuilder.SyncFileNode(FileTreeItems, item);
                    },
                    p.CanOpenLocal);
                return item;
            }).ToArray();

            DiffFiles = items;
            TotalInsertionsText = CodeDiffNavigationHelper.FormatSignedCount('+', summary.TotalInsertions);
            TotalDeletionsText = CodeDiffNavigationHelper.FormatSignedCount('-', summary.TotalDeletions);
            DiffSummaryFilesText = CodeDiffNavigationHelper.FormatSummaryFiles(items.Length);
            if (!HasSummaryDiffStat && items.Length > 0)
            {
                BindSummaryDiffStats(items.Length, summary.TotalInsertions, summary.TotalDeletions);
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
        if (!TryGetActiveTaskContext(out var taskService, out var root, out var registration, out var task))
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
                    var fileDiff = await taskService.ReadDeliveryFileDiffAsync(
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
        RebuildFileTree(matching);
        EnsureSelectedDiffFile(matching);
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
        RebuildFileTree(matching);
        EnsureSelectedDiffFile(matching);
        await StreamFilteredDiffFilesCoreAsync(matching, filterGeneration, loadGeneration, token).ConfigureAwait(true);
    }

    private void RebuildFileTree(IReadOnlyList<TaskDeliveryDiffFileItem>? sourceFiles = null)
    {
        CodeDiffNavigationHelper.RebuildTree(FileTreeItems, sourceFiles ?? GetMatchingDiffFiles(DiffFiles));
    }

    private void EnsureSelectedDiffFile(IReadOnlyList<TaskDeliveryDiffFileItem> matching)
    {
        SelectFile(CodeDiffNavigationHelper.ResolveSelection(matching, SelectedDiffFile));
    }

    private void StepSelectedDiffFile(int delta)
    {
        var target = CodeDiffNavigationHelper.StepSelection(FilteredDiffFiles, SelectedDiffFile, delta);
        if (target is null)
        {
            return;
        }

        SelectFile(target);
    }

    private void SelectFile(TaskDeliveryDiffFileItem? target)
    {
        SelectedDiffFile = target;
        SelectedTreeFilePath = target?.Path;
        if (target?.IsLoaded != false || target.IsLoading)
        {
            return;
        }

        _ = LoadFileDiffAsync(target, loadFull: false);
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
        return CodeDiffNavigationHelper.FilterFiles(items, DiffFilterText, matchDisplayPath: true);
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
        return UnifiedDiffParser.Parse(unifiedDiff);
    }
}