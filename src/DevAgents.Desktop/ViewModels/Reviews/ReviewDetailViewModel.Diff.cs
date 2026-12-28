// -----------------------------------------------------------------------
// <copyright file="ReviewDetailViewModel.Diff.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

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
        var checkoutRoot = _project?.Registration.CheckoutPath;
        var items = new List<TaskDeliveryDiffFileItem>(snapshot.Files.Count);
        foreach (var file in snapshot.Files)
        {
            var entry = file.ToEntry();
            var localPath = !string.IsNullOrWhiteSpace(checkoutRoot)
                ? Path.Combine(checkoutRoot, file.Path.Replace('/', Path.DirectorySeparatorChar))
                : null;
            var canOpenLocal = !string.IsNullOrWhiteSpace(localPath) && File.Exists(localPath);
            var fileItem = new TaskDeliveryDiffFileItem(
                entry,
                remoteFileUrl: file.BlobUrl,
                localFilePath: localPath,
                onViewedChanged: FileViewedChanged,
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

        SetDiffSummary(items, totalIns, totalDel);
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

        CodeDiffNavigationHelper.RebuildTree(FileTreeItems, FilteredDiffFiles);
    }

    protected override void ApplyDiffFilter()
    {
        var matching = CodeDiffNavigationHelper.FilterFiles(DiffFiles, DiffFilterText, matchDisplayPath: false);
        WorkspaceNavigationBuilder.Reconcile(FilteredDiffFiles, matching);
        UpdateDiffNavigation(matching);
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