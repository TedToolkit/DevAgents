// -----------------------------------------------------------------------
// <copyright file="ChoiceSplitButton.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using Avalonia;
using Avalonia.Controls;
using Avalonia.Data;

using CommunityToolkit.Mvvm.Input;

using DevAgents.Desktop.Models;
using DevAgents.Desktop.Services;

using Material.Icons;
using Material.Icons.Avalonia;

namespace DevAgents.Desktop.Controls;

internal sealed class ChoiceSplitButton : SplitButton
{
    public static readonly StyledProperty<IReadOnlyList<SplitActionChoice>> ChoicesProperty =
        AvaloniaProperty.Register<ChoiceSplitButton, IReadOnlyList<SplitActionChoice>>(nameof(Choices), []);

    public static readonly StyledProperty<object?> SelectedValueProperty =
        AvaloniaProperty.Register<ChoiceSplitButton, object?>(nameof(SelectedValue), defaultBindingMode: BindingMode.TwoWay);

    private readonly MenuFlyout _menu = new() { Placement = PlacementMode.TopEdgeAlignedRight, };

    public ChoiceSplitButton()
    {
        Flyout = _menu;
        PopupCoordinator.Register(_menu);
    }

    public IReadOnlyList<SplitActionChoice> Choices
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
        if (e.Property == ChoicesProperty)
        {
            _menu.Items.Clear();
            foreach (var choice in Choices)
            {
                var item = new MenuItem()
                {
                    Header = choice.Label,
                    Icon = new MaterialIcon() { Kind = MaterialIconKind.Check, Width = 16, Height = 16, },
                    Command = new RelayCommand(() => SelectChoice(choice)),
                };
                _menu.Items.Add(item);
            }
        }

        if (e.Property != ChoicesProperty && e.Property != SelectedValueProperty)
        {
            return;
        }

        UpdateSelection();
    }

    private void SelectChoice(SplitActionChoice choice)
    {
        SetCurrentValue(SelectedValueProperty, choice.Value);
        _menu.Hide();
    }

    private void UpdateSelection()
    {
        Content = Choices.FirstOrDefault(choice => Equals(choice.Value, SelectedValue))?.Label;
        for (var index = 0; index < _menu.Items.Count; index++)
        {
            if (_menu.Items[index] is MenuItem { Icon: MaterialIcon icon, })
            {
                icon.Opacity = Equals(Choices[index].Value, SelectedValue) ? 1 : 0;
            }
        }
    }
}