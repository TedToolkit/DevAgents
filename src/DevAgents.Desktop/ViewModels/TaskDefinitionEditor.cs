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
    private TaskDeliveryMode _inheritedDeliveryMode;

    private bool _dirty;

    public TaskDefinitionEditor(TaskSelectionKey key, TaskDefinition definition, IReadOnlyList<TaskAcceptanceItem> acceptance,
        TaskDeliveryMode inheritedDeliveryMode = WorkspaceScopeOverrides.DEFAULT_DELIVERY_MODE)
    {
        _inheritedDeliveryMode = inheritedDeliveryMode;
        Key = key;
        ExpectedRevision = definition.Revision;
        TargetBranch = definition.TargetBranch;
        Title = definition.Title;
        Objective = definition.Objective;
        Context = definition.Context;
        Scope = new(definition.Scope.Select(item => new TaskBulletEditor(item)));
        Constraints = new(definition.Constraints.Select(item => new TaskBulletEditor(item)));
        Deliverable = definition.Deliverable;
        DeliveryMode = definition.DeliveryMode;
        Criteria = new(acceptance.Select(item => new TaskCriterionEditor(item.Criterion, item.Sources)));
        PropertyChanged += ContentChanged;
        WatchCollection(Scope);
        WatchCollection(Constraints);
        WatchCollection(Criteria, () => OnPropertyChanged(nameof(CanRemoveCriterion)));
    }

    public event EventHandler? Changed;

    public TaskSelectionKey Key { get; }

    public int ExpectedRevision { get; }

    public string TargetBranch { get; }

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
            return Criteria.Count > 1;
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
        if (Criteria.Count <= 1)
        {
            return;
        }

        Criteria.Remove(item);
    }

    internal TaskDefinitionEdit CreateEdit(bool clearConfirmationItems = false)
    {
        return new((Title ?? "").Trim(), (Objective ?? "").Trim(), (Context ?? "").Trim(), Points(Scope), Points(Constraints),
            Criteria.Select(item => item.CreateCriterion()).ToArray(), (Deliverable ?? "").Trim(), DeliveryMode,
            clearConfirmationItems);
    }

    private static string[] Points(IEnumerable<TaskBulletEditor> items)
    {
        return items.Select(item => (item.Text ?? "").Trim()).Where(item => item.Length > 0).ToArray();
    }
}