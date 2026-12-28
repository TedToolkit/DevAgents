// -----------------------------------------------------------------------
// <copyright file="ProjectIssuesViewModel.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Globalization;
using System.Text;

using CommunityToolkit.Mvvm.ComponentModel;

using DevAgents.Application.Contracts.Dtos;
using DevAgents.Desktop.Models;
using DevAgents.Desktop.Services;

namespace DevAgents.Desktop.ViewModels;

internal sealed partial class ProjectIssuesViewModel : ObservableObject
{
    private readonly Func<ObservedIssue?> _getSelectedIssue;

    private readonly Func<ProjectObservation?> _getSelectedProject;

    private readonly Func<IReadOnlyList<TaskOverview>> _getProjectTasks;

    private readonly Func<IReadOnlyList<TaskPreparationItem>> _getPreparationRequests;

    private readonly Func<ChatContext?> _getProjectChatContext;

    private readonly Action<string> _setAnnotationDiagnostic;

    private readonly Action<bool> _loadAnnotation;

    private long? _detailNativeId;

    public ProjectIssuesViewModel(
        Func<ObservedIssue?> getSelectedIssue,
        Func<ProjectObservation?> getSelectedProject,
        Func<IReadOnlyList<TaskOverview>> getProjectTasks,
        Func<IReadOnlyList<TaskPreparationItem>> getPreparationRequests,
        Func<ChatContext?> getProjectChatContext,
        Action<string> setAnnotationDiagnostic,
        Action<bool> loadAnnotation)
    {
        ArgumentNullException.ThrowIfNull(getSelectedIssue);
        ArgumentNullException.ThrowIfNull(getSelectedProject);
        ArgumentNullException.ThrowIfNull(getProjectTasks);
        ArgumentNullException.ThrowIfNull(getPreparationRequests);
        ArgumentNullException.ThrowIfNull(getProjectChatContext);
        ArgumentNullException.ThrowIfNull(setAnnotationDiagnostic);
        ArgumentNullException.ThrowIfNull(loadAnnotation);

        _getSelectedIssue = getSelectedIssue;
        _getSelectedProject = getSelectedProject;
        _getProjectTasks = getProjectTasks;
        _getPreparationRequests = getPreparationRequests;
        _getProjectChatContext = getProjectChatContext;
        _setAnnotationDiagnostic = setAnnotationDiagnostic;
        _loadAnnotation = loadAnnotation;
    }

