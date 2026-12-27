// -----------------------------------------------------------------------
// <copyright file="IssueLabelBrushConverter.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Collections.Concurrent;
using System.Globalization;

using Avalonia.Data.Converters;
using Avalonia.Media;
using Avalonia.Media.Immutable;

using DevAgents.Application.Contracts.Dtos;

namespace DevAgents.Desktop.Services;

internal sealed class IssueLabelBrushConverter : IValueConverter
{
    private static readonly ConcurrentDictionary<Color, ImmutableSolidColorBrush> _brushes = [];

    public static string? TypeColor(NativeIssue issue)
    {
        if (!string.IsNullOrWhiteSpace(issue.IssueTypeColor))
        {
            return issue.IssueTypeColor;
        }

        return issue.IssueType?.ToUpperInvariant() switch
        {
            "FEATURE" => "blue",
            "BUG" => "red",
            "TASK" => "yellow",
            _ => null,
        };
    }

    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        var color = ParseColor(value is NativeIssue issue ? TypeColor(issue) : value as string);
        var useDarkText = Luminance(color) > 0.179;
        if (parameter is "Foreground")
        {
            return useDarkText ? Brushes.Black : Brushes.White;
        }

        if (parameter is "Border")
        {
            color = Color.FromRgb((byte)(color.R * 0.78), (byte)(color.G * 0.78), (byte)(color.B * 0.78));
        }
        else
        {
            color = ReadableBackground(color, useDarkText);
        }

        if (_brushes.TryGetValue(color, out var existing))
        {
            return existing;
        }

        return _brushes.Count < 256 ? _brushes.GetOrAdd(color, static item => new(item)) : new ImmutableSolidColorBrush(color);
    }

    private static Color ParseColor(string? value)
    {
        var hex = value?.TrimStart('#');
        if (hex is { Length: 6, } && uint.TryParse(hex, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var rgb))
        {
            return Color.FromRgb((byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb);
        }

        return value?.ToUpperInvariant() switch
        {
            "BLUE" => Color.FromRgb(9, 105, 218),
            "RED" => Color.FromRgb(207, 34, 46),
            "YELLOW" => Color.FromRgb(255, 218, 112),
            "GREEN" => Color.FromRgb(26, 127, 55),
            "PURPLE" => Color.FromRgb(130, 80, 223),
            "ORANGE" => Color.FromRgb(188, 76, 0),
            "PINK" => Color.FromRgb(191, 57, 137),
            "GRAY" or "GREY" => Color.FromRgb(110, 119, 129),
            _ => Color.FromRgb(226, 232, 240),
        };
    }

    private static double Linear(byte value)
    {
        var ratio = value / 255d;
        return ratio <= 0.04045 ? ratio / 12.92 : Math.Pow((ratio + 0.055) / 1.055, 2.4);
    }

    private static double Luminance(in Color color)
    {
        return (0.2126 * Linear(color.R)) + (0.7152 * Linear(color.G)) + (0.0722 * Linear(color.B));
    }

    private static Color ReadableBackground(in Color original, bool useDarkText)
    {
        // Slightly soften light labels and keep a stronger contrast for compact badge text.
        var color = original;
        var target = useDarkText ? 255 : 0;
        if (useDarkText)
        {
            color = Blend(color, target);
        }

        while (useDarkText ? Luminance(color) < 0.3 : Luminance(color) > 0.1)
        {
            color = Blend(color, target);
        }

        return color;
    }

    private static Color Blend(in Color color, int target)
    {
        return Color.FromRgb((byte)Math.Round((color.R * 0.85) + (target * 0.15)),
            (byte)Math.Round((color.G * 0.85) + (target * 0.15)),
            (byte)Math.Round((color.B * 0.85) + (target * 0.15)));
    }

    public object? ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        throw new NotSupportedException();
    }
}