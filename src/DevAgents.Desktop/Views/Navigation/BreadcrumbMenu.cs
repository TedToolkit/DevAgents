// -----------------------------------------------------------------------
// <copyright file="BreadcrumbMenu.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.VisualTree;

using DevAgents.Desktop.Models;

using Material.Icons;
using Material.Icons.Avalonia;

namespace DevAgents.Desktop.Views;

internal sealed class BreadcrumbMenu
{
    private const int PAGE_SIZE = 9;

    public BreadcrumbMenu(IReadOnlyList<WorkspaceBreadcrumb> choices)
    {
        Populate(Flyout.Items, choices);
    }

    public BreadcrumbMenu(Func<Task<IReadOnlyList<WorkspaceBreadcrumb>>> load)
    {
        var pending = CreateMenuItem(Localization.Menu.LoadingItems, null);
        pending.IsEnabled = false;
        Flyout.Items.Add(pending);
        Flyout.Opened += async (_, _) =>
        {
            var choices = await LoadChoicesAsync(load).ConfigureAwait(true);
            if (!Flyout.IsOpen)
            {
                return;
            }

            if (choices.Count == 0)
            {
                pending.Header = Localization.Menu.NoMatchingItems;
                return;
            }

            Flyout.Items.Remove(pending);
            Populate(Flyout.Items, choices);
        };
    }

    public MenuFlyout Flyout { get; } = new();

    private void Populate(ItemCollection items, IReadOnlyList<WorkspaceBreadcrumb> choices)
    {
        if (choices.Count <= PAGE_SIZE)
        {
            foreach (var choice in choices)
            {
                items.Add(CreateItem(choice));
            }

            return;
        }

        var search = new TextBox()
        {
            PlaceholderText = Localization.Issues.SearchAction,
            Width = 215,
            MinHeight = 26,
            Padding = new(6, 3),
        };
        AutomationProperties.SetName(search, Localization.Issues.SearchAction);
        var searchItem = new MenuItem() { Header = search, StaysOpenOnClick = true, Padding = new(3), MinHeight = 28, };
        items.Add(searchItem);
        var startIndex = items.Count;
        var previous = CreateMenuItem(Localization.Menu.NavigateBack, MaterialIconKind.ChevronLeft);
        var next = CreateMenuItem(Localization.Issues.FilterMore, MaterialIconKind.ChevronDown);
        previous.StaysOpenOnClick = true;
        next.StaysOpenOnClick = true;
        items.Add(previous);
        items.Add(next);
        var resultCount = 0;
        var page = 0;
        var matches = choices;
        var searchGeneration = 0;
        var currentQuery = "";

        void Render()
        {
            for (var index = 0; index < resultCount; index++)
            {
                items.RemoveAt(startIndex);
            }

            page = Math.Min(page, Math.Max(0, (matches.Count - 1) / PAGE_SIZE));
            var offset = page * PAGE_SIZE;
            var visible = matches.Skip(offset).Take(PAGE_SIZE).ToArray();
            resultCount = visible.Length;
            for (var index = 0; index < visible.Length; index++)
            {
                items.Insert(startIndex + index, CreateItem(visible[index]));
            }

            if (visible.Length == 0)
            {
                items.Insert(startIndex, new MenuItem() { Header = Localization.Menu.NoMatchingItems, IsEnabled = false, });
                resultCount = 1;
            }

            previous.IsVisible = page > 0;
            var remaining = matches.Count - offset - visible.Length;
            next.IsVisible = remaining > 0;
            next.Header = $"{Localization.Issues.FilterMore} ({remaining})";
        }

        previous.Click += (_, _) =>
        {
            page--;
            Render();
        };
        next.Click += (_, _) =>
        {
            page++;
            Render();
        };
        search.TextChanged += async (_, _) =>
        {
            var query = search.Text?.Trim() ?? "";
            if (query == currentQuery)
            {
                return;
            }

            currentQuery = query;
            var generation = ++searchGeneration;
            var filtered = choices;
            if (!string.IsNullOrEmpty(query))
            {
                filtered = choices.Count >= 128
                    ? await Task.Run(() => choices.Where(choice => Matches(choice, query)).ToArray()).ConfigureAwait(true)
                    : choices.Where(choice => Matches(choice, query)).ToArray();
            }

            if (generation != searchGeneration || !Flyout.IsOpen)
            {
                return;
            }

            matches = filtered;
            page = 0;
            Render();
        };
        Render();
    }

