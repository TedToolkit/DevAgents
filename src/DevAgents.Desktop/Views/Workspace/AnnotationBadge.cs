// -----------------------------------------------------------------------
// <copyright file="AnnotationBadge.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Globalization;

using Avalonia.Controls;

namespace DevAgents.Desktop.Views;

internal static class AnnotationBadge
{
    public const double HEIGHT = 22;

    public static double Width(int number)
    {
        return Math.Max(24, 12 + (number.ToString(CultureInfo.CurrentCulture).Length * 8));
    }

    public static Border Create(object annotation, int number)
    {
        var badge = new Border()
        {
            DataContext = annotation,
            Width = Width(number),
            Height = HEIGHT,
            ZIndex = 1,
            Child = new TextBlock() { Text = number.ToString(CultureInfo.CurrentCulture), IsHitTestVisible = false, },
        };
        badge.Classes.Add("chatRegionIndex");
        return badge;
    }
}