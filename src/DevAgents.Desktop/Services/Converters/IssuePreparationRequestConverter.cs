// -----------------------------------------------------------------------
// <copyright file="IssuePreparationRequestConverter.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Globalization;

using Avalonia.Data.Converters;

using DevAgents.Application.Contracts.Dtos;
using DevAgents.Desktop.Models;

namespace DevAgents.Desktop.Services;

internal sealed class IssuePreparationRequestConverter : IMultiValueConverter
{
    public object? Convert(IList<object?> values, Type targetType, object? parameter, CultureInfo culture)
    {
        if (values is not [ObservedIssue issue, IReadOnlyList<TaskPreparationItem> requests, false])
        {
            return null;
        }

        var request = requests.LastOrDefault(item => item.Request.Sources.Any(source => source.IssueId == issue.Issue.Id));
        return request?.Request.Status is PreparationStatus.NeedsInput or PreparationStatus.Failed or PreparationStatus.Interrupted
            ? request : null;
    }
}