// -----------------------------------------------------------------------
// <copyright file="IssueReferenceConverter.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Globalization;

using Avalonia.Data.Converters;

using DevAgents.Application.Contracts.Dtos;

namespace DevAgents.Desktop.Services;

internal sealed class IssueReferenceConverter : IMultiValueConverter
{
    public object? Convert(IList<object?> values, Type targetType, object? parameter, CultureInfo culture)
    {
        if (values is not [ObservedIssue source, IReadOnlyList<ManagedIssue> issues])
        {
            return null;
        }

        var managed = issues.FirstOrDefault(issue => issue.Source.Issue.Url == source.Issue.Url
            && issue.Source.Issue.Id == source.Issue.Id);
        if (parameter is "AnnotationCount")
        {
            var annotation = managed?.CurrentAnnotation;
            var count = (annotation?.Comments?.Count ?? 0) + (string.IsNullOrWhiteSpace(annotation?.Markdown) ? 0 : 1);
            return count > 0 ? count.ToString(culture) : null;
        }

        return managed?.Reference;
    }
}