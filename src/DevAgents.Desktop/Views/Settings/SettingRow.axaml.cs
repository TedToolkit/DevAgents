// -----------------------------------------------------------------------
// <copyright file="SettingRow.axaml.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using Avalonia;
using Avalonia.Controls;

namespace DevAgents.Desktop.Views;

internal sealed partial class SettingRow : UserControl
{
    public static readonly StyledProperty<string> LabelProperty =
        AvaloniaProperty.Register<SettingRow, string>(nameof(Label), "");

    public static readonly StyledProperty<string?> DescriptionProperty =
        AvaloniaProperty.Register<SettingRow, string?>(nameof(Description));

    public static readonly StyledProperty<Control?> EditorProperty =
        AvaloniaProperty.Register<SettingRow, Control?>(nameof(Editor));

    public static readonly StyledProperty<double> EditorWidthProperty =
        AvaloniaProperty.Register<SettingRow, double>(nameof(EditorWidth), 140);

    public static readonly StyledProperty<Control?> TrailingContentProperty =
        AvaloniaProperty.Register<SettingRow, Control?>(nameof(TrailingContent));

    public SettingRow()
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

    public Control? TrailingContent
    {
        get
        {
            return GetValue(TrailingContentProperty);
        }

        set
        {
            SetValue(TrailingContentProperty, value);
        }
    }
}