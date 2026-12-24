// -----------------------------------------------------------------------
// <copyright file="TaskCriterionEditor.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using CommunityToolkit.Mvvm.ComponentModel;

using DevAgents.Application.Contracts.Dtos;

using DevAgents.Desktop.Models;
using DevAgents.Desktop.Services;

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

    public IReadOnlyList<TaskAcceptanceSourceItem> Sources { get; } = sources;

    public bool HasSources
    {
        get
        {
            return Sources.Count > 0;
        }
    }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(KindIndex), nameof(KindLabel))]
    public partial TaskCriterionKind Kind { get; set; } = criterion.Kind;

    public int KindIndex
    {
        get
        {
            return (int)Kind;
        }

        set
        {
            if (value is not (0 or 1))
            {
                return;
            }

            Kind = (TaskCriterionKind)value;
        }
    }

    public string KindLabel
    {
        get
        {
            return Kind == TaskCriterionKind.Frame
                ? Localization.Tasks.CriterionKindFrame
                : Localization.Tasks.CriterionKindOutcome;
        }
    }

    [ObservableProperty]
    public partial string Outcome { get; set; } = criterion.Outcome;

    [ObservableProperty]
    public partial string Proof { get; set; } = criterion.Proof;

    internal TaskCriterion CreateCriterion()
    {
        return criterion with { Outcome = (Outcome ?? "").Trim(), Proof = (Proof ?? "").Trim(), Kind = Kind, };
    }
}