// -----------------------------------------------------------------------
// <copyright file="InheritedSettingRow.axaml.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using Avalonia;
using Avalonia.Controls;
using Avalonia.Data;
using Avalonia.Interactivity;

namespace DevAgents.Desktop.Views;

internal sealed partial class InheritedSettingRow : UserControl
{
    public static readonly StyledProperty<string> LabelProperty = AvaloniaProperty.Register<InheritedSettingRow, string>(nameof(Label), "");

    public static readonly StyledProperty<string?> DescriptionProperty =
        AvaloniaProperty.Register<InheritedSettingRow, string?>(nameof(Description));

    public static readonly StyledProperty<bool> CanInheritProperty =
        AvaloniaProperty.Register<InheritedSettingRow, bool>(nameof(CanInherit));

    public static readonly StyledProperty<bool> IsInheritedProperty =
        AvaloniaProperty.Register<InheritedSettingRow, bool>(nameof(IsInherited), defaultBindingMode: BindingMode.TwoWay);

    public static readonly StyledProperty<Control?> EditorProperty =
        AvaloniaProperty.Register<InheritedSettingRow, Control?>(nameof(Editor));

    public static readonly StyledProperty<double> EditorWidthProperty =
        AvaloniaProperty.Register<InheritedSettingRow, double>(nameof(EditorWidth), 140);

    public InheritedSettingRow()
    {
        InitializeComponent();
    }

    public string Label
    {
        get
        {
            return GetValue(LabelProperty);
        }

        set
        {
            SetValue(LabelProperty, value);
        }
    }

    public bool CanInherit
    {
        get
        {
            return GetValue(CanInheritProperty);
        }

        set
        {
            SetValue(CanInheritProperty, value);
        }
    }

    public string? Description
    {
        get
        {
            return GetValue(DescriptionProperty);
        }

        set
        {
            SetValue(DescriptionProperty, value);
        }
    }

    public bool IsInherited
    {
        get
        {
            return GetValue(IsInheritedProperty);
        }

        set
        {
            SetValue(IsInheritedProperty, value);
        }
    }

    public Control? Editor
    {
        get
        {
            return GetValue(EditorProperty);
        }

        set
        {
            SetValue(EditorProperty, value);
        }
    }

    public double EditorWidth
    {
        get
        {
            return GetValue(EditorWidthProperty);
        }

        set
        {
            SetValue(EditorWidthProperty, value);
        }
    }

    private void ToggleInheritance(object? sender, RoutedEventArgs args)
    {
        SetCurrentValue(IsInheritedProperty, !IsInherited);
    }
}