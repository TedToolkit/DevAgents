// -----------------------------------------------------------------------
// <copyright file="IssueCheckedConverter.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Globalization;

using Avalonia.Data.Converters;

using DevAgents.Application.Contracts.Dtos;

namespace DevAgents.Desktop.Services;

internal sealed class IssueCheckedConverter : IMultiValueConverter
{
    public object Convert(IList<object?> values, Type targetType, object? parameter, CultureInfo culture)
    {
        return values is [ObservedIssue issue, IReadOnlyList<ObservedIssue> selected]
            && selected.Any(item => item.Issue.Id == issue.Issue.Id && item.Issue.Url == issue.Issue.Url);
    }
}