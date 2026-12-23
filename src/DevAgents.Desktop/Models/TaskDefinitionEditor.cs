// -----------------------------------------------------------------------
// <copyright file="TaskDefinitionEditor.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Collections.ObjectModel;

using CommunityToolkit.Mvvm.Input;

using DevAgents.Application.Contracts.Dtos;

namespace DevAgents.Desktop.Models;

internal sealed partial class TaskDefinitionEditor(TaskSelectionKey key, TaskDefinition definition)
{
    public TaskSelectionKey Key { get; } = key;

    public int ExpectedRevision { get; } = definition.Revision;

    public string Title { get; set; } = definition.Title;

    public string Objective { get; set; } = definition.Objective;

    public string Context { get; set; } = definition.Context;

    public ObservableCollection<TaskBulletEditor> Scope { get; } = new(definition.Scope.Select(item => new TaskBulletEditor(item)));

    public ObservableCollection<TaskBulletEditor> Constraints { get; } =
        new(definition.Constraints.Select(item => new TaskBulletEditor(item)));

    public string Deliverable { get; set; } = definition.Deliverable;

    public IReadOnlyList<TaskCriterionEditor> Criteria { get; } =
        definition.AcceptanceCriteria.Select(item => new TaskCriterionEditor(item)).ToArray();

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