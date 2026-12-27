// -----------------------------------------------------------------------
// <copyright file="WorkspaceBrowserViewModel.Issues.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Globalization;
using System.Text;

using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

using DevAgents.Application.Contracts.Dtos;
using DevAgents.Desktop.Models;
using DevAgents.Desktop.Services;

namespace DevAgents.Desktop.ViewModels;

internal sealed partial class WorkspaceBrowserViewModel
{
    private long? _detailNativeId;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(TaskDetailSources))]
    [NotifyPropertyChangedFor(nameof(TaskDetailAcceptance))]
    public partial IReadOnlyList<ManagedIssue> ManagedIssues { get; set; } = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IssueChatContext))]
    [NotifyPropertyChangedFor(nameof(CanOpenIssueChat))]
    [NotifyPropertyChangedFor(nameof(ShowProjectOverview))]
    public partial bool IsIssueDetailOpen { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IssueChatContext))]
    [NotifyPropertyChangedFor(nameof(CanOpenIssueChat))]
    [NotifyPropertyChangedFor(nameof(IssueDetailReference))]
    [NotifyPropertyChangedFor(nameof(IssueHistoryText))]
    [NotifyPropertyChangedFor(nameof(CanEditIssueAnnotations))]
    public partial ManagedIssue? DetailIssue { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IssueDetailNativeReference))]
    [NotifyPropertyChangedFor(nameof(IssueLinkedTasks))]
    [NotifyPropertyChangedFor(nameof(IssueLinkedTaskText))]
    [NotifyPropertyChangedFor(nameof(IssuePreparationRequests))]
    [NotifyPropertyChangedFor(nameof(HasIssuePreparationRequests))]
    public partial ObservedIssue? IssueDetailSource { get; set; }

    public bool CanOpenIssueDetail
    {
        get
        {
            return SelectedIssue is not null;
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
            return ProjectTasks.Where(task =>
                task.Task.Current.Sources.Any(source => source.Source.IssueId == _detailNativeId)).ToArray();
        }
    }

    public IReadOnlyList<TaskPreparationItem> IssuePreparationRequests
    {
        get
        {
            return IssueDetailSource is { } issue ? PreparationRequests.Where(item =>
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
            return IsIssueDetailOpen && DetailIssue is { } issue && ProjectChatContext is { } context
                ? context with { IssueId = issue.Id, } : null;
        }
    }

    internal Task RefreshManagedIssueDataAsync()
    {
        return LoadManagedIssueDataAsync();
    }

    [RelayCommand]
    private void OpenIssueDetail()
    {
        if (!HasConnectedProject || SelectedIssue is not { } source)
        {
            return;
        }

        ShowIssueDetail(source.Issue.Id);
    }

    [RelayCommand]
    private void CloseIssueDetail()
    {
        ResetIssueDetail();
        RecordNavigation();
    }

    private void ResetIssueDetail()
    {
        _detailNativeId = null;
        IsIssueDetailOpen = false;
        DetailIssue = null;
        IssueDetailSource = null;
        IssueAnnotationDiagnostic = "";
        LoadIssueAnnotation(true);
    }

    internal async Task<bool> NavigateToManagedIssueAsync(int id)
    {
        var registration = SelectedProject?.Registration;
        var root = RootDirectory;
        await LoadManagedIssueDataAsync().ConfigureAwait(true);
        if (!HasConnectedProject || registration is null || !SamePresentationScope(root, registration)
            || ManagedIssues.FirstOrDefault(issue => issue.Id == id) is not { } issue)
        {
            return false;
        }

        SelectedProjectTab = ProjectTabIndex.ISSUES;
        ShowIssueDetail(issue.Source.Issue.Id);
        return true;
    }

    private void ShowIssueDetail(long nativeId)
    {
        ResetTaskDetail();
        _detailNativeId = nativeId;
        UpdateIssueDetail(true);
        IsIssueDetailOpen = true;
        RecordNavigation();
    }

    private Task LoadManagedIssueDataAsync(bool reuse = false)
    {
        if (_managedIssueService is null || SelectedProject is not { } project || _activeProjectPage is not { } page)
        {
            ManagedIssues = [];
            return Task.CompletedTask;
        }

        return ReadProjectContentAsync(page, project.Registration, page.ManagedIssues, nameof(page.ManagedIssues),
            () => _managedIssueService.ReadAsync(project.Registration.Identity, CancellationToken.None), reuse,
            issues =>
            {
                ManagedIssues = issues;
                UpdateIssueDetail(false);
                if (string.IsNullOrWhiteSpace(Search))
                {
                    return;
                }

                FilterIssues();
            });
    }

    private void UpdateIssueDetail(bool showCurrent)
    {
        if (_detailNativeId is not { } id)
        {
            return;
        }

        DetailIssue = ManagedIssues.FirstOrDefault(item => item.Source.Issue.Id == id);
        IssueDetailSource = SelectedProject?.Issues.Issues.FirstOrDefault(item => item.Issue.Id == id) ?? DetailIssue?.Source;
        LoadIssueAnnotation(showCurrent);
        OnPropertyChanged(nameof(IssueLinkedTasks));
        OnPropertyChanged(nameof(IssueLinkedTaskText));
    }

    private void ClearManagedIssueData()
    {
        ManagedIssues = [];
        ResetIssueDetail();
    }

    private void RefreshIssueLocalization()
    {
        OnPropertyChanged(nameof(IssueHistoryText));
        OnPropertyChanged(nameof(IssueLinkedTaskText));
    }
}