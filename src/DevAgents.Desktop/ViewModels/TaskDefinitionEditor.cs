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
    private readonly IReadOnlyList<TaskConfirmationItem> _confirmationItems;

    private TaskDeliveryMode _inheritedDeliveryMode;

    private bool _dirty;

    public TaskDefinitionEditor(TaskSelectionKey key, TaskDefinition definition, IReadOnlyList<TaskAcceptanceItem> acceptance,
        TaskDeliveryMode inheritedDeliveryMode = WorkspaceScopeOverrides.DEFAULT_DELIVERY_MODE)
    {
        _inheritedDeliveryMode = inheritedDeliveryMode;
        _confirmationItems = definition.ConfirmationItems ?? [];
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
        TitleIssues = IssuesForArea(nameof(definition.Title));
        ObjectiveIssues = IssuesForArea(nameof(definition.Objective));
        ContextIssues = IssuesForArea(nameof(definition.Context));
        TargetBranchIssues = IssuesForArea(nameof(definition.TargetBranch));
        ScopeIssues = IssuesForArea(nameof(definition.Scope));
        ConstraintsIssues = IssuesForArea(nameof(definition.Constraints));
        DeliverableIssues = IssuesForArea(nameof(definition.Deliverable));
        AcceptanceCriteriaIssues = IssuesForArea(nameof(definition.AcceptanceCriteria));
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

    public IReadOnlyList<TaskConfirmationItem> TitleIssues { get; }

    public bool HasTitleIssues
    {
        get
        {
            return TitleIssues.Count > 0;
        }
    }

    public IReadOnlyList<TaskConfirmationItem> ObjectiveIssues { get; }

    public bool HasObjectiveIssues
    {
        get
        {
            return ObjectiveIssues.Count > 0;
        }
    }

    public IReadOnlyList<TaskConfirmationItem> ContextIssues { get; }

    public bool HasContextIssues
    {
        get
        {
            return ContextIssues.Count > 0;
        }
    }

    public IReadOnlyList<TaskConfirmationItem> TargetBranchIssues { get; }

    public bool HasTargetBranchIssues
    {
        get
        {
            return TargetBranchIssues.Count > 0;
        }
    }

    public IReadOnlyList<TaskConfirmationItem> ScopeIssues { get; }

    public bool HasScopeIssues
    {
        get
        {
            return ScopeIssues.Count > 0;
        }
    }

    public IReadOnlyList<TaskConfirmationItem> ConstraintsIssues { get; }

    public bool HasConstraintsIssues
    {
        get
        {
            return ConstraintsIssues.Count > 0;
        }
    }

    public IReadOnlyList<TaskConfirmationItem> DeliverableIssues { get; }

    public bool HasDeliverableIssues
    {
        get
        {
            return DeliverableIssues.Count > 0;
        }
    }

    public IReadOnlyList<TaskConfirmationItem> AcceptanceCriteriaIssues { get; }

    public bool HasAcceptanceCriteriaIssues
    {
        get
        {
            return AcceptanceCriteriaIssues.Count > 0;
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
            clearConfirmationItems, IsManual ? (TargetBranch ?? "").Trim() : null);
    }

    private static string[] Points(IEnumerable<TaskBulletEditor> items)
    {
        return items.Select(item => (item.Text ?? "").Trim()).Where(item => item.Length > 0).ToArray();
    }
}