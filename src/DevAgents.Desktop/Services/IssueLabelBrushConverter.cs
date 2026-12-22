// -----------------------------------------------------------------------
// <copyright file="IssueLabelBrushConverter.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Globalization;

using Avalonia.Data.Converters;
using Avalonia.Media;

namespace DevAgents.Desktop.Services;

internal sealed class IssueLabelBrushConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        var hex = (value as string)?.TrimStart('#');
        var color = hex is { Length: 6, } && uint.TryParse(hex, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var rgb)
            ? Color.FromRgb((byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb) : Color.FromRgb(226, 232, 240);
        if (parameter is "Foreground")
        {
            var luminance = (0.2126 * Linear(color.R)) + (0.7152 * Linear(color.G)) + (0.0722 * Linear(color.B));
            return luminance > 0.179 ? Brushes.Black : Brushes.White;
        }

        return new SolidColorBrush(color);
    }

    private static double Linear(byte value)
    {
        var ratio = value / 255d;
        return ratio <= 0.04045 ? ratio / 12.92 : Math.Pow((ratio + 0.055) / 1.055, 2.4);
    }

    public object? ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        throw new NotSupportedException();
    }
}