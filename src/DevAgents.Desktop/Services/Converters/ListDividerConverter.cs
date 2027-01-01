// -----------------------------------------------------------------------
// <copyright file="ListDividerConverter.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Collections;
using System.Globalization;

using Avalonia;
using Avalonia.Data.Converters;

namespace DevAgents.Desktop.Services;

internal sealed class ListDividerConverter : IMultiValueConverter
{
    public object Convert(IList<object?> values, Type targetType, object? parameter, CultureInfo culture)
    {
        return values is [var item, IList { Count: > 0, } items] && !Equals(items[^1], item)
            ? new Thickness(0, 0, 0, 1)
            : new Thickness(0);
    }
}