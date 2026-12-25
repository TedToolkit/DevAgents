// -----------------------------------------------------------------------
// <copyright file="TaskDisplayStatusConverter.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Globalization;

using Avalonia.Data.Converters;

using DevAgents.Application.Contracts.Dtos;
using DevAgents.Desktop.Models;

namespace DevAgents.Desktop.Services;

internal sealed class TaskDisplayStatusConverter : IValueConverter
{
    public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        var state = value switch
        {
            TaskOverview overview => TaskStatusPresentation.Resolve(overview),
            PreparedTask task => TaskStatusPresentation.Resolve(task),
            TaskDisplayStatus status => status,
            AggregateTaskItem item => TaskStatusPresentation.Resolve(item.Task),
            _ => (TaskDisplayStatus?)null,
        };
        return parameter switch
        {
            "Active" => state is not null && state is not (TaskDisplayStatus.Cancelled or TaskDisplayStatus.Done),
            "ShowValidateInMenu" => state is not null
                && state is not (TaskDisplayStatus.Cancelled or TaskDisplayStatus.Done or TaskDisplayStatus.NeedsConfirmation),
            "PrimaryText" when TaskStatusPresentation.IsValidationPrimary(value)
                => Localization.Tasks.ValidateTask,
            "PrimaryText" => TaskStatusPresentation.PrimaryAction(value) == TaskControlAction.Start
                ? Localization.Tasks.Start : Localization.Tasks.Pause,
            "PrimaryIcon" when TaskStatusPresentation.IsValidationPrimary(value)
                => Material.Icons.MaterialIconKind.ClipboardCheckOutline,
            "PrimaryIcon" => TaskStatusPresentation.PrimaryAction(value) == TaskControlAction.Start
                ? Material.Icons.MaterialIconKind.Play : Material.Icons.MaterialIconKind.Pause,
            "Icon" => TaskStatusPresentation.Icon(state),
            "Brush" => TaskStatusPresentation.Brush(state),
            "Text" => TaskStatusPresentation.Text(state),
            "Warning" => value is TaskOverview overview && TaskStatusPresentation.HasReadinessWarning(overview),
            "Tooltip" when value is TaskOverview { Blocker: { Length: > 0, } reason, }
                => TaskStatusPresentation.Text(state) + Environment.NewLine + reason,
            "Tooltip" when value is AggregateTaskItem && state == TaskDisplayStatus.Queued
                => TaskStatusPresentation.Text(state) + Environment.NewLine + Localization.Tasks.QueueReadinessHint,
            "Tooltip" => TaskStatusPresentation.Text(state),
            _ => state,
        };
    }

    public object? ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        throw new NotSupportedException();
    }
}