    [ObservableProperty]
    public partial IReadOnlyList<ManagedIssue> ManagedIssues { get; set; } = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IssueChatContext))]
    [NotifyPropertyChangedFor(nameof(CanOpenIssueChat))]
    public partial bool IsIssueDetailOpen { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IssueChatContext))]
    [NotifyPropertyChangedFor(nameof(CanOpenIssueChat))]
    [NotifyPropertyChangedFor(nameof(IssueDetailReference))]
    [NotifyPropertyChangedFor(nameof(IssueHistoryText))]
    public partial ManagedIssue? DetailIssue { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IssueDetailNativeReference))]
    [NotifyPropertyChangedFor(nameof(IssueLinkedTasks))]
    [NotifyPropertyChangedFor(nameof(IssueLinkedTaskText))]
    [NotifyPropertyChangedFor(nameof(IssuePreparationRequests))]
    [NotifyPropertyChangedFor(nameof(HasIssuePreparationRequests))]
    [NotifyPropertyChangedFor(nameof(IssueRelationships))]
    [NotifyPropertyChangedFor(nameof(HasIssueRelationships))]
    [NotifyPropertyChangedFor(nameof(IssueRelationshipsIncomplete))]
    public partial ObservedIssue? IssueDetailSource { get; set; }

    public IReadOnlyList<IssueRelationshipRow> IssueRelationships { get; private set; } = [];

    public bool HasIssueRelationships
    {
        get
        {
            return IssueRelationships.Count > 0;
        }
    }

    partial void OnIssueDetailSourceChanged(ObservedIssue? value)
    {
        IssueRelationships = IssueRelationshipRow.Create(value?.Issue);
    }

    public bool IssueRelationshipsIncomplete
    {
        get
        {
            return IssueDetailSource is { } source && (source.Issue.Relationships is { } links
                ? !links.IsComplete : _getSelectedProject()?.Registration.Identity.Provider == RepositoryPlatform.GitHub);
        }
    }

    public bool CanOpenIssueDetail
    {
        get
        {
            return _getSelectedIssue() is not null;
        }
    }

    public bool CanOpenIssueChat
    {
        get
        {
            return IssueChatContext is not null;
        }
    }

    public string IssueDetailReference
    {
        get
        {
            return DetailIssue?.Reference ?? "—";
        }
    }

    public string IssueDetailNativeReference
    {
        get
        {
            return IssueDetailSource is { Issue: { } issue, }
                ? $"#{issue.Number.ToString(CultureInfo.InvariantCulture)}" : "—";
        }
    }

    public IReadOnlyList<TaskOverview> IssueLinkedTasks
    {
        get
        {
            return _getProjectTasks().Where(task =>
                task.Task.Current.Sources.Any(source => source.Source.IssueId == _detailNativeId)).ToArray();
        }
    }

    public IReadOnlyList<TaskPreparationItem> IssuePreparationRequests
    {
        get
        {
            return IssueDetailSource is { } issue ? _getPreparationRequests().Where(item =>
                item.Request.Sources.Any(source => source.IssueId == issue.Issue.Id)).ToArray() : [];
        }
    }

    public bool HasIssuePreparationRequests
    {
        get
        {
            return IssuePreparationRequests.Count > 0;
        }
    }

    public string IssueLinkedTaskText
    {
        get
        {
            var text = new StringBuilder();
            foreach (var task in IssueLinkedTasks)
            {
                var status = TaskStatusPresentation.Text(TaskStatusPresentation.Resolve(task));
                text.AppendLine(CultureInfo.CurrentCulture,
                    $"{task.Task.DisplayReference} · {status} · {task.Task.Current.Title}");
                foreach (var source in task.Task.Current.Sources.Where(item => item.Source.IssueId == _detailNativeId))
                {
                    text.AppendLine(CultureInfo.CurrentCulture, $"  {Localization.Issues.SourceRevision}: {source.Source.Revision}");
                    if (source.Definition is { } definition)
                    {
                        var revisionLabel = Localization.Tasks.DefinitionRevision;
                        text.AppendLine(CultureInfo.CurrentCulture,
                            $"  {Localization.Issues.Definition} #{definition.IssueId} · {revisionLabel} {definition.Version}");
                    }

                    foreach (var coverage in source.Coverage)
                    {
                        text.AppendLine(CultureInfo.CurrentCulture,
                            $"  {coverage.RequirementId} → {string.Join(", ", coverage.CriterionIds)}");
                        foreach (var criterion in task.Task.Current.AcceptanceCriteria.Where(item
                            => coverage.CriterionIds.Contains(item.Id)))
                        {
                            text.AppendLine(CultureInfo.CurrentCulture, $"    {criterion.Id} · {criterion.Outcome}");
                        }
                    }
                }

                if (!string.IsNullOrWhiteSpace(task.Blocker))
                {
                    text.AppendLine(task.Blocker);
                }
            }

            return text.ToString().TrimEnd();
        }
    }

    public string IssueHistoryText
    {
        get
        {
            if (DetailIssue is not { } issue)
            {
                return "";
            }

            var text = new StringBuilder();
            foreach (var version in issue.Definitions.Reverse())
            {
                var provenance = version.Provenance;
                text.AppendLine(CultureInfo.CurrentCulture,
                    $"{Localization.Tasks.DefinitionRevision} {version.Version} · {provenance.CreatedAt.ToLocalTime():g}")
                    .AppendLine(CultureInfo.CurrentCulture,
                        $"{Localization.Issues.SourceRevision}: {version.Source.Revision} · {provenance.Branch}")
                    .AppendLine(CultureInfo.CurrentCulture, $"{Localization.Tasks.PlanningCommit}: {provenance.TargetRevision}");
                if (provenance.Imported)
                {
                    text.AppendLine(Localization.Issues.ImportedDefinition);
                }
                else
                {
                    text.AppendLine(CultureInfo.CurrentCulture, $"{provenance.Runtime} · {provenance.ModelId} · {provenance.RunId}");
                }

                if (!string.IsNullOrWhiteSpace(provenance.Guidance))
                {
                    text.AppendLine(provenance.Guidance);
                }
            }

            text.AppendLine().AppendLine(Localization.Issues.NativeHistory);
            foreach (var observation in issue.Observations.Reverse())
            {
                text.AppendLine(CultureInfo.CurrentCulture, $"{observation.Issue.UpdatedAt.ToLocalTime():g} · {observation.Revision}");
            }

            return text.ToString().TrimEnd();
        }
    }

    internal ChatContext? IssueChatContext
    {
        get
        {
            return IsIssueDetailOpen && DetailIssue is { } issue && _getProjectChatContext() is { } context
                ? context with { IssueId = issue.Id, } : null;
        }
    }

    internal void ResetDetail()
    {
        _detailNativeId = null;
        IsIssueDetailOpen = false;
        DetailIssue = null;
        IssueDetailSource = null;
        _setAnnotationDiagnostic("");
        _loadAnnotation(true);
    }

    internal void OpenDetail(long nativeId)
    {
        _detailNativeId = nativeId;
        UpdateDetail(true);
        IsIssueDetailOpen = true;
    }

    internal void UpdateDetail(bool showCurrent)
    {
        if (_detailNativeId is not { } id)
        {
            return;
        }

        DetailIssue = ManagedIssues.FirstOrDefault(item => item.Source.Issue.Id == id);
        IssueDetailSource = _getSelectedProject()?.Issues.Issues.FirstOrDefault(item => item.Issue.Id == id) ?? DetailIssue?.Source;
        _loadAnnotation(showCurrent);
        OnPropertyChanged(nameof(IssueLinkedTasks));
        OnPropertyChanged(nameof(IssueLinkedTaskText));
    }

    internal void Clear()
    {
        ManagedIssues = [];
        ResetDetail();
    }

    internal void RefreshLocalization()
    {
        IssueRelationships = IssueRelationshipRow.Create(IssueDetailSource?.Issue);
        OnPropertyChanged(nameof(IssueRelationships));
        OnPropertyChanged(nameof(IssueHistoryText));
        OnPropertyChanged(nameof(IssueLinkedTaskText));
    }
}