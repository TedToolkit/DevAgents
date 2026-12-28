// -----------------------------------------------------------------------
// <copyright file="AnnotationInteraction.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.VisualTree;

namespace DevAgents.Desktop.Views;

internal static class AnnotationInteraction
{
    internal static bool IsCardTap(object? source, Border card)
    {
        // Let editors keep their caret and buttons handle their own action.
        return source is Visual visual && !visual.GetSelfAndVisualAncestors()
            .TakeWhile(control => control != card).Any(control => control is Button or TextBox or ScrollBar);
    }

    internal static bool IsBackground(object? source, Visual? surface = null)
    {
        return source is Visual visual && !visual.GetSelfAndVisualAncestors()
            .Any(control => control is Button or ScrollBar || control == surface
                || (control is Border border && border.Classes.Contains("annotationCard")));
    }
}