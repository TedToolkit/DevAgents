// -----------------------------------------------------------------------
// <copyright file="WorkspaceBrowserViewModel.Diagnostics.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Collections.ObjectModel;
using System.ComponentModel;

using DevAgents.Application.Contracts.Dtos;
using DevAgents.Desktop.Models;
using DevAgents.Desktop.Services;

namespace DevAgents.Desktop.ViewModels;

internal sealed partial class WorkspaceBrowserViewModel
{
    private DiagnosticSeverity _preparationMessageSeverity = DiagnosticSeverity.Info;

    public ObservableCollection<ScopeDiagnostic> ScopeDiagnostics { get; } = [];

    public bool HasScopeDiagnostics
    {
        get
        {
            return ScopeDiagnostics.Count > 0;
        }
    }

    public int ScopeDiagnosticCount
    {
        get
        {
            return ScopeDiagnostics.Count;
        }
    }

    public bool HasErrorDiagnostics
    {
        get
        {
            return ScopeDiagnostics.FirstOrDefault()?.IsError == true;
        }
    }

    public bool HasWarningDiagnostics
    {
        get
        {
            return ScopeDiagnostics.FirstOrDefault()?.IsWarning == true;
        }
    }

    public bool HasInfoDiagnostics
    {
        get
        {
            return ScopeDiagnostics.FirstOrDefault()?.IsInfo == true;
        }
    }

    protected override void OnPropertyChanged(PropertyChangedEventArgs e)
    {
        base.OnPropertyChanged(e);
        if (e.PropertyName is not (nameof(Status) or nameof(IsBusy) or nameof(SelectedProject) or nameof(SelectedEntry)
            or nameof(IssueStatus) or nameof(GuidanceStatus) or nameof(PreparationMessage) or nameof(ReviewDiagnostic)
            or nameof(ObjectReferenceDiagnostic) or nameof(IssueAnalysisDiagnostic) or nameof(DetailIssue) or nameof(IsIssueDetailOpen)))
        {
            return;
        }

        RefreshScopeDiagnostics();
    }

    private void SetPreparationMessage(string message, DiagnosticSeverity severity)
    {
        _preparationMessageSeverity = severity;
        PreparationMessage = message;
        RefreshScopeDiagnostics();
    }

    private static DiagnosticSeverity PreparationSeverity(PreparationStatus status)
    {
        return status switch
        {
            PreparationStatus.Failed => DiagnosticSeverity.Error,
            PreparationStatus.NeedsInput or PreparationStatus.Interrupted => DiagnosticSeverity.Warning,
            _ => DiagnosticSeverity.Info,
        };
    }

    private void RefreshScopeDiagnostics()
    {
        var messages = new List<ScopeDiagnostic>();
        void Add(string? message, DiagnosticSeverity severity)
        {
            if (string.IsNullOrWhiteSpace(message))
            {
                return;
            }

            messages.Add(new(severity, message));
        }

        Add(Status, IsBusy ? DiagnosticSeverity.Info : DiagnosticSeverity.Error);
        if (SelectedProject is { } project)
        {
            var issueSeverity = project.Issues.State switch
            {
                IssueSyncState.Disconnected or IssueSyncState.Unavailable => DiagnosticSeverity.Error,
                IssueSyncState.Stale => DiagnosticSeverity.Warning,
                _ => DiagnosticSeverity.Info,
            };
            Add(project.Issues.Diagnostic ?? IssueStatus, issueSeverity);
            Add(project.Diagnostic, DiagnosticSeverity.Warning);
            if (project.Guidance?.RevisionAvailable != true && project.Issues.State == IssueSyncState.Fresh)
            {
                Add(GuidanceStatus, DiagnosticSeverity.Warning);
            }
        }
        else
        {
            Add(IssueStatus, SelectedEntry?.Checkout?.Diagnostic is null ? DiagnosticSeverity.Info : DiagnosticSeverity.Warning);
        }

        Add(PreparationMessage, _preparationMessageSeverity);
        Add(ReviewDiagnostic, DiagnosticSeverity.Error);
        Add(ObjectReferenceDiagnostic, DiagnosticSeverity.Warning);
        Add(IssueAnalysisDiagnostic, DiagnosticSeverity.Error);
        if (IsIssueDetailOpen)
        {
            Add(DetailIssue?.Diagnostic, DiagnosticSeverity.Warning);
        }

        var desired = messages.OrderBy(item => item.Severity).DistinctBy(item => item.Message).ToArray();
        if (ScopeDiagnostics.SequenceEqual(desired))
        {
            return;
        }

        WorkspaceNavigationBuilder.Reconcile(ScopeDiagnostics, desired);
        OnPropertyChanged(nameof(HasScopeDiagnostics));
        OnPropertyChanged(nameof(ScopeDiagnosticCount));
        OnPropertyChanged(nameof(HasErrorDiagnostics));
        OnPropertyChanged(nameof(HasWarningDiagnostics));
        OnPropertyChanged(nameof(HasInfoDiagnostics));
    }
}