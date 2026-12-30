// -----------------------------------------------------------------------
// <copyright file="TaskDefinitionEditor.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.ComponentModel;

using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

using DevAgents.Application.Contracts.Dtos;

using DevAgents.Desktop.Models;

namespace DevAgents.Desktop.ViewModels;

internal sealed partial class TaskDefinitionEditor : ObservableObject
{
    private readonly List<TaskConfirmationItem> _confirmationItems;

    private readonly bool _inheritedApproval;

    private TaskDeliveryMode _inheritedDeliveryMode;

    private bool _dirty;

    private bool _suppressDirtyTracking;

    private bool _linksModified;

    private bool _prerequisitesModified;

    public TaskDefinitionEditor(TaskSelectionKey key, TaskDefinition definition, IReadOnlyList<TaskAcceptanceItem> acceptance,
        TaskDeliveryMode inheritedDeliveryMode = WorkspaceScopeOverrides.DEFAULT_DELIVERY_MODE, bool inheritedApproval = false)
    {
        _inheritedApproval = inheritedApproval;
        RequireDeliveryApproval = definition.RequireDeliveryApproval;
        _inheritedDeliveryMode = inheritedDeliveryMode;
        _confirmationItems = (definition.ConfirmationItems ?? []).ToList();
        ConfirmationCard = CreateConfirmationCard();
        Key = key;
        ExpectedRevision = definition.Revision;
        IsManual = definition.IsManual;
        TargetBranch = definition.TargetBranch;
        WorktreeBranch = definition.WorktreeBranch ?? "";
        Title = definition.Title;
        Objective = definition.Objective;
        Context = definition.Context;
        Scope = new(definition.Scope.Select(item => new TaskBulletEditor(item)));
        Constraints = new(definition.Constraints.Select(item => new TaskBulletEditor(item)));
        Deliverable = definition.Deliverable;
        DeliveryMode = definition.DeliveryMode;
        Criteria = new(acceptance.Select(item => new TaskCriterionEditor(item.Criterion, item.Sources)));
        LinkedSources = new(definition.Sources);
        Prerequisites = new(definition.Prerequisites);
        TitleIssues = IssuesForArea(nameof(definition.Title));
        ObjectiveIssues = IssuesForArea(nameof(definition.Objective));
        ContextIssues = IssuesForArea(nameof(definition.Context));
        TargetBranchIssues = IssuesForArea(nameof(definition.TargetBranch));
        ScopeIssues = IssuesForArea(nameof(definition.Scope));
        ConstraintsIssues = IssuesForArea(nameof(definition.Constraints));
        DeliverableIssues = IssuesForArea(nameof(definition.Deliverable));
        AcceptanceCriteriaIssues = IssuesForArea(nameof(definition.AcceptanceCriteria));
        PrerequisitesIssues = IssuesForArea(nameof(definition.Prerequisites));
        PropertyChanged += ContentChanged;
        WatchCollection(Scope);
        WatchCollection(Constraints);
        WatchCollection(Criteria, () => OnPropertyChanged(nameof(CanRemoveCriterion)));
    }

    public ChatQuestionCardViewModel? ConfirmationCard { get; private set; }

    private ChatQuestionCardViewModel? CreateConfirmationCard()
    {
        if (_confirmationItems.Count == 0)
        {
            return null;
        }

        var questions = _confirmationItems.Select((item, index) =>
        {
            var choices = new List<ChatQuestionOption>();
            if (!string.IsNullOrWhiteSpace(item.DefaultAssumption))
            {
                choices.Add(new(item.DefaultAssumption, IsRecommended: true));
            }

            if (!string.IsNullOrWhiteSpace(item.Alternative) && item.Alternative != item.DefaultAssumption)
            {
                choices.Add(new(item.Alternative));
            }

            return new ChatQuestion(FormattableString.Invariant($"task-{index}"), item.Question, choices);
        }).ToArray();
        return new(Guid.NewGuid(), questions, false);
    }

