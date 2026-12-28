// -----------------------------------------------------------------------
// <copyright file="TaskStatusChoice.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using Avalonia.Media;

using DevAgents.Desktop.Services;

using Material.Icons;

namespace DevAgents.Desktop.Models;

internal sealed record TaskStatusChoice(TaskDisplayStatus Status, int Count) : IStatusDiagramChoice<TaskDisplayStatus>
{
    public object StatusKey
    {
        get
        {
            return Status;
        }
    }

    public string Label
    {
        get
        {
            return TaskStatusPresentation.Text(Status);
        }
    }

    public string Description
    {
        get
        {
            return TaskStatusPresentation.Description(Status);
        }
    }

    public bool HasDescription
    {
        get
        {
            return !string.IsNullOrWhiteSpace(Description);
        }
    }

    public MaterialIconKind Icon
    {
        get
        {
            return TaskStatusPresentation.Icon(Status);
        }
    }

    public IBrush Brush
    {
        get
        {
            return TaskStatusPresentation.Brush(Status);
        }
    }

    public bool HasCount
    {
        get
        {
            return Count > 0;
        }
    }

    public double CountOpacity
    {
        get
        {
            return Count > 0 ? 1.0 : 0.45;
        }
    }
}