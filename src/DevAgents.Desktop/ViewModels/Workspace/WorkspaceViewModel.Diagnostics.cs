// -----------------------------------------------------------------------
// <copyright file="WorkspaceViewModel.Diagnostics.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;

using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

using DevAgents.Application.Contracts.Dtos;
using DevAgents.Desktop.Services;

using Microsoft.Extensions.Logging;

namespace DevAgents.Desktop.ViewModels;

internal sealed partial class WorkspaceViewModel
{
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsBugCategorySelected))]
    [NotifyPropertyChangedFor(nameof(IsAiQualityCategorySelected))]
    [NotifyPropertyChangedFor(nameof(IsUiUxCategorySelected))]
    [NotifyPropertyChangedFor(nameof(IsPerformanceCategorySelected))]
    [NotifyPropertyChangedFor(nameof(IsOtherCategorySelected))]
    public partial DiagnosticFeedbackCategory DiagnosticCategory { get; set; } = DiagnosticFeedbackCategory.Bug;

    [ObservableProperty]
    public partial string DiagnosticNote { get; set; } = "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanCaptureDiagnostics))]
    public partial bool IsCapturingDiagnostics { get; set; }

    [ObservableProperty]
    public partial string DiagnosticContextPreview { get; set; } = "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasLastDiagnosticSnapshot))]
    public partial DiagnosticSnapshotResult? LastDiagnosticSnapshot { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasDiagnosticError))]
    public partial string? DiagnosticErrorMessage { get; set; }

    public bool CanCaptureDiagnostics
    {
        get
        {
            return _diagnostics is not null && !IsCapturingDiagnostics;
        }
    }

    public bool HasLastDiagnosticSnapshot
    {
        get
        {
            return LastDiagnosticSnapshot is not null;
        }
    }

    public bool HasDiagnosticError
    {
        get
        {
            return !string.IsNullOrWhiteSpace(DiagnosticErrorMessage);
        }
    }

    public bool IsBugCategorySelected
    {
        get
        {
            return DiagnosticCategory == DiagnosticFeedbackCategory.Bug;
        }
    }

    public bool IsAiQualityCategorySelected
    {
        get
        {
            return DiagnosticCategory == DiagnosticFeedbackCategory.AiQuality;
        }
    }

    public bool IsUiUxCategorySelected
    {
        get
        {
            return DiagnosticCategory == DiagnosticFeedbackCategory.UiUx;
        }
    }

    public bool IsPerformanceCategorySelected
    {
        get
        {
            return DiagnosticCategory == DiagnosticFeedbackCategory.Performance;
        }
    }

    public bool IsOtherCategorySelected
    {
        get
        {
            return DiagnosticCategory == DiagnosticFeedbackCategory.Other;
        }
    }

    public void RefreshDiagnosticContextPreview()
    {
        DiagnosticErrorMessage = null;
        var context = BuildCurrentDiagnosticUiContext();
        var parts = new List<string>();
        if (!string.IsNullOrWhiteSpace(context.BreadcrumbPath))
        {
            parts.Add(context.BreadcrumbPath);
        }
        else if (!string.IsNullOrWhiteSpace(context.WorkspaceTitle))
        {
            parts.Add(context.WorkspaceTitle);
        }

        if (!string.IsNullOrWhiteSpace(context.ActiveSurface))
        {
            var surface = string.IsNullOrWhiteSpace(context.ActiveSubTab)
                ? context.ActiveSurface
                : $"{context.ActiveSurface} ({context.ActiveSubTab})";
            parts.Add(surface);
        }

        if (!string.IsNullOrWhiteSpace(context.ObjectReference))
        {
            parts.Add(context.ObjectReference);
        }

        DiagnosticContextPreview = parts.Count > 0
            ? string.Join(" · ", parts)
            : Localization.Diagnostics.EmptyContext;
    }

    public async Task<DiagnosticSnapshotResult?> CaptureDiagnosticSnapshotAsync(CancellationToken cancellationToken)
    {
        if (_diagnostics is null || IsCapturingDiagnostics)
        {
            return null;
        }

        IsCapturingDiagnostics = true;
        DiagnosticErrorMessage = null;
        try
        {
            RefreshDiagnosticContextPreview();
            var context = BuildCurrentDiagnosticUiContext();
            var result = await _diagnostics.CaptureSnapshotAsync(
                new DiagnosticSnapshotRequest(
                    context,
                    DiagnosticCategory,
                    string.IsNullOrWhiteSpace(DiagnosticNote) ? null : DiagnosticNote.Trim()),
                cancellationToken).ConfigureAwait(true);
            LastDiagnosticSnapshot = result;
            DiagnosticNote = "";
            return result;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            if (_logger is not null)
            {
                LogDiagnosticCaptureFailed(_logger, ex);
            }

            DiagnosticErrorMessage = Localization.Diagnostics.CaptureFailed
                .Replace("{0}", ex.Message, StringComparison.Ordinal);
            return null;
        }
        finally
        {
            IsCapturingDiagnostics = false;
        }
    }

    internal DiagnosticUiContext BuildCurrentDiagnosticUiContext()
    {
        var selectedProject = Browser.SelectedEntry;
        var activeSurface = ResolveActiveSurface();
        var activeSubTab = ResolveActiveSubTab();
        string? objectKind = null;
        int? objectId = null;
        string? objectReference = null;
        string? objectTitle = null;

        if (Browser.IsTaskDetailOpen)
        {
            objectKind = "Task";
            objectReference = Browser.TaskDetailReference;
            objectId = TryParseObjectId(Browser.TaskDetailReference);
            objectTitle = Browser.ViewedTaskDefinition?.Title;
        }
        else if (Browser.IsIssueDetailOpen)
        {
            objectKind = "Issue";
            objectReference = Browser.IssueDetailReference;
            objectId = (int?)Browser.IssueDetailSource?.Issue.Id ?? TryParseObjectId(Browser.IssueDetailReference);
            objectTitle = Browser.IssueDetailSource?.Issue.Title;
        }

        var breadcrumbParts = new List<string>();
        if (Browser.IsViewingWorkspace && !string.IsNullOrWhiteSpace(Browser.Title))
        {
            breadcrumbParts.Add(Browser.Title);
        }

        foreach (var crumb in HeaderBreadcrumbs)
        {
            if (!string.IsNullOrWhiteSpace(crumb.Label))
            {
                breadcrumbParts.Add(crumb.Label);
            }
        }

        var runtimeSummary = RuntimeUsageIndicators.Count > 0
            ? string.Join(", ", RuntimeUsageIndicators.Select(item => $"{item.Runtime}: {item.Tooltip}"))
            : null;

        var statusText = !string.IsNullOrWhiteSpace(Browser.LiveWorkflowProgressText)
            ? Browser.LiveWorkflowProgressText
            : ActivityTickerText;

        var projectRepoPath = selectedProject is not null && !string.IsNullOrWhiteSpace(Browser.RootDirectory)
            ? Path.GetFullPath(selectedProject.RelativePath, Browser.RootDirectory)
            : null;

        return new(
            WorkspaceRoot: Browser.RootDirectory,
            WorkspaceTitle: Browser.Title,
            ProjectName: selectedProject?.FullName ?? selectedProject?.DisplayName,
            ProjectRepositoryPath: projectRepoPath,
            ProjectStateId: selectedProject?.Project?.Registration.ProjectStateId,
            ActiveSurface: activeSurface,
            ActiveSubTab: activeSubTab,
            ObjectKind: objectKind,
            ObjectId: objectId,
            ObjectReference: objectReference,
            ObjectTitle: objectTitle,
            BreadcrumbPath: breadcrumbParts.Count > 0 ? string.Join(" / ", breadcrumbParts) : null,
            IsChatOpen: ShowWorkspaceChat,
            ChatScopeTitle: ChatScopeTitle,
            ActiveStatusText: statusText,
            RuntimeSummary: runtimeSummary);
    }

    private string ResolveActiveSurface()
    {
        if (Browser.ShowWelcome)
        {
            return "Welcome";
        }

        if (ShowReviews)
        {
            return "Reviews";
        }

        if (Browser.IsTaskDetailOpen)
        {
            return "TaskDetail";
        }

        if (Browser.IsIssueDetailOpen)
        {
            return "IssueDetail";
        }

        if (Browser.IsReviewDetailOpen)
        {
            return "ReviewDetail";
        }

        if (Browser.HasProject)
        {
            return Browser.SelectedProjectTab switch
            {
                0 => "ProjectIssues",
                1 => "ProjectTasks",
                2 => "ProjectReviews",
                3 => "ProjectSettings",
                4 => "ProjectSetup",
                _ => $"ProjectTab{Browser.SelectedProjectTab}",
            };
        }

        return "WorkspaceOverview";
    }

    private string? ResolveActiveSubTab()
    {
        if (!Browser.IsTaskDetailOpen)
        {
            return null;
        }

        return Browser.TaskDetailTab switch
        {
            0 => "Definition",
            1 => "Workflow",
            2 => "Delivery",
            _ => $"Tab{Browser.TaskDetailTab}",
        };
    }

    private static int? TryParseObjectId(string? reference)
    {
        if (string.IsNullOrWhiteSpace(reference))
        {
            return null;
        }

        var trimmed = reference.Trim().TrimStart('#', '&', '!');
        return int.TryParse(trimmed, NumberStyles.Integer, CultureInfo.InvariantCulture, out var id)
            ? id
            : null;
    }

    [RelayCommand]
    private void SelectDiagnosticCategory(DiagnosticFeedbackCategory category)
    {
        DiagnosticCategory = category;
    }

    [RelayCommand]
    private void OpenDiagnosticBundleFolder()
    {
        OpenFolderInShell(LastDiagnosticSnapshot?.BundleDirectory ?? _diagnostics?.DiagnosticsDirectory);
    }

    [RelayCommand]
    private void OpenLogsFolder()
    {
        OpenFolderInShell(_diagnostics?.LogsDirectory);
    }

    [RelayCommand]
    private void OpenDiagnosticsRootFolder()
    {
        OpenFolderInShell(_diagnostics?.DiagnosticsDirectory);
    }

    private static void OpenFolderInShell(string? directory)
    {
        if (string.IsNullOrWhiteSpace(directory))
        {
            return;
        }

        try
        {
            Directory.CreateDirectory(directory);
            using var process = Process.Start(new ProcessStartInfo(directory) { UseShellExecute = true, });
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or Win32Exception)
        {
            // Best-effort shell open only.
        }
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Failed to capture diagnostic snapshot.")]
    private static partial void LogDiagnosticCaptureFailed(ILogger logger, Exception exception);
}