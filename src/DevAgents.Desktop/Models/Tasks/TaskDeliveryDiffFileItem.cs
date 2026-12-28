// -----------------------------------------------------------------------
// <copyright file="TaskDeliveryDiffFileItem.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using Avalonia.Media;

using DevAgents.Application.Contracts.Dtos;
using DevAgents.Desktop.Services;

namespace DevAgents.Desktop.Models;

internal sealed record TaskDeliveryDiffFileItem(TaskDeliveryDiffFileEntry Entry)
{
    public string Path
    {
        get
        {
            return Entry.Path;
        }
    }

    public string StatusBadge
    {
        get
        {
            return Entry.Status switch
            {
                TaskDeliveryDiffFileStatus.Added => "A",
                TaskDeliveryDiffFileStatus.Deleted => "D",
                TaskDeliveryDiffFileStatus.Renamed => "R",
                TaskDeliveryDiffFileStatus.Copied => "C",
                TaskDeliveryDiffFileStatus.Binary => "B",
                _ => "M",
            };
        }
    }

    public IBrush StatusBrush
    {
        get
        {
            return Entry.Status switch
            {
                TaskDeliveryDiffFileStatus.Added => ThemeBrushes.StatusSuccess,
                TaskDeliveryDiffFileStatus.Deleted => ThemeBrushes.StatusDanger,
                TaskDeliveryDiffFileStatus.Renamed or TaskDeliveryDiffFileStatus.Copied => ThemeBrushes.IconCategoryGit,
                _ => ThemeBrushes.IconCategoryCode,
            };
        }
    }

    public string StatsText
    {
        get
        {
            return Entry.IsBinary ? "binary" : $"+{Entry.Insertions} -{Entry.Deletions}";
        }
    }
}