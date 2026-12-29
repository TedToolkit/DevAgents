// -----------------------------------------------------------------------
// <copyright file="ReviewStatusChoice.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using Avalonia.Media;

using DevAgents.Application.Contracts.Dtos;
using DevAgents.Desktop.Services;

using Material.Icons;

namespace DevAgents.Desktop.Models;

internal sealed class ReviewStatusChoice(ReviewExecutionStatus status, int count) : IStatusDiagramChoice<ReviewExecutionStatus>
{
    public ReviewExecutionStatus Status { get; } = status;

    public object StatusKey
    {
        get
        {
            return Status;
        }
    }

    public int Count { get; } = count;

    public string Label
    {
        get
        {
            return ReviewStatusPresentation.Text(Status);
        }
    }

    public string Description
    {
        get
        {
            return ReviewStatusPresentation.Description(Status);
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
            return ReviewStatusPresentation.Icon(Status);
        }
    }

    public IBrush Brush
    {
        get
        {
            return ReviewStatusPresentation.Brush(Status);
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
            return Count > 0 ? 1d : 0.45d;
        }
    }
}