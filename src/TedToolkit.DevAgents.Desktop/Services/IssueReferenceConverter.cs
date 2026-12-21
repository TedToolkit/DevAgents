// -----------------------------------------------------------------------
// <copyright file="IssueReferenceConverter.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Globalization;

using Avalonia.Data.Converters;

using TedToolkit.DevAgents.Application.Contracts.Dtos;

namespace TedToolkit.DevAgents.Desktop.Services;

internal sealed class IssueReferenceConverter : IMultiValueConverter
{
    public object? Convert(IList<object?> values, Type targetType, object? parameter, CultureInfo culture)
    {
        return values is [ObservedIssue source, IReadOnlyList<ManagedIssue> issues]
            ? issues.FirstOrDefault(issue => issue.Source.Issue.Id == source.Issue.Id)?.Reference ?? "—"
            : "—";
    }
}