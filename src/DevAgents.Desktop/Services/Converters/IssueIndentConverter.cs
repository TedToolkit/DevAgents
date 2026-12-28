// -----------------------------------------------------------------------
// <copyright file="IssueIndentConverter.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Globalization;

using Avalonia.Data.Converters;

namespace DevAgents.Desktop.Services;

internal sealed class IssueIndentConverter : IMultiValueConverter
{
    private static readonly string[][] _levels = Enumerable.Range(0, 6)
        .Select(depth => Enumerable.Repeat("", depth).ToArray()).ToArray();

    public object Convert(IList<object?> values, Type targetType, object? parameter, CultureInfo culture)
    {
        var depth = values is [Uri url, IReadOnlyDictionary<Uri, IssueBranch> branches] && branches.TryGetValue(url, out var branch)
            ? branch.Depth : 0;
        return depth < _levels.Length ? _levels[depth] : new[] { "", "", "", "", depth.ToString(culture), };
    }
}