// -----------------------------------------------------------------------
// <copyright file="TaskDownstreamCountConverter.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Globalization;

using Avalonia.Data.Converters;

using DevAgents.Desktop.Models;
using DevAgents.Desktop.ViewModels;

namespace DevAgents.Desktop.Services;

internal sealed class TaskDownstreamCountConverter : IMultiValueConverter
{
    public object Convert(IList<object?> values, Type targetType, object? parameter, CultureInfo culture)
    {
        var count = values is [WorkspaceBrowserViewModel browser, { } row, IReadOnlyDictionary<TaskSelectionKey, int> counts]
            && browser.SelectionKey(row) is { } key
            ? counts.GetValueOrDefault(key) : 0;
        return count.ToString(culture);
    }
}