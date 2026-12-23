// -----------------------------------------------------------------------
// <copyright file="ChoiceSplitButton.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using Avalonia;
using Avalonia.Controls;
using Avalonia.Data;

using DevAgents.Desktop.Models;

namespace DevAgents.Desktop.Controls;

internal sealed class ChoiceSplitButton : SplitButton
{
    public static readonly StyledProperty<IReadOnlyList<MenuChoice>> ChoicesProperty =
        AvaloniaProperty.Register<ChoiceSplitButton, IReadOnlyList<MenuChoice>>(nameof(Choices), []);

    public static readonly StyledProperty<object?> SelectedValueProperty =
        AvaloniaProperty.Register<ChoiceSplitButton, object?>(nameof(SelectedValue), defaultBindingMode: BindingMode.TwoWay);

    private readonly CheckedChoiceMenu _menu;

    public ChoiceSplitButton()
    {
        _menu = new(PlacementMode.TopEdgeAlignedRight, value => SetCurrentValue(SelectedValueProperty, value));
        Flyout = _menu.Flyout;
    }

    public IReadOnlyList<MenuChoice> Choices
    {
        get
        {
            return GetValue(ChoicesProperty);
        }

        set
        {
            SetValue(ChoicesProperty, value);
        }
    }

    public object? SelectedValue
    {
        get
        {
            return GetValue(SelectedValueProperty);
        }

        set
        {
            SetValue(SelectedValueProperty, value);
        }
    }

    protected override Type StyleKeyOverride
    {
        get
        {
            return typeof(SplitButton);
        }
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs e)
    {
        base.OnPropertyChanged(e);
        if (e.Property != ChoicesProperty && e.Property != SelectedValueProperty)
        {
            return;
        }

        Content = Choices.FirstOrDefault(choice => Equals(choice.Value, SelectedValue))?.Label;
        _menu.SetChoices(Choices, SelectedValue);
    }
}