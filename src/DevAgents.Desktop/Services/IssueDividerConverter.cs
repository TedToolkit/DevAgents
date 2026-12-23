// -----------------------------------------------------------------------
// <copyright file="IssueDividerConverter.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Globalization;

using Avalonia;
using Avalonia.Data.Converters;

using DevAgents.Application.Contracts.Dtos;

namespace DevAgents.Desktop.Services;

internal sealed class IssueDividerConverter : IMultiValueConverter
{
    public object Convert(IList<object?> values, Type targetType, object? parameter, CultureInfo culture)
    {
        return values is [ObservedIssue issue, IReadOnlyList<ObservedIssue> { Count: > 0, } items]
            && (items[^1].Issue.Id != issue.Issue.Id || items[^1].Issue.Url != issue.Issue.Url)
            ? new Thickness(0, 0, 0, 1) : new Thickness(0);
    }
}