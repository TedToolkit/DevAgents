// -----------------------------------------------------------------------
// <copyright file="TaskDetailDependencyItem.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Globalization;

using Avalonia.Media;

using DevAgents.Application.Contracts.Dtos;
using DevAgents.Desktop.Services;

using Material.Icons;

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

    public TaskDisplayStatus? Status
    {
        get
        {
            return Task is null ? null : TaskStatusPresentation.Resolve(Task);
        }
    }

    public bool IsCancelled
    {
        get
        {
            return Status == TaskDisplayStatus.Cancelled;
        }
    }

    public bool IsDone
    {
        get
        {
            return Status == TaskDisplayStatus.Done;
        }
    }

    public bool HasStatusBadge
    {
        get
        {
            return IsCancelled || IsDone;
        }
    }

    public string StatusText
    {
        get
        {
            return Status is { } status ? TaskStatusPresentation.Text(status) : "";
        }
    }

    public MaterialIconKind StatusIcon
    {
        get
        {
            return TaskStatusPresentation.Icon(Status);
        }
    }

    public IBrush StatusBrush
    {
        get
        {
            if (IsCancelled)
            {
                return ThemeBrushes.StatusDanger;
            }

            return TaskStatusPresentation.Brush(Status);
        }
    }
}