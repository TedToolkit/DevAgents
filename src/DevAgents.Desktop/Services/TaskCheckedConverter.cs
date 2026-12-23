// -----------------------------------------------------------------------
// <copyright file="TaskCheckedConverter.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Globalization;

using Avalonia.Data.Converters;

using DevAgents.Desktop.Models;
using DevAgents.Desktop.ViewModels;

namespace DevAgents.Desktop.Services;

internal sealed class TaskCheckedConverter : IMultiValueConverter
{
    public object Convert(IList<object?> values, Type targetType, object? parameter, CultureInfo culture)
    {
        return values is [object row, WorkspaceBrowserViewModel model, IReadOnlyList<TaskSelectionKey> selected]
            && model.SelectionKey(row) is { } key && selected.Contains(key);
    }
}