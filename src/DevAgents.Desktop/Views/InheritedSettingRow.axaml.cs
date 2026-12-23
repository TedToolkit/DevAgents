// -----------------------------------------------------------------------
// <copyright file="InheritedSettingRow.axaml.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using Avalonia;
using Avalonia.Controls;
using Avalonia.Data;

using DevAgents.Desktop.Controls;

using Material.Icons;

namespace DevAgents.Desktop.Views;

internal sealed partial class InheritedSettingRow : UserControl
{
    public static readonly StyledProperty<string> LabelProperty = AvaloniaProperty.Register<InheritedSettingRow, string>(nameof(Label), "");

    public static readonly StyledProperty<bool> CanInheritProperty =
        AvaloniaProperty.Register<InheritedSettingRow, bool>(nameof(CanInherit));

    public static readonly StyledProperty<bool> IsInheritedProperty =
        AvaloniaProperty.Register<InheritedSettingRow, bool>(nameof(IsInherited), defaultBindingMode: BindingMode.TwoWay);

    public static readonly StyledProperty<Control?> EditorProperty =
        AvaloniaProperty.Register<InheritedSettingRow, Control?>(nameof(Editor));

    private readonly CheckedChoiceMenu _menu;

    public InheritedSettingRow()
    {
        InitializeComponent();
        _menu = new(PlacementMode.BottomEdgeAlignedLeft, value => SetCurrentValue(IsInheritedProperty, (bool)value));
        ModeButton.Flyout = _menu.Flyout;
        _menu.Flyout.Opening += (_, _) => UpdateChoices();
        UpdateChoices();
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

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property != IsInheritedProperty)
        {
            return;
        }

        _menu?.UpdateSelection(IsInherited);
    }

    private void UpdateChoices()
    {
        _menu.SetChoices([
            new(Localization.ProjectSettings.Inherited, true, MaterialIconKind.LinkVariant),
            new(Localization.ProjectSettings.Custom, false, MaterialIconKind.PencilOutline),
        ], IsInherited);
    }
}