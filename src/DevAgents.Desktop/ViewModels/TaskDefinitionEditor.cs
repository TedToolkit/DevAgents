// -----------------------------------------------------------------------
// <copyright file="TaskDefinitionEditor.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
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

    private TaskDeliveryMode _inheritedDeliveryMode;

    private bool _dirty;

    public TaskDefinitionEditor(TaskSelectionKey key, TaskDefinition definition, IReadOnlyList<TaskAcceptanceItem> acceptance,
        TaskDeliveryMode inheritedDeliveryMode = WorkspaceScopeOverrides.DEFAULT_DELIVERY_MODE)
    {
        _inheritedDeliveryMode = inheritedDeliveryMode;
        _confirmationItems = (definition.ConfirmationItems ?? []).ToList();
        Key = key;
        ExpectedRevision = definition.Revision;
        IsManual = definition.IsManual;
        TargetBranch = definition.TargetBranch;
        Title = definition.Title;
        Objective = definition.Objective;
        Context = definition.Context;
        Scope = new(definition.Scope.Select(item => new TaskBulletEditor(item)));
        Constraints = new(definition.Constraints.Select(item => new TaskBulletEditor(item)));
        Deliverable = definition.Deliverable;
        DeliveryMode = definition.DeliveryMode;
        Criteria = new(acceptance.Select(item => new TaskCriterionEditor(item.Criterion, item.Sources)));
        TitleIssues = Array.Empty<TaskConfirmationItem>();
        ObjectiveIssues = Array.Empty<TaskConfirmationItem>();
        ContextIssues = Array.Empty<TaskConfirmationItem>();
        TargetBranchIssues = Array.Empty<TaskConfirmationItem>();
        ScopeIssues = Array.Empty<TaskConfirmationItem>();
        ConstraintsIssues = Array.Empty<TaskConfirmationItem>();
        DeliverableIssues = Array.Empty<TaskConfirmationItem>();
        AcceptanceCriteriaIssues = Array.Empty<TaskConfirmationItem>();
        RefreshIssueLists();
        PropertyChanged += ContentChanged;
        WatchCollection(Scope);
        WatchCollection(Constraints);
        WatchCollection(Criteria, () => OnPropertyChanged(nameof(CanRemoveCriterion)));
    }

    public event EventHandler? Changed;

    public TaskSelectionKey Key { get; }

    public int ExpectedRevision { get; }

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

    public void ResolveAreaIssues(string affectedArea)
    {
        if (string.IsNullOrWhiteSpace(affectedArea))
        {
            return;
        }

        var removed = _confirmationItems.RemoveAll(item =>
            string.Equals(item.AffectedArea, affectedArea, StringComparison.OrdinalIgnoreCase));
        if (removed == 0)
        {
            return;
        }

        RefreshIssueLists();
        MarkDirty();
    }

    private void RefreshIssueLists()
    {
        TitleIssues = IssuesForArea(nameof(TaskDefinition.Title));
        ObjectiveIssues = IssuesForArea(nameof(TaskDefinition.Objective));
        ContextIssues = IssuesForArea(nameof(TaskDefinition.Context));
        TargetBranchIssues = IssuesForArea(nameof(TaskDefinition.TargetBranch));
        ScopeIssues = IssuesForArea(nameof(TaskDefinition.Scope));
        ConstraintsIssues = IssuesForArea(nameof(TaskDefinition.Constraints));
        DeliverableIssues = IssuesForArea(nameof(TaskDefinition.Deliverable));
        AcceptanceCriteriaIssues = IssuesForArea(nameof(TaskDefinition.AcceptanceCriteria));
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
        OnPropertyChanged(nameof(HasOverviewIssues));
        OnPropertyChanged(nameof(HasImplementationIssues));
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
            return (int)(DeliveryMode ?? _inheritedDeliveryMode);
        }

        set
        {
            if (InheritDeliveryMode || value is < 0 or > 2)
            {
                return;
            }

            DeliveryMode = (TaskDeliveryMode)value;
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

    public bool CanRemoveCriterion
    {
        get
        {
            return IsManual ? Criteria.Count > 0 : Criteria.Count > 1;
        }
    }

    private void ContentChanged(object? sender, PropertyChangedEventArgs args)
    {
        if (args.PropertyName is nameof(InheritDeliveryMode) or nameof(EffectiveDeliveryModeIndex) or nameof(CanRemoveCriterion))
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
        if (_dirty)
        {
            return;
        }

        _dirty = true;
        Changed?.Invoke(this, EventArgs.Empty);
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

    internal void ApplySuggestion(TaskFieldSuggestion suggestion)
    {
        ArgumentNullException.ThrowIfNull(suggestion);
        switch (suggestion.AffectedArea)
        {
            case nameof(TaskDefinition.Title) when suggestion.SuggestedText is not null:
                Title = suggestion.SuggestedText;
                break;

            case nameof(TaskDefinition.Objective) when suggestion.SuggestedText is not null:
                Objective = suggestion.SuggestedText;
                break;

            case nameof(TaskDefinition.Context) when suggestion.SuggestedText is not null:
                Context = suggestion.SuggestedText;
                break;

            case nameof(TaskDefinition.TargetBranch) when suggestion.SuggestedText is not null && IsManual:
                TargetBranch = suggestion.SuggestedText;
                break;

            case nameof(TaskDefinition.Deliverable) when suggestion.SuggestedText is not null:
                Deliverable = suggestion.SuggestedText;
                break;

            case nameof(TaskDefinition.Scope) when suggestion.SuggestedList is not null:
                Scope.Clear();
                foreach (var item in suggestion.SuggestedList.Where(text => !string.IsNullOrWhiteSpace(text)))
                {
                    Scope.Add(new(item.Trim()));
                }

                break;

            case nameof(TaskDefinition.Constraints) when suggestion.SuggestedList is not null:
                Constraints.Clear();
                foreach (var item in suggestion.SuggestedList.Where(text => !string.IsNullOrWhiteSpace(text)))
                {
                    Constraints.Add(new(item.Trim()));
                }

                break;

            case nameof(TaskDefinition.AcceptanceCriteria) when suggestion.SuggestedCriteria is not null:
                Criteria.Clear();
                foreach (var criterion in suggestion.SuggestedCriteria)
                {
                    Criteria.Add(new(criterion, []));
                }

                break;
        }
    }

    internal TaskDefinitionEdit CreateEdit(bool clearConfirmationItems = false)
    {
        return new((Title ?? "").Trim(), (Objective ?? "").Trim(), (Context ?? "").Trim(), Points(Scope), Points(Constraints),
            Criteria.Select(item => item.CreateCriterion()).ToArray(), (Deliverable ?? "").Trim(), DeliveryMode,
            clearConfirmationItems, IsManual ? (TargetBranch ?? "").Trim() : null, null,
            clearConfirmationItems ? null : _confirmationItems.ToArray(), !clearConfirmationItems);
    }

    private static string[] Points(IEnumerable<TaskBulletEditor> items)
    {
        return items.Select(item => (item.Text ?? "").Trim()).Where(item => item.Length > 0).ToArray();
    }
}