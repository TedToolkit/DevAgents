// -----------------------------------------------------------------------
// <copyright file="ReviewDetailViewModel.Diff.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Globalization;

using Avalonia.Media;

using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

using DevAgents.Application.Contracts.Dtos;
using DevAgents.Desktop.Models;
using DevAgents.Desktop.Services;

namespace DevAgents.Desktop.ViewModels;

internal sealed partial class ReviewDetailViewModel
{
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(BaseShaText), nameof(LatestHeadShaText))]
    public partial ReviewSnapshot? CurrentSnapshot { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasDiffFiles), nameof(HasMultipleDiffFiles), nameof(ViewedProgressText))]
    public partial IReadOnlyList<TaskDeliveryDiffFileItem> DiffFiles { get; set; } = [];

    public ObservableCollection<TaskDeliveryDiffFileItem> FilteredDiffFiles { get; } = [];

    public ObservableCollection<CodeDiffFileTreeItem> FileTreeItems { get; } = [];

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
    public partial bool IsFileTreeExpanded { get; set; } = true;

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
    public partial TaskDeliveryDiffFileItem? SelectedDiffFile { get; set; }

    [ObservableProperty]
    public partial string? SelectedTreeFilePath { get; set; }

    [RelayCommand]
    private static void OpenLocalDiffFile(TaskDeliveryDiffFileItem? item)
    {
        if (item?.CanOpenLocalFile != true || string.IsNullOrWhiteSpace(item.LocalFilePath))
        {
            return;
        }

        using var process = Process.Start(new ProcessStartInfo(item.LocalFilePath) { UseShellExecute = true, });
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

        FocusFileInDiff(treeItem.FullPath);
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
    private void JumpToFindingInDiff(ReviewFindingTriageItem? item)
    {
        if (item is null)
        {
            return;
        }

        SelectedTabIndex = 1;
        if (string.IsNullOrWhiteSpace(item.Finding.FilePath))
        {
            return;
        }

        FocusFileInDiff(item.Finding.FilePath);
    }

    [RelayCommand]
    private void JumpToThreadInDiff(ReviewThreadTriageItem? item)
    {
        if (item is null)
        {
            return;
        }

        SelectedTabIndex = 1;
        if (string.IsNullOrWhiteSpace(item.Thread.FilePath))
        {
            return;
        }

        FocusFileInDiff(item.Thread.FilePath);
    }

    private void FocusFileInDiff(string filePath)
    {
        SelectedTreeFilePath = filePath;
        if (!string.IsNullOrWhiteSpace(DiffFilterText)
            && !filePath.Contains(DiffFilterText.Trim(), StringComparison.OrdinalIgnoreCase))
        {
            DiffFilterText = "";
        }

        var target = DiffFiles.FirstOrDefault(f => string.Equals(f.Path, filePath, StringComparison.Ordinal))
            ?? DiffFiles.FirstOrDefault(f => string.Equals(f.Path, filePath, StringComparison.OrdinalIgnoreCase));
        if (target is null)
        {
            return;
        }

        SelectedDiffFile = target;
        SelectedTreeFilePath = target.Path;
    }

    private async Task LoadDiffSnapshotAsync()
    {
        if (!TryGetContext(out var service, out var project, out var source))
        {
            return;
        }

        var generation = _bindGeneration;
        IsLoadingDiff = true;
        DiffUnavailableReason = "";

        try
        {
            _loadCts ??= new();
            var snapshot = await service.LoadDiffSnapshotAsync(
                project.Registration.Identity, source.PullRequest, _loadCts.Token).ConfigureAwait(true);

            if (generation != _bindGeneration)
            {
                return;
            }

            ApplySnapshotToDiff(snapshot);
        }
        catch (OperationCanceledException)
        {
            // Superseded by navigation or reset.
        }
        catch (Exception ex) when (ex is InvalidOperationException or HttpRequestException or NotSupportedException)
        {
            if (generation == _bindGeneration)
            {
                DiffUnavailableReason = ex.Message;
            }
        }
        finally
        {
            if (generation == _bindGeneration)
            {
                IsLoadingDiff = false;
            }
        }
    }

    private void ApplySnapshotToDiff(ReviewSnapshot snapshot)
    {
        CurrentSnapshot = snapshot;
        if (!snapshot.IsAvailable)
        {
            DiffFiles = [];
            FilteredDiffFiles.Clear();
            FileTreeItems.Clear();
            DiffUnavailableReason = snapshot.UnavailableReason ?? "PR/MR diff is unavailable.";
            return;
        }

        DiffUnavailableReason = "";
        var totalIns = snapshot.Files.Sum(f => f.Insertions);
        var totalDel = snapshot.Files.Sum(f => f.Deletions);
        TotalInsertionsText = string.Create(CultureInfo.InvariantCulture, $"+{totalIns}");
        TotalDeletionsText = string.Create(CultureInfo.InvariantCulture, $"-{totalDel}");
        DiffSummaryFilesText = string.Create(CultureInfo.InvariantCulture,
            $"{snapshot.Files.Count} {Localization.Tasks.DeliveryFilesChanged}");

        var checkoutRoot = _project?.Registration.CheckoutPath;
        var items = new List<TaskDeliveryDiffFileItem>(snapshot.Files.Count);
        foreach (var file in snapshot.Files)
        {
            var entry = file.ToEntry();
            var localPath = !string.IsNullOrWhiteSpace(checkoutRoot)
                ? Path.Combine(checkoutRoot, file.Path.Replace('/', Path.DirectorySeparatorChar))
                : null;
            var canOpenLocal = !string.IsNullOrWhiteSpace(localPath) && File.Exists(localPath);
            TaskDeliveryDiffFileItem fileItem = null!;
            fileItem = new(
                entry,
                remoteFileUrl: file.BlobUrl,
                localFilePath: localPath,
                onViewedChanged: () =>
                {
                    OnPropertyChanged(nameof(ViewedProgressText));
                    CodeDiffFileTreeBuilder.SyncFileNode(FileTreeItems, fileItem);
                },
                canOpenLocalFile: canOpenLocal)
            {
                IsTruncated = file.IsTruncated,
                Notice = file.Notice ?? "",
                IsLoaded = true,
                IsExpanded = true,
            };

            if (!file.IsBinary && !string.IsNullOrEmpty(file.UnifiedDiff))
            {
                fileItem.Lines = UnifiedDiffParser.Parse(file.UnifiedDiff);
            }

            items.Add(fileItem);
        }

        DiffFiles = items;
        ProjectAnnotationsOntoDiff();
        ApplyDiffFilter();
    }

    private void ProjectAnnotationsOntoDiff()
    {
        if (DiffFiles.Count == 0)
        {
            return;
        }

        var round = SelectedRound;
        var findings = round?.Findings.Where(f => !f.IsDismissed).ToArray() ?? Array.Empty<ReviewFinding>();
        var threads = round?.ThreadsSnapshot ?? CurrentSnapshot?.Threads ?? Array.Empty<ReviewNativeThread>();
        var evalByThread = (round?.ThreadEvaluations ?? Array.Empty<ReviewThreadEvaluation>())
            .ToDictionary(e => e.ThreadId, StringComparer.Ordinal);

        foreach (var fileItem in DiffFiles)
        {
            var fileFindings = findings
                .Where(f => string.Equals(f.FilePath, fileItem.Path, StringComparison.Ordinal))
                .ToArray();
            var fileThreads = threads
                .Where(t => string.Equals(t.FilePath, fileItem.Path, StringComparison.Ordinal))
                .ToArray();

            fileItem.FindingCount = fileFindings.Length;
            fileItem.OpenThreadCount = fileThreads.Count(t => t.State == ReviewThreadState.Open);

            if (fileItem.Lines.Count == 0)
            {
                continue;
            }

            var lineAnnotations = new Dictionary<int, List<CodeDiffInlineAnnotation>>();

            foreach (var finding in fileFindings)
            {
                var lineIndex = FindTargetLineIndex(fileItem.Lines, finding.Side, finding.EndLine ?? finding.StartLine);
                if (!lineAnnotations.TryGetValue(lineIndex, out var list))
                {
                    list = [];
                    lineAnnotations[lineIndex] = list;
                }

                list.Add(new CodeDiffInlineAnnotation(
                    finding.Id,
                    IsAiFinding: true,
                    BadgeText: finding.Severity.ToString(),
                    BadgeBrush: SeverityBrush(finding.Severity),
                    HeaderText: finding.Title,
                    BodyText: finding.EffectiveBody,
                    SuggestedFix: finding.SuggestedFix));
            }

            foreach (var thread in fileThreads)
            {
                var lineIndex = FindTargetLineIndex(fileItem.Lines, thread.Side, thread.Line ?? thread.OriginalLine);
                if (!lineAnnotations.TryGetValue(lineIndex, out var list))
                {
                    list = [];
                    lineAnnotations[lineIndex] = list;
                }

                evalByThread.TryGetValue(thread.ThreadId, out var eval);
                var body = string.Join("\n\n", thread.Comments.Select(c =>
                    $"@{c.Author?.Login ?? "reviewer"}: {c.Body}"));
                if (eval is not null && !string.IsNullOrWhiteSpace(eval.EvidenceSummary))
                {
                    body = $"{body}\n\n[AI Evaluation — {eval.Status}]: {eval.EvidenceSummary}";
                }

                list.Add(new CodeDiffInlineAnnotation(
                    thread.ThreadId,
                    IsAiFinding: false,
                    BadgeText: thread.State.ToString(),
                    BadgeBrush: ThreadStateBrush(thread.State),
                    HeaderText: thread.Author is { } author ? $"@{author.Login}" : "Review thread",
                    BodyText: body,
                    SecondaryBadgeText: eval?.Status.ToString(),
                    SecondaryBadgeBrush: eval is not null ? ThreadEvalBrush(eval.Status) : null,
                    IsResolved: thread.State == ReviewThreadState.Resolved || eval?.ResolvedRemotely == true));
            }

            var updatedLines = new List<TaskDeliveryDiffLineItem>(fileItem.Lines.Count);
            for (var i = 0; i < fileItem.Lines.Count; i++)
            {
                var line = fileItem.Lines[i];
                updatedLines.Add(lineAnnotations.TryGetValue(i, out var annotations)
                    ? line with { Annotations = annotations, }
                    : line with { Annotations = null, });
            }

            fileItem.Lines = updatedLines;
        }

        RebuildFileTree();
    }

    private void ApplyDiffFilter()
    {
        var query = DiffFilterText.Trim();
        var matching = string.IsNullOrEmpty(query)
            ? DiffFiles
            : DiffFiles.Where(f => f.Path.Contains(query, StringComparison.OrdinalIgnoreCase)).ToArray();

        WorkspaceNavigationBuilder.Reconcile(FilteredDiffFiles, matching);
        RebuildFileTree();
        EnsureSelectedDiffFile(matching);
    }

    private void RebuildFileTree()
    {
        var tree = CodeDiffFileTreeBuilder.Build(FilteredDiffFiles);
        WorkspaceNavigationBuilder.Reconcile(FileTreeItems, tree);
    }

    private void EnsureSelectedDiffFile(IReadOnlyList<TaskDeliveryDiffFileItem> matching)
    {
        if (matching.Count == 0)
        {
            SelectedDiffFile = null;
            SelectedTreeFilePath = null;
            return;
        }

        if (SelectedDiffFile is not null && matching.Contains(SelectedDiffFile))
        {
            return;
        }

        SelectedDiffFile = matching[0];
        SelectedTreeFilePath = matching[0].Path;
    }

    private void StepSelectedDiffFile(int delta)
    {
        if (FilteredDiffFiles.Count == 0)
        {
            return;
        }

        var index = SelectedDiffFile is null ? -1 : FilteredDiffFiles.IndexOf(SelectedDiffFile);
        var nextIndex = index < 0
            ? 0
            : Math.Clamp(index + delta, 0, FilteredDiffFiles.Count - 1);
        var target = FilteredDiffFiles[nextIndex];
        SelectedDiffFile = target;
        SelectedTreeFilePath = target.Path;
    }

    private void ResetDiff()
    {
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

    private static int FindTargetLineIndex(
        IReadOnlyList<TaskDeliveryDiffLineItem> lines,
        ReviewDiffSide side,
        int? targetLine)
    {
        if (targetLine is { } num and > 0)
        {
            for (var i = 0; i < lines.Count; i++)
            {
                var line = lines[i];
                if (side == ReviewDiffSide.Left && line.OldLineNumber == num)
                {
                    return i;
                }

                if (side != ReviewDiffSide.Left && line.NewLineNumber == num)
                {
                    return i;
                }
            }
        }

        return 0;
    }

    private static SolidColorBrush SeverityBrush(ReviewFindingSeverity severity)
    {
        return severity switch
        {
            ReviewFindingSeverity.Blocking => ThemeBrushes.StatusDanger,
            ReviewFindingSeverity.Warning => ThemeBrushes.StatusWarning,
            ReviewFindingSeverity.Suggestion => ThemeBrushes.StatusInfo,
            _ => ThemeBrushes.StatusNeutral,
        };
    }

    private static SolidColorBrush ThreadStateBrush(ReviewThreadState state)
    {
        return state switch
        {
            ReviewThreadState.Resolved => ThemeBrushes.StatusSuccess,
            ReviewThreadState.Outdated => ThemeBrushes.StatusNeutral,
            _ => ThemeBrushes.StatusInfo,
        };
    }

    private static SolidColorBrush ThreadEvalBrush(ReviewThreadEvaluationStatus status)
    {
        return status switch
        {
            ReviewThreadEvaluationStatus.Addressed => ThemeBrushes.StatusSuccess,
            ReviewThreadEvaluationStatus.StillOpen => ThemeBrushes.StatusDanger,
            _ => ThemeBrushes.StatusWarning,
        };
    }
}