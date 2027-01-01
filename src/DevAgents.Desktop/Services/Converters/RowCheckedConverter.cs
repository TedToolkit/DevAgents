// -----------------------------------------------------------------------
// <copyright file="RowCheckedConverter.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Globalization;

using Avalonia.Data.Converters;

using DevAgents.Desktop.ViewModels;

namespace DevAgents.Desktop.Services;

internal sealed class RowCheckedConverter : IMultiValueConverter
{
    public object Convert(IList<object?> values, Type targetType, object? parameter, CultureInfo culture)
    {
        return values is [object row, WorkspaceBrowserViewModel browser, int] && browser.IsRowSelected(row);
    }
}