// -----------------------------------------------------------------------
// <copyright file="TaskCriterionEditor.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using DevAgents.Application.Contracts.Dtos;

namespace DevAgents.Desktop.Models;

internal sealed class TaskCriterionEditor(TaskCriterion criterion)
{
    public string Id
    {
        get
        {
            return criterion.Id;
        }
    }

    public string Outcome { get; set; } = criterion.Outcome;

    public string Proof { get; set; } = criterion.Proof;

    internal TaskCriterion CreateCriterion()
    {
        return criterion with { Outcome = (Outcome ?? "").Trim(), Proof = (Proof ?? "").Trim(), };
    }
}