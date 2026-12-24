// -----------------------------------------------------------------------
// <copyright file="TaskCriterionEditor.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using CommunityToolkit.Mvvm.ComponentModel;

using DevAgents.Application.Contracts.Dtos;

using DevAgents.Desktop.Models;

namespace DevAgents.Desktop.ViewModels;

internal sealed partial class TaskCriterionEditor(TaskCriterion criterion, IReadOnlyList<TaskAcceptanceSourceItem> sources)
    : ObservableObject
{
    public string Id
    {
        get
        {
            return criterion.Id;
        }
    }

    public TaskCriterionKind Kind { get; } = criterion.Kind;

    public IReadOnlyList<TaskAcceptanceSourceItem> Sources { get; } = sources;

    [ObservableProperty]
    public partial string Outcome { get; set; } = criterion.Outcome;

    [ObservableProperty]
    public partial string Proof { get; set; } = criterion.Proof;

    internal TaskCriterion CreateCriterion()
    {
        return criterion with { Outcome = (Outcome ?? "").Trim(), Proof = (Proof ?? "").Trim(), };
    }
}