    public event EventHandler? Changed;

    public TaskSelectionKey Key { get; }

    public int ExpectedRevision { get; private set; }

    public int EditVersion { get; private set; }

    public bool IsManual { get; }

    public bool CanEditTargetBranch
    {
        get
        {
            return IsManual;
        }
    }

    [ObservableProperty]
    public partial string TargetBranch { get; set; }

    [ObservableProperty]
    public partial string WorktreeBranch { get; set; } = "";

    public IReadOnlyList<TaskConfirmationItem> TitleIssues { get; private set; }

    public bool HasTitleIssues
    {
        get
        {
            return TitleIssues.Count > 0;
        }
    }

    public IReadOnlyList<TaskConfirmationItem> ObjectiveIssues { get; private set; }

    public bool HasObjectiveIssues
    {
        get
        {
            return ObjectiveIssues.Count > 0;
        }
    }

    public IReadOnlyList<TaskConfirmationItem> ContextIssues { get; private set; }

    public bool HasContextIssues
    {
        get
        {
            return ContextIssues.Count > 0;
        }
    }

    public IReadOnlyList<TaskConfirmationItem> TargetBranchIssues { get; private set; }

    public bool HasTargetBranchIssues
    {
        get
        {
            return TargetBranchIssues.Count > 0;
        }
    }

    public IReadOnlyList<TaskConfirmationItem> ScopeIssues { get; private set; }

    public bool HasScopeIssues
    {
        get
        {
            return ScopeIssues.Count > 0;
        }
    }

    public IReadOnlyList<TaskConfirmationItem> ConstraintsIssues { get; private set; }

    public bool HasConstraintsIssues
    {
        get
        {
            return ConstraintsIssues.Count > 0;
        }
    }

    public IReadOnlyList<TaskConfirmationItem> DeliverableIssues { get; private set; }

    public bool HasDeliverableIssues
    {
        get
        {
            return DeliverableIssues.Count > 0;
        }
    }

    public IReadOnlyList<TaskConfirmationItem> AcceptanceCriteriaIssues { get; private set; }

    public bool HasAcceptanceCriteriaIssues
    {
        get
        {
            return AcceptanceCriteriaIssues.Count > 0;
        }
    }

    public IReadOnlyList<TaskConfirmationItem> PrerequisitesIssues { get; private set; }

    public bool HasPrerequisitesIssues
    {
        get
        {
            return PrerequisitesIssues.Count > 0;
        }
    }

    public bool HasRelatedWorkIssues
    {
        get
        {
            return HasPrerequisitesIssues;
        }
    }

    public bool HasOverviewIssues
    {
        get
        {
            return HasTitleIssues || HasTargetBranchIssues || HasObjectiveIssues || HasContextIssues;
        }
    }

    public bool HasImplementationIssues
    {
        get
        {
            return HasScopeIssues || HasConstraintsIssues || HasDeliverableIssues;
        }
    }

    private TaskConfirmationItem[] IssuesForArea(string area)
    {
        return _confirmationItems
            .Where(item => string.Equals(item.AffectedArea, area, StringComparison.OrdinalIgnoreCase))
            .ToArray();
    }

    public bool IsDirty
    {
        get
        {
            return _dirty;
        }
    }

    [ObservableProperty]
    public partial string Title { get; set; }

    [ObservableProperty]
    public partial string Objective { get; set; }

    [ObservableProperty]
    public partial string Context { get; set; }

    public ObservableCollection<TaskBulletEditor> Scope { get; }

    public ObservableCollection<TaskBulletEditor> Constraints { get; }

