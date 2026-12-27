// -----------------------------------------------------------------------
// <copyright file="IssuePreparingConverter.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Globalization;

using Avalonia.Data.Converters;

using DevAgents.Application.Contracts.Dtos;
using DevAgents.Desktop.Services;

namespace DevAgents.Desktop.Services;

internal sealed class IssuePreparingConverter : IMultiValueConverter
{
    public object? Convert(IList<object?> values, Type targetType, object? parameter, CultureInfo culture)
    {
        var isPreparing = values is [ObservedIssue issue, IReadOnlySet<long> preparingIds,]
            && preparingIds.Contains(issue.Issue.Id);
        return parameter switch
        {
            "NotPreparing" => !isPreparing,
            "Tooltip" => isPreparing ? Localization.Tasks.PreparingIssueDisabledHint : null,
            _ => isPreparing,
        };
    }
}