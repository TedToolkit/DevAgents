// -----------------------------------------------------------------------
// <copyright file="Deferred.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using Avalonia;
using Avalonia.Controls;

namespace DevAgents.Desktop.Controls;

/// <summary>Keeps a named XAML child out of layout and styling until its panel needs it.</summary>
internal sealed class Deferred : AvaloniaObject
{
    public static readonly AttachedProperty<Control?> ChildProperty =
        AvaloniaProperty.RegisterAttached<Deferred, Panel, Control?>("Child");

    public static Control? GetChild(Panel panel)
    {
        return panel.GetValue(ChildProperty);
    }

    public static void SetChild(Panel panel, Control? child)
    {
        panel.SetValue(ChildProperty, child);
    }

    public static void Attach(Panel panel)
    {
        if (GetChild(panel) is not { } child)
        {
            return;
        }

        panel.ClearValue(ChildProperty);
        panel.Children.Add(child);
    }
}