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

using Material.Icons;

namespace DevAgents.Desktop.ViewModels;

internal sealed partial class WorkspaceBrowserViewModel
{
    private readonly DiagnosticState _applicationDiagnostics = new();

    private DiagnosticSeverity _preparationMessageSeverity = DiagnosticSeverity.Info;

    private bool _restoringScopeDiagnostics;

    public ObservableCollection<ScopeDiagnostic> ScopeDiagnostics { get; } = [];

    public bool HasScopeDiagnostics
    {
        get
        {
            return ScopeDiagnostics.Count > 0;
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
            or nameof(SelectedGroup) or nameof(IsAtRoot)
            or nameof(IssueStatus) or nameof(GuidanceStatus) or nameof(PreparationMessage) or nameof(ReviewDiagnostic)
            or nameof(ObjectReferenceDiagnostic) or nameof(IssueAnnotationDiagnostic) or nameof(DetailIssue) or nameof(IsIssueDetailOpen)))
        {
            return;
        }

        RecordScopeAction(e.PropertyName);
        RefreshScopeDiagnostics();
    }

    private void SetPreparationMessage(string message, DiagnosticSeverity severity)
    {
        _preparationMessageSeverity = severity;
        PreparationMessage = message;
        RecordScopeAction(nameof(PreparationMessage));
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
        if (_restoringScopeDiagnostics)
        {
            return;
        }

        var messages = SelectedEntry is { } entry ? entry.ReadDiagnostics().ToList() : CurrentDiagnosticState().Actions.ToList();
        if (IsAggregateScope)
        {
            messages.AddRange(ReadDescendantDiagnostics());
        }

        if (!string.IsNullOrWhiteSpace(IssueStatus) && SelectedProject?.Issues.Diagnostic is null)
        {
            messages.Add(new(DiagnosticSeverity.Info, IssueStatus));
        }

        if (IsIssueDetailOpen && DetailIssue?.Diagnostic is { Length: > 0, } detailDiagnostic)
        {
            messages.Add(new(DiagnosticSeverity.Warning, detailDiagnostic));
        }

        var desired = messages.OrderBy(item => item.Severity)
            .DistinctBy(item => (item.SourceName, item.SourceFullName, item.Message)).ToArray();
        if (ScopeDiagnostics.SequenceEqual(desired))
        {
            return;
        }

        WorkspaceNavigationBuilder.Reconcile(ScopeDiagnostics, desired);
        OnPropertyChanged(nameof(HasScopeDiagnostics));
        OnPropertyChanged(nameof(HasErrorDiagnostics));
        OnPropertyChanged(nameof(HasWarningDiagnostics));
        OnPropertyChanged(nameof(HasInfoDiagnostics));
    }

    private DiagnosticState CurrentDiagnosticState()
    {
        return SelectedEntry?.Diagnostics ?? CanonicalDiagnosticGroup()?.Diagnostics
            ?? (IsAtRoot ? null : ActiveWorkspaceNode?.Diagnostics) ?? _applicationDiagnostics;
    }

    private WorkspaceProjectGroup? CanonicalDiagnosticGroup()
    {
        return SelectedGroup is { } selected
            ? Groups.SelectMany(group => group.AllGroups).FirstOrDefault(group => group.Key == selected.Key) ?? selected
            : null;
    }

    private void RecordScopeAction(string? source)
    {
        if (_restoringScopeDiagnostics)
        {
            return;
        }

        var state = CurrentDiagnosticState();
        var changed = source switch
        {
            nameof(Status) => state.SetAction(nameof(Status), Status, IsBusy ? DiagnosticSeverity.Info : DiagnosticSeverity.Error),
            nameof(IsBusy) when state.MatchesAction(nameof(Status), Status) =>
                state.SetAction(nameof(Status), Status, IsBusy ? DiagnosticSeverity.Info : DiagnosticSeverity.Error),
            nameof(PreparationMessage) => state.SetAction(nameof(PreparationMessage), PreparationMessage, _preparationMessageSeverity),
            nameof(ReviewDiagnostic) => state.SetAction(nameof(ReviewDiagnostic), ReviewDiagnostic, DiagnosticSeverity.Error),
            nameof(ObjectReferenceDiagnostic) => state.SetAction(nameof(ObjectReferenceDiagnostic), ObjectReferenceDiagnostic,
                DiagnosticSeverity.Warning),
            nameof(IssueAnnotationDiagnostic) => state.SetAction(nameof(IssueAnnotationDiagnostic), IssueAnnotationDiagnostic,
                DiagnosticSeverity.Error),
            _ => false,
        };
        if (!changed)
        {
            return;
        }

        SelectedEntry?.RefreshDiagnostics();
    }

    private IEnumerable<ScopeDiagnostic> ReadDescendantDiagnostics()
    {
        foreach (var root in IsAtRoot ? WorkspaceNodes : WorkspaceNodes.Where(node => SameWorkspacePath(node.Path, RootDirectory)))
        {
            if (!IsAtRoot && CanonicalDiagnosticGroup() is { } selected)
            {
                foreach (var item in ReadGroupDiagnostics(selected, root.Name, false))
                {
                    yield return item;
                }

                continue;
            }

            if (IsAtRoot)
            {
                foreach (var item in root.Diagnostics.Actions)
                {
                    yield return item with
                    {
                        SourceName = root.Name,
                        SourceFullName = root.Name,
                        SourceIcon = MaterialIconKind.FolderOutline,
                    };
                }
            }

            foreach (var item in root.Groups.SelectMany(group => ReadGroupDiagnostics(group, root.Name, true)))
            {
                yield return item;
            }
        }
    }

    private static IEnumerable<ScopeDiagnostic> ReadGroupDiagnostics(WorkspaceProjectGroup group, string workspace, bool includeGroup)
    {
        if (includeGroup)
        {
            foreach (var diagnostic in group.Diagnostics.Actions)
            {
                yield return diagnostic with
                {
                    SourceName = group.Name,
                    SourceFullName = $"{workspace}/{group.NamespacePath}",
                    SourceIcon = group.Icon,
                    SourceAvatar = group.Avatar,
                };
            }
        }

        foreach (var project in group.Projects)
        {
            foreach (var diagnostic in project.ReadDiagnostics())
            {
                yield return diagnostic with
                {
                    SourceName = project.DisplayName,
                    SourceFullName = $"{workspace}/{project.FullName ?? project.DisplayName}",
                    SourceIcon = project.Icon,
                    SourceAvatar = project.Avatar,
                };
            }
        }

        foreach (var diagnostic in group.Subgroups.SelectMany(child => ReadGroupDiagnostics(child, workspace, true)))
        {
            yield return diagnostic;
        }
    }
}