    private MenuItem CreateItem(WorkspaceBreadcrumb choice)
    {
        var item = CreateMenuItem(choice.Label, choice.Icon, choice.IconBrush);
        if (choice.Avatar is not null)
        {
            item.Icon = new Image() { Source = choice.Avatar, Width = 15, Height = 15, };
        }

        if (choice.Children is null)
        {
            AttachNavigation(item, choice);
            return item;
        }

        // Click the row to navigate, or hover/use the trailing arrow to explore its children.
        if (choice.Navigate is not null)
        {
            item.AddHandler(InputElement.PointerReleasedEvent, (_, args) =>
            {
                var point = args.GetPosition(item);
                if (args.InitialPressMouseButton != MouseButton.Left || point.X >= item.Bounds.Width - 24
                    || !IsOwnMenuRow(item, args.Source) || !choice.Navigate.CanExecute(null))
                {
                    return;
                }

                args.Handled = true;
                Flyout.Hide();
                choice.Navigate.Execute(null);
            }, RoutingStrategies.Tunnel, handledEventsToo: true);
            item.AddHandler(InputElement.KeyDownEvent, (_, args) =>
            {
                if (args.Key != Key.Enter || !IsOwnMenuRow(item, args.Source) || !choice.Navigate.CanExecute(null))
                {
                    return;
                }

                args.Handled = true;
                Flyout.Hide();
                choice.Navigate.Execute(null);
            }, RoutingStrategies.Tunnel, handledEventsToo: true);
        }

        var pending = CreateMenuItem(Localization.Menu.LoadingItems, null);
        pending.IsEnabled = false;
        item.Items.Add(pending);
        var loaded = false;
        item.SubmenuOpened += async (_, args) =>
        {
            if (loaded || !ReferenceEquals(args.Source, item))
            {
                return;
            }

            loaded = true;
            var children = await LoadChoicesAsync(choice.Children).ConfigureAwait(true);
            if (!Flyout.IsOpen)
            {
                return;
            }

            if (children.Count == 0)
            {
                pending.Header = Localization.Menu.NoMatchingItems;
                return;
            }

            item.Items.Remove(pending);
            Populate(item.Items, children);
        };
        return item;
    }

    private static bool IsOwnMenuRow(MenuItem item, object? source)
    {
        return source is Visual visual && ReferenceEquals(item, visual as MenuItem ?? visual.FindAncestorOfType<MenuItem>());
    }

    private static async Task<IReadOnlyList<WorkspaceBreadcrumb>> LoadChoicesAsync(Func<Task<IReadOnlyList<WorkspaceBreadcrumb>>> load)
    {
        try
        {
            return await load().ConfigureAwait(true);
        }
        catch (Exception exception) when (exception is InvalidOperationException or ArgumentException or OperationCanceledException)
        {
            return [];
        }
    }

    private void AttachNavigation(MenuItem item, WorkspaceBreadcrumb choice)
    {
        item.IsEnabled = choice.Navigate?.CanExecute(null) == true;
        item.Click += (_, _) =>
        {
            Flyout.Hide();
            if (choice.Navigate?.CanExecute(null) != true)
            {
                return;
            }

            choice.Navigate.Execute(null);
        };
    }

    private static MenuItem CreateMenuItem(string label, MaterialIconKind? icon, IBrush? iconBrush = null)
    {
        var iconControl = icon is { } kind ? new MaterialIcon() { Kind = kind, Width = 15, Height = 15, } : null;
        if (iconControl is not null && iconBrush is not null)
        {
            iconControl.Foreground = iconBrush;
        }

        return new()
        {
            Header = new TextBlock() { Text = label, TextTrimming = TextTrimming.CharacterEllipsis, MaxWidth = 245, FontSize = 13, },
            Icon = iconControl,
            MinHeight = 26,
            Padding = new(5, 2),
            MaxWidth = 330,
        };
    }

    private static bool Matches(WorkspaceBreadcrumb choice, string query)
    {
        return choice.Label.Contains(query, StringComparison.OrdinalIgnoreCase)
            || choice.SearchText?.Contains(query, StringComparison.OrdinalIgnoreCase) == true;
    }
}