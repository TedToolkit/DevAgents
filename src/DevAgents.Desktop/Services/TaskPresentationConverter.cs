// -----------------------------------------------------------------------
// <copyright file="TaskPresentationConverter.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Globalization;

using Avalonia.Data.Converters;

using DevAgents.Application.Contracts.Dtos;
using DevAgents.Desktop.Models;
using DevAgents.Desktop.ViewModels;

namespace DevAgents.Desktop.Services;

internal sealed class TaskPresentationConverter : IValueConverter
{
    public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        return value switch
        {
            PreparedTaskStatus status => WorkspaceBrowserViewModel.TaskStatusText(status),
            PreparationStatus status => WorkspaceBrowserViewModel.PreparationStatusText(status),
            PreparedTask { LastControlAction: TaskControlAction.Cancel, } => Localization.Tasks.Cancelled,
            PreparedTask { LastControlAction: TaskControlAction.Pause, } => Localization.Tasks.Paused,
            PreparedTask { QueueOrder: not null, } => Localization.Tasks.QueuedStatus,
            PreparedTask => Localization.Tasks.Backlog,
            TaskPreparationItem item when parameter is "Status" => WorkspaceBrowserViewModel.PreparationStatusText(item.Request.Status),
            TaskPreparationItem item => WorkspaceBrowserViewModel.PreparationStatusText(item.Request.Status) + " · " + item.SourceLabel,
            _ => null,
        };
    }

    public object? ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        throw new NotSupportedException();
    }
}