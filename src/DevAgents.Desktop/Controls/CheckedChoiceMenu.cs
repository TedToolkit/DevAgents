// -----------------------------------------------------------------------
// <copyright file="CheckedChoiceMenu.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;

using CommunityToolkit.Mvvm.Input;

using DevAgents.Desktop.Models;
using DevAgents.Desktop.Services;

using Material.Icons;
using Material.Icons.Avalonia;

namespace DevAgents.Desktop.Controls;

internal sealed class CheckedChoiceMenu
{
    private IReadOnlyList<MenuChoice> _choices = [];

    public CheckedChoiceMenu(PlacementMode placement, Action<object> select)
    {
        Flyout = new() { Placement = placement, };
        PopupCoordinator.Register(Flyout);
        Select = select;
    }

    public MenuFlyout Flyout { get; }

    private Action<object> Select { get; }

    public void SetChoices(IReadOnlyList<MenuChoice> choices, object? selectedValue)
    {
        if (!_choices.SequenceEqual(choices))
        {
            _choices = choices;
            Flyout.Items.Clear();
            foreach (var choice in choices)
            {
                var item = new MenuItem()
                {
                    Header = CreateHeader(choice),
                    Icon = new MaterialIcon() { Kind = MaterialIconKind.Check, Width = 16, Height = 16, },
                    Command = new RelayCommand(() =>
                    {
                        Select(choice.Value);
                        Flyout.Hide();
                    }),
                };
                AutomationProperties.SetName(item, choice.Label);
                Flyout.Items.Add(item);
            }
        }

        UpdateSelection(selectedValue);
    }

    public void UpdateSelection(object? selectedValue)
    {
        for (var index = 0; index < Flyout.Items.Count; index++)
        {
            if (Flyout.Items[index] is MenuItem { Icon: MaterialIcon icon, })
            {
                icon.Opacity = Equals(_choices[index].Value, selectedValue) ? 1 : 0;
            }
        }
    }

    private static object CreateHeader(MenuChoice choice)
    {
        if (choice.Icon is not { } icon)
        {
            return choice.Label;
        }

        return new StackPanel()
        {
            Orientation = Orientation.Horizontal,
            Spacing = 6,
            Children =
            {
                new MaterialIcon() { Kind = icon, Width = 16, Height = 16, },
                new TextBlock() { Text = choice.Label, VerticalAlignment = VerticalAlignment.Center, },
            },
        };
    }
}