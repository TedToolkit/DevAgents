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

namespace DevAgents.Desktop.ViewModels;

internal sealed partial class WorkspaceBrowserViewModel
{
    private long _issueReadGeneration;

    private long _issueDetailReadGeneration;

    private long? _detailNativeId;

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
    [NotifyPropertyChangedFor(nameof(IssueAnalysisStatus))]
    [NotifyPropertyChangedFor(nameof(CanAnalyzeIssue))]
    [NotifyPropertyChangedFor(nameof(IssueHistoryText))]
    [NotifyPropertyChangedFor(nameof(IssueDiscussionStatus))]
    public partial ManagedIssue? DetailIssue { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IssueDetailNativeReference))]
    [NotifyPropertyChangedFor(nameof(IssueAnalysisStatus))]
    [NotifyPropertyChangedFor(nameof(IssueLinkedTasks))]
    [NotifyPropertyChangedFor(nameof(IssueLinkedTaskText))]
    [NotifyPropertyChangedFor(nameof(CanPrepareDetailIssue))]
    public partial ObservedIssue? IssueDetailSource { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IssueDefinitionText))]
    public partial IssueDefinition? ViewedIssueDefinition { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanAnalyzeIssue))]
    [NotifyPropertyChangedFor(nameof(CanPrepareDetailIssue))]
    public partial bool IssueAnalysisBusy { get; set; }

    [ObservableProperty]
    public partial string IssueAnalysisGuidance { get; set; } = "";

    [ObservableProperty]
    public partial string IssueAnalysisDiagnostic { get; set; } = "";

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

    public string IssueAnalysisStatus
    {
        get
        {
            if (DetailIssue?.Current is { } current && IssueDetailSource?.Reference != current.Source)
            {
                return Localization.Issues.AnalysisStale;
            }

            return DetailIssue?.AnalysisState switch
            {
                ManagedIssueAnalysisState.Ready => Localization.Issues.AnalysisReady,
                ManagedIssueAnalysisState.NeedsInput => Localization.Issues.AnalysisNeedsInput,
                ManagedIssueAnalysisState.Stale => Localization.Issues.AnalysisStale,
                ManagedIssueAnalysisState.Failed => Localization.Issues.AnalysisFailed,
                _ => Localization.Issues.AnalysisMissing,
            };
        }
    }

    public string IssueDiscussionStatus
    {
        get
        {
            if (DetailIssue?.Discussion is not { } discussion)
            {
                return Localization.Issues.DiscussionNotLoaded;
            }

            return discussion.Diagnostic ?? (discussion.Comments.Count == 0 ? Localization.Issues.NoDiscussion : "");
        }
    }

    public bool CanAnalyzeIssue
    {
        get
        {
            return _managedIssueService is not null && DetailIssue is not null && !IssueAnalysisBusy && !TaskBusy
                && SelectedProject?.Issues.State == IssueSyncState.Fresh;
        }
    }

    public bool CanPrepareDetailIssue
    {
        get
        {
            return _taskService is not null && !TaskBusy && !IssueAnalysisBusy
                && IssueDetailSource is { Issue.State: "open", } source && SelectedProject?.Issues.State == IssueSyncState.Fresh
                && SelectedProject.Issues.Issues.Any(issue => issue.Reference == source.Reference && issue.Issue.State == "open");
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

    public string IssueLinkedTaskText
    {
        get
        {
            var text = new StringBuilder();
            foreach (var task in IssueLinkedTasks)
            {
                text.AppendLine(CultureInfo.CurrentCulture,
                    $"{task.Task.Reference} · {TaskStatusText(task.Status)} · {task.Task.Current.Title}");
                foreach (var source in task.Task.Current.Sources.Where(item => item.Source.IssueId == _detailNativeId))
                {
                    text.AppendLine(CultureInfo.CurrentCulture, $"  {Localization.Issues.SourceRevision}: {source.Source.Revision}");
                    if (source.Definition is { } definition)
                    {
                        text.AppendLine(CultureInfo.CurrentCulture,
                            $"  {Localization.Issues.Definition} #{definition.IssueId} · {Localization.Tasks.DefinitionRevision} {definition.Version}");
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

    public string IssueDefinitionText
    {
        get
        {
            if (ViewedIssueDefinition is not { } definition)
            {
                return Localization.Issues.NoDefinition;
            }

            var text = new StringBuilder();
            text.AppendLine(definition.Title)
                .AppendLine(CultureInfo.CurrentCulture, $"{Localization.Tasks.DefinitionRevision}: {definition.Version}")
                .AppendLine(CultureInfo.CurrentCulture, $"{Localization.Issues.SourceRevision}: {definition.Source.Revision}")
                .AppendLine().AppendLine(Localization.Tasks.Objective).AppendLine(definition.Objective)
                .AppendLine().AppendLine(Localization.Issues.Background).AppendLine(definition.Background)
                .AppendLine().AppendLine(Localization.Tasks.Scope);
            AppendItems(text, definition.Scope);
            text.AppendLine().AppendLine(Localization.Tasks.Constraints);
            AppendItems(text, definition.Constraints);
            text.AppendLine().AppendLine(Localization.Issues.Requirements);
            foreach (var requirement in definition.Requirements)
            {
                text.AppendLine(CultureInfo.CurrentCulture, $"• {requirement.Id} · {requirement.Text}");
                if (requirement.TargetBranch is { } branch)
                {
                    text.AppendLine(CultureInfo.CurrentCulture, $"  {Localization.Tasks.Target}: {branch}");
                }
            }

            text.AppendLine().AppendLine(Localization.Tasks.OutcomeCriteria);
            AppendIssueCriteria(text, definition, TaskCriterionKind.Outcome);
            text.AppendLine().AppendLine(Localization.Tasks.FrameCriteria);
            AppendIssueCriteria(text, definition, TaskCriterionKind.Frame);
            text.AppendLine().AppendLine(Localization.Issues.OpenQuestions);
            AppendItems(text, definition.OpenQuestions);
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
        AnalyzeIssueDefinitionCommand.Cancel();
        _issueDetailReadGeneration++;
        _detailNativeId = null;
        IsIssueDetailOpen = false;
        DetailIssue = null;
        IssueDetailSource = null;
        ViewedIssueDefinition = null;
        IssueAnalysisGuidance = "";
        IssueAnalysisDiagnostic = "";
    }

    [RelayCommand]
    private async Task AnalyzeIssueDefinitionAsync(CancellationToken cancellationToken)
    {
        if (!CanAnalyzeIssue || _managedIssueService is null || DetailIssue is not { } issue || SelectedProject is not { } project)
        {
            return;
        }

        var root = RootDirectory;
        var identity = project.Registration.Identity;
        var stateId = project.Registration.ProjectStateId;
        IssueAnalysisBusy = true;
        IssueAnalysisDiagnostic = "";
        try
        {
            var result = await _managedIssueService.AnalyzeAsync(identity, issue.Id,
                string.IsNullOrWhiteSpace(IssueAnalysisGuidance) ? null : IssueAnalysisGuidance, cancellationToken).ConfigureAwait(true);
            if (!SamePresentationScope(root, identity) || SelectedProject?.Registration.ProjectStateId != stateId)
            {
                return;
            }

            ManagedIssues = ManagedIssues.Where(item => item.Id != result.Id).Append(result).ToArray();
            if (_detailNativeId == result.Source.Issue.Id)
            {
                IssueAnalysisGuidance = "";
                UpdateIssueDetail(true);
            }
        }
        catch (Exception exception) when (exception is IOException or InvalidDataException or InvalidOperationException or ArgumentException
            or UnauthorizedAccessException or OperationCanceledException or System.Text.Json.JsonException)
        {
            if (SamePresentationScope(root, identity) && SelectedProject?.Registration.ProjectStateId == stateId)
            {
                IssueAnalysisDiagnostic = exception.Message;
            }
        }
        finally
        {
            IssueAnalysisBusy = false;
        }
    }

#pragma warning disable RCS1231 // Generated command signatures require value parameters.
    [RelayCommand]
    private Task PrepareDetailIssueAsync(CancellationToken cancellationToken)
    {
        return CanPrepareDetailIssue && IssueDetailSource is { } source
            ? PrepareSelectedAsync(false, [source,], cancellationToken) : Task.CompletedTask;
    }

    [RelayCommand]
    private Task PrepareAndQueueDetailIssueAsync(CancellationToken cancellationToken)
    {
        return CanPrepareDetailIssue && IssueDetailSource is { } source
            ? PrepareSelectedAsync(true, [source,], cancellationToken) : Task.CompletedTask;
    }
#pragma warning restore RCS1231

    internal async Task<bool> NavigateToManagedIssueAsync(int id)
    {
        var registration = SelectedProject?.Registration;
        var root = RootDirectory;
        await LoadManagedIssueDataAsync().ConfigureAwait(true);
        if (!HasConnectedProject || registration is null || !SamePresentationScope(root, registration.Identity)
            || SelectedProject?.Registration.ProjectStateId != registration.ProjectStateId
            || ManagedIssues.FirstOrDefault(issue => issue.Id == id) is not { } issue)
        {
            return false;
        }

        SelectedProjectTab = 0;
        ShowIssueDetail(issue.Source.Issue.Id);
        return true;
    }

    private void ShowIssueDetail(long nativeId)
    {
        _detailNativeId = nativeId;
        IssueAnalysisDiagnostic = "";
        IssueAnalysisGuidance = "";
        UpdateIssueDetail(true);
        IsIssueDetailOpen = true;
        _ = LoadIssueDetailAsync();
    }

    private async Task LoadIssueDetailAsync()
    {
        var generation = ++_issueDetailReadGeneration;
        if (_managedIssueService is null || SelectedProject is not { } project || DetailIssue is not { } issue)
        {
            return;
        }

        var root = RootDirectory;
        var identity = project.Registration.Identity;
        var stateId = project.Registration.ProjectStateId;
        try
        {
            var result = await _managedIssueService.ReadDetailAsync(identity, issue.Id, CancellationToken.None).ConfigureAwait(true);
            if (generation != _issueDetailReadGeneration || !SamePresentationScope(root, identity)
                || SelectedProject?.Registration.ProjectStateId != stateId
                || _detailNativeId != result.Source.Issue.Id || DetailIssue?.Id != result.Id
                || DetailIssue.Definitions.Count > result.Definitions.Count)
            {
                return;
            }

            ManagedIssues = ManagedIssues.Where(item => item.Id != result.Id).Append(result).ToArray();
            UpdateIssueDetail(false);
        }
        catch (Exception exception) when (exception is IOException or InvalidDataException or InvalidOperationException or ArgumentException
            or UnauthorizedAccessException or System.Text.Json.JsonException)
        {
            if (generation == _issueDetailReadGeneration && SamePresentationScope(root, identity)
                && SelectedProject?.Registration.ProjectStateId == stateId
                && _detailNativeId == issue.Source.Issue.Id)
            {
                IssueAnalysisDiagnostic = exception.Message;
            }
        }
    }

    private async Task LoadManagedIssueDataAsync()
    {
        var generation = ++_issueReadGeneration;
        if (_managedIssueService is null || SelectedProject is not { } project)
        {
            ManagedIssues = [];
            return;
        }

        var identity = project.Registration.Identity;
        var root = RootDirectory;
        try
        {
            var issues = await _managedIssueService.ReadAsync(identity, CancellationToken.None).ConfigureAwait(true);
            if (generation != _issueReadGeneration || !SamePresentationScope(root, identity))
            {
                return;
            }

            ManagedIssues = issues;
            UpdateIssueDetail(false);
            if (!string.IsNullOrWhiteSpace(Search))
            {
                FilterIssues();
            }

            if (IsIssueDetailOpen && !IssueAnalysisBusy)
            {
                await LoadIssueDetailAsync().ConfigureAwait(true);
            }
        }
        catch (Exception exception) when (exception is IOException or InvalidDataException or InvalidOperationException or ArgumentException
            or UnauthorizedAccessException or System.Text.Json.JsonException)
        {
            if (generation == _issueReadGeneration && SamePresentationScope(root, identity))
            {
                IssueAnalysisDiagnostic = exception.Message;
            }
        }
    }

    private void UpdateIssueDetail(bool showCurrent)
    {
        if (_detailNativeId is not { } id)
        {
            return;
        }

        var previousVersion = ViewedIssueDefinition?.Version;
        var wasCurrent = ViewedIssueDefinition == DetailIssue?.Current;
        DetailIssue = ManagedIssues.FirstOrDefault(item => item.Source.Issue.Id == id);
        IssueDetailSource = SelectedProject?.Issues.Issues.FirstOrDefault(item => item.Issue.Id == id) ?? DetailIssue?.Source;
        ViewedIssueDefinition = showCurrent || wasCurrent ? DetailIssue?.Current
            : DetailIssue?.Definitions.FirstOrDefault(item => item.Version == previousVersion) ?? DetailIssue?.Current;
        OnPropertyChanged(nameof(IssueLinkedTasks));
        OnPropertyChanged(nameof(IssueLinkedTaskText));
        OnPropertyChanged(nameof(IssueAnalysisStatus));
        OnPropertyChanged(nameof(CanAnalyzeIssue));
        OnPropertyChanged(nameof(CanPrepareDetailIssue));
    }

    private void ClearManagedIssueData()
    {
        ++_issueReadGeneration;
        ManagedIssues = [];
        CloseIssueDetail();
    }

    private void RefreshIssueLocalization()
    {
        OnPropertyChanged(nameof(IssueDefinitionText));
        OnPropertyChanged(nameof(IssueHistoryText));
        OnPropertyChanged(nameof(IssueAnalysisStatus));
        OnPropertyChanged(nameof(IssueLinkedTaskText));
    }

    private static void AppendIssueCriteria(StringBuilder text, IssueDefinition definition, TaskCriterionKind kind)
    {
        foreach (var criterion in definition.AcceptanceCriteria.Where(item => item.Kind == kind))
        {
            text.AppendLine(CultureInfo.CurrentCulture, $"• {criterion.Id} · {criterion.RequirementId} · {criterion.Outcome}")
                .AppendLine(CultureInfo.CurrentCulture, $"  {Localization.Tasks.Proof}: {criterion.Proof}");
        }
    }
}