    [ObservableProperty]
    public partial string Deliverable { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(InheritDeliveryMode), nameof(EffectiveDeliveryModeIndex))]
    public partial TaskDeliveryMode? DeliveryMode { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(InheritApproval), nameof(EffectiveApproval))]
    public partial bool? RequireDeliveryApproval { get; set; }

    public bool InheritApproval
    {
        get
        {
            return RequireDeliveryApproval is null;
        }

        set
        {
            if (value == InheritApproval)
            {
                return;
            }

            RequireDeliveryApproval = value ? null : _inheritedApproval;
        }
    }

    public bool EffectiveApproval
    {
        get
        {
            return RequireDeliveryApproval ?? _inheritedApproval;
        }

        set
        {
            if (InheritApproval)
            {
                return;
            }

            RequireDeliveryApproval = value;
        }
    }

    public bool InheritDeliveryMode
    {
        get
        {
            return DeliveryMode is null;
        }

        set
        {
            if (value == InheritDeliveryMode)
            {
                return;
            }

            DeliveryMode = value ? null : _inheritedDeliveryMode;
        }
    }

    public int EffectiveDeliveryModeIndex
    {
        get
        {
            return WorkspaceBrowserViewModel.IndexOfDeliveryMode(DeliveryMode ?? _inheritedDeliveryMode);
        }

        set
        {
            if (InheritDeliveryMode || value < 0 || value >= WorkspaceBrowserViewModel.DefaultDeliveryModeOrderCount)
            {
                return;
            }

            DeliveryMode = WorkspaceBrowserViewModel.DeliveryModeAt(value);
        }
    }

    internal void UpdateInheritedDeliveryMode(TaskDeliveryMode mode)
    {
        _inheritedDeliveryMode = mode;
        if (DeliveryMode is not null)
        {
            return;
        }

        OnPropertyChanged(nameof(EffectiveDeliveryModeIndex));
    }

    public ObservableCollection<TaskCriterionEditor> Criteria { get; }

    public ObservableCollection<TaskSource> LinkedSources { get; }

    public ObservableCollection<TaskPrerequisite> Prerequisites { get; }

    public bool CanRemoveCriterion
    {
        get
        {
            return IsManual ? Criteria.Count > 0 : Criteria.Count > 1;
        }
    }

    private void ContentChanged(object? sender, PropertyChangedEventArgs args)
    {
        if (args.PropertyName is nameof(InheritDeliveryMode) or nameof(EffectiveDeliveryModeIndex) or nameof(CanRemoveCriterion)
            or nameof(InheritApproval) or nameof(EffectiveApproval))
        {
            return;
        }

        MarkDirty();
    }

    private void WatchCollection<T>(ObservableCollection<T> items, Action? onChanged = null)
        where T : INotifyPropertyChanged
    {
        foreach (var item in items)
        {
            item.PropertyChanged += ContentChanged;
        }

        items.CollectionChanged += (_, args) =>
        {
            if (args.OldItems is not null)
            {
                foreach (T item in args.OldItems)
                {
                    item.PropertyChanged -= ContentChanged;
                }
            }

            if (args.NewItems is not null)
            {
                foreach (T item in args.NewItems)
                {
                    item.PropertyChanged += ContentChanged;
                }
            }

            onChanged?.Invoke();
            MarkDirty();
        };
    }

    private void MarkDirty()
    {
        if (_suppressDirtyTracking)
        {
            return;
        }

        EditVersion++;
        _dirty = true;
        Changed?.Invoke(this, EventArgs.Empty);
    }

    internal void SyncFromSaved(TaskDefinition saved, int savedEditVersion)
    {
        ArgumentNullException.ThrowIfNull(saved);
        _suppressDirtyTracking = true;
        try
        {
            ExpectedRevision = saved.Revision;
            var changedQuestions = !_confirmationItems.SequenceEqual(saved.ConfirmationItems ?? []);
            _confirmationItems.Clear();
            if (saved.ConfirmationItems is { Count: > 0, } items)
            {
                _confirmationItems.AddRange(items);
            }

            if (changedQuestions)
            {
                ConfirmationCard = CreateConfirmationCard();
                OnPropertyChanged(nameof(ConfirmationCard));
            }

            TitleIssues = IssuesForArea(nameof(saved.Title));
            ObjectiveIssues = IssuesForArea(nameof(saved.Objective));
            ContextIssues = IssuesForArea(nameof(saved.Context));
            TargetBranchIssues = IssuesForArea(nameof(saved.TargetBranch));
            ScopeIssues = IssuesForArea(nameof(saved.Scope));
            ConstraintsIssues = IssuesForArea(nameof(saved.Constraints));
            DeliverableIssues = IssuesForArea(nameof(saved.Deliverable));
            AcceptanceCriteriaIssues = IssuesForArea(nameof(saved.AcceptanceCriteria));
            PrerequisitesIssues = IssuesForArea(nameof(saved.Prerequisites));

            OnPropertyChanged(nameof(TitleIssues));
            OnPropertyChanged(nameof(HasTitleIssues));
            OnPropertyChanged(nameof(ObjectiveIssues));
            OnPropertyChanged(nameof(HasObjectiveIssues));
            OnPropertyChanged(nameof(ContextIssues));
            OnPropertyChanged(nameof(HasContextIssues));
            OnPropertyChanged(nameof(TargetBranchIssues));
            OnPropertyChanged(nameof(HasTargetBranchIssues));
            OnPropertyChanged(nameof(ScopeIssues));
            OnPropertyChanged(nameof(HasScopeIssues));
            OnPropertyChanged(nameof(ConstraintsIssues));
            OnPropertyChanged(nameof(HasConstraintsIssues));
            OnPropertyChanged(nameof(DeliverableIssues));
            OnPropertyChanged(nameof(HasDeliverableIssues));
            OnPropertyChanged(nameof(AcceptanceCriteriaIssues));
            OnPropertyChanged(nameof(HasAcceptanceCriteriaIssues));
            OnPropertyChanged(nameof(PrerequisitesIssues));
            OnPropertyChanged(nameof(HasPrerequisitesIssues));
            OnPropertyChanged(nameof(HasRelatedWorkIssues));
            OnPropertyChanged(nameof(HasOverviewIssues));
            OnPropertyChanged(nameof(HasImplementationIssues));
        }
        finally
        {
            _suppressDirtyTracking = false;
        }

        if (EditVersion != savedEditVersion)
        {
            return;
        }

        _dirty = false;
        _linksModified = false;
        _prerequisitesModified = false;
    }

    [RelayCommand]
    private void AddScope()
    {
        Scope.Add(new(""));
    }

    [RelayCommand]
    private void AddConstraint()
    {
        Constraints.Add(new(""));
    }

    [RelayCommand]
    private void RemoveItem(TaskBulletEditor item)
    {
        if (Scope.Remove(item))
        {
            return;
        }

        Constraints.Remove(item);
    }

    [RelayCommand]
    private void AddCriterion()
    {
        var used = Criteria.Select(item => item.Id).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var index = 1;
        while (used.Contains($"AC-{index}"))
        {
            index++;
        }

        Criteria.Add(new(new($"AC-{index}", "", ""), []));
    }

    [RelayCommand]
    private void RemoveCriterion(TaskCriterionEditor item)
    {
        if (!IsManual && Criteria.Count <= 1)
        {
            return;
        }

        Criteria.Remove(item);
    }

    internal void ApplySuggestion(string affectedArea, TaskFieldSuggestionOption option)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(affectedArea);
        ArgumentNullException.ThrowIfNull(option);
        switch (affectedArea)
        {
            case nameof(TaskDefinition.Title) when option.SuggestedText is not null:
                Title = option.SuggestedText;
                break;

            case nameof(TaskDefinition.Objective) when option.SuggestedText is not null:
                Objective = option.SuggestedText;
                break;

            case nameof(TaskDefinition.Context) when option.SuggestedText is not null:
                Context = option.SuggestedText;
                break;

            case nameof(TaskDefinition.TargetBranch) when option.SuggestedText is not null && IsManual:
                TargetBranch = option.SuggestedText;
                break;

            case nameof(TaskDefinition.Deliverable) when option.SuggestedText is not null:
                Deliverable = option.SuggestedText;
                break;

            case nameof(TaskDefinition.Scope) when option.SuggestedList is not null:
                Scope.Clear();
                foreach (var item in option.SuggestedList.Where(text => !string.IsNullOrWhiteSpace(text)))
                {
                    Scope.Add(new(item.Trim()));
                }

                break;

            case nameof(TaskDefinition.Constraints) when option.SuggestedList is not null:
                Constraints.Clear();
                foreach (var item in option.SuggestedList.Where(text => !string.IsNullOrWhiteSpace(text)))
                {
                    Constraints.Add(new(item.Trim()));
                }

                break;

            case nameof(TaskDefinition.AcceptanceCriteria) when option.SuggestedCriteria is not null:
                Criteria.Clear();
                foreach (var criterion in option.SuggestedCriteria)
                {
                    Criteria.Add(new(criterion, []));
                }

                break;
        }
    }

    internal bool AddLinkedIssue(ObservedIssue issue)
    {
        ArgumentNullException.ThrowIfNull(issue);
        if (LinkedSources.Any(item => item.Source.IssueId == issue.Issue.Id))
        {
            return false;
        }

        LinkedSources.Add(new TaskSource(issue.Reference, []));
        _linksModified = true;
        MarkDirty();
        return true;
    }

    internal bool RemoveLinkedIssue(long issueId)
    {
        var existing = LinkedSources.FirstOrDefault(item => item.Source.IssueId == issueId);
        if (existing is null)
        {
            return false;
        }

        LinkedSources.Remove(existing);
        _linksModified = true;
        MarkDirty();
        return true;
    }

    internal bool AddPrerequisite(PreparedTask targetTask)
    {
        ArgumentNullException.ThrowIfNull(targetTask);
        if (targetTask.Id == Key.TaskId || Prerequisites.Any(item => item.TaskId == targetTask.Id))
        {
            return false;
        }

        var outcome = string.IsNullOrWhiteSpace(targetTask.Current.Deliverable)
            ? targetTask.Current.Title
            : targetTask.Current.Deliverable;
        Prerequisites.Add(new TaskPrerequisite(targetTask.Id, null, outcome, targetTask.Current.TargetBranch));
        _prerequisitesModified = true;
        MarkDirty();
        return true;
    }

    internal bool RemovePrerequisite(TaskPrerequisite prerequisite)
    {
        ArgumentNullException.ThrowIfNull(prerequisite);
        var existing = Prerequisites.FirstOrDefault(item =>
            item.TaskId == prerequisite.TaskId && string.Equals(item.ExternalIssue, prerequisite.ExternalIssue, StringComparison.Ordinal));
        if (existing is null)
        {
            return false;
        }

        Prerequisites.Remove(existing);
        _prerequisitesModified = true;
        MarkDirty();
        return true;
    }

    internal TaskDefinitionEdit CreateEdit(bool clearConfirmationItems = false)
    {
        return new((Title ?? "").Trim(), (Objective ?? "").Trim(), (Context ?? "").Trim(), Points(Scope), Points(Constraints),
            Criteria.Select(item => item.CreateCriterion()).ToArray(), (Deliverable ?? "").Trim(), DeliveryMode,
            clearConfirmationItems, IsManual ? (TargetBranch ?? "").Trim() : null, null,
            clearConfirmationItems ? null : _confirmationItems.ToArray(), !clearConfirmationItems,
            _linksModified ? LinkedSources.Select(item => item.Source).ToArray() : null, _linksModified,
            _prerequisitesModified ? Prerequisites.ToArray() : null, _prerequisitesModified,
            string.IsNullOrWhiteSpace(WorktreeBranch) ? null : WorktreeBranch.Trim(), true, RequireDeliveryApproval, true);
    }

    private static string[] Points(IEnumerable<TaskBulletEditor> items)
    {
        return items.Select(item => (item.Text ?? "").Trim()).Where(item => item.Length > 0).ToArray();
    }
}