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
    private bool _dirty;

    public TaskDefinitionEditor(TaskSelectionKey key, TaskDefinition definition, IReadOnlyList<TaskAcceptanceItem> acceptance)
    {
        Key = key;
        ExpectedRevision = definition.Revision;
        TargetBranch = definition.TargetBranch;
        PlanningRevision = definition.PlanningRevision;
        Title = definition.Title;
        Objective = definition.Objective;
        Context = definition.Context;
        Scope = new(definition.Scope.Select(item => new TaskBulletEditor(item)));
        Constraints = new(definition.Constraints.Select(item => new TaskBulletEditor(item)));
        Deliverable = definition.Deliverable;
        Criteria = acceptance.Select(item => new TaskCriterionEditor(item.Criterion, item.Sources)).ToArray();
        PropertyChanged += ContentChanged;
        foreach (var item in Scope.Concat(Constraints))
        {
            item.PropertyChanged += ContentChanged;
        }

        foreach (var item in Criteria)
        {
            item.PropertyChanged += ContentChanged;
        }

        Scope.CollectionChanged += PointsChanged;
        Constraints.CollectionChanged += PointsChanged;
    }

    public event EventHandler? Changed;

    public TaskSelectionKey Key { get; }

    public int ExpectedRevision { get; }

    public string TargetBranch { get; }

    public string PlanningRevision { get; }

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

    public IReadOnlyList<TaskCriterionEditor> Criteria { get; }

    private void ContentChanged(object? sender, PropertyChangedEventArgs args)
    {
        MarkDirty();
    }

    private void PointsChanged(object? sender, NotifyCollectionChangedEventArgs args)
    {
        if (args.OldItems is not null)
        {
            foreach (TaskBulletEditor item in args.OldItems)
            {
                item.PropertyChanged -= ContentChanged;
            }
        }

        if (args.NewItems is not null)
        {
            foreach (TaskBulletEditor item in args.NewItems)
            {
                item.PropertyChanged += ContentChanged;
            }
        }

        MarkDirty();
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
    private void RemoveScope(TaskBulletEditor item)
    {
        Scope.Remove(item);
    }

    [RelayCommand]
    private void AddConstraint()
    {
        Constraints.Add(new(""));
    }

    [RelayCommand]
    private void RemoveConstraint(TaskBulletEditor item)
    {
        Constraints.Remove(item);
    }

    internal TaskDefinitionEdit CreateEdit()
    {
        return new((Title ?? "").Trim(), (Objective ?? "").Trim(), (Context ?? "").Trim(), Points(Scope), Points(Constraints),
            Criteria.Select(item => item.CreateCriterion()).ToArray(), (Deliverable ?? "").Trim());
    }

    private static string[] Points(IEnumerable<TaskBulletEditor> items)
    {
        return items.Select(item => (item.Text ?? "").Trim()).Where(item => item.Length > 0).ToArray();
    }
}