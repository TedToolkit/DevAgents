// -----------------------------------------------------------------------
// <copyright file="TaskDetailDependencyItem.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Globalization;

using DevAgents.Application.Contracts.Dtos;

namespace DevAgents.Desktop.Models;

internal sealed record TaskDetailDependencyItem(TaskPrerequisite Prerequisite, PreparedTask? Task)
{
    public string Reference
    {
        get
        {
            return Task?.DisplayReference ?? Prerequisite.ExternalIssue
                ?? string.Create(CultureInfo.InvariantCulture, $"&{Prerequisite.TaskId}");
        }
    }

    public bool CanOpen
    {
        get
        {
            return Task is not null;
        }
    }
}