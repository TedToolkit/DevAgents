// -----------------------------------------------------------------------
// <copyright file="TaskDeliveryViewModel.Diff.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Collections.ObjectModel;
using System.Globalization;
using System.Text.RegularExpressions;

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

    private static readonly Regex _hunkHeaderRegex = new(
        @"@@ -(\d+)(?:,\d+)? \+(\d+)(?:,\d+)? @@",
        RegexOptions.CultureInvariant | RegexOptions.Compiled);

    private CancellationTokenSource? _diffCts;

    private int _diffLoadGeneration;

    private int _filterGeneration;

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
        DiffFilterText = "";
        TotalInsertionsText = "";
        TotalDeletionsText = "";
        DiffSummaryFilesText = "";
        IsLoadingDiff = false;
        DiffUnavailableReason = "";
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
}