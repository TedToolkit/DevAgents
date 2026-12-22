// -----------------------------------------------------------------------
// <copyright file="IssueQueryEditor.axaml.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Templates;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;

using DevAgents.Desktop.Services;
using DevAgents.Desktop.ViewModels;

namespace DevAgents.Desktop.Views;

internal sealed partial class IssueQueryEditor : UserControl
{
    private string? _appliedQuery;

    public IssueQueryEditor()
    {
        InitializeComponent();
        IssueSearchBox.AddHandler(KeyDownEvent, QueryKeyDown, RoutingStrategies.Tunnel);
    }

    private void QueryTextChanged(object? sender, TextChangedEventArgs args)
    {
        Dispatcher.UIThread.Post(() =>
        {
            if (!IssueSearchBox.IsKeyboardFocusWithin || _appliedQuery == IssueSearchBox.Text)
            {
                return;
            }

            _appliedQuery = null;
            PopulateSuggestions();
        });
    }

    private void QueryFocused(object? sender, RoutedEventArgs args)
    {
        if (_appliedQuery == IssueSearchBox.Text)
        {
            return;
        }

        _appliedQuery = null;
        PopulateSuggestions();
    }

    private void QueryLostFocus(object? sender, RoutedEventArgs args)
    {
        Dispatcher.UIThread.Post(() =>
        {
            if (IssueSearchBox.IsKeyboardFocusWithin || QuerySuggestions.IsKeyboardFocusWithin)
            {
                return;
            }

            QuerySuggestions.IsVisible = false;
        }, DispatcherPriority.Background);
    }

    private void PopulateSuggestions()
    {
        if (DataContext is not WorkspaceBrowserViewModel model)
        {
            return;
        }

        var suggestions = IssueQuery.Suggest(IssueSearchBox.Text ?? "", IssueSearchBox.CaretIndex, model.IssueQueryOptions);
        QuerySuggestions.ItemsSource = suggestions;
        QuerySuggestions.SelectedIndex = -1;
        QuerySuggestions.IsVisible = suggestions.Count > 0;
    }

    private void QueryKeyDown(object? sender, KeyEventArgs args)
    {
        if (!QuerySuggestions.IsVisible)
        {
            return;
        }

        switch (args.Key)
        {
            case Key.Down:
                QuerySuggestions.SelectedIndex = Math.Min(QuerySuggestions.ItemCount - 1, QuerySuggestions.SelectedIndex + 1);
                QuerySuggestions.ScrollIntoView(QuerySuggestions.SelectedIndex);
                break;

            case Key.Up:
                QuerySuggestions.SelectedIndex = Math.Max(0, QuerySuggestions.SelectedIndex - 1);
                QuerySuggestions.ScrollIntoView(QuerySuggestions.SelectedIndex);
                break;

            case Key.Enter:
            case Key.Tab:
                if (QuerySuggestions.SelectedItem is not IssueQuerySuggestion selected)
                {
                    return;
                }

                ApplySuggestion(selected);
                break;

            case Key.Escape:
                QuerySuggestions.IsVisible = false;
                break;

            default:
                return;
        }

        args.Handled = true;
    }

    private void ChooseSuggestion(object? sender, RoutedEventArgs args)
    {
        if (sender is not Button { DataContext: IssueQuerySuggestion suggestion, })
        {
            return;
        }

        ApplySuggestion(suggestion);
    }

    private void ApplySuggestion(IssueQuerySuggestion suggestion)
    {
        if (DataContext is not WorkspaceBrowserViewModel model)
        {
            return;
        }

        _appliedQuery = suggestion.Query;
        model.Search = suggestion.Query;
        IssueSearchBox.Focus();
        IssueSearchBox.CaretIndex = suggestion.Caret;
        if (suggestion.Option.Value.Length == 0)
        {
            PopulateSuggestions();
            return;
        }

        QuerySuggestions.IsVisible = false;
    }

    private void OpenFilter(object? sender, RoutedEventArgs args)
    {
        if (DataContext is not WorkspaceBrowserViewModel model || sender is not Button { Tag: string qualifier, } button)
        {
            return;
        }

        QuerySuggestions.IsVisible = false;
        var options = model.IssueQueryOptions.Where(option => option.Qualifier == qualifier).ToArray();
        var input = new TextBox() { PlaceholderText = Localization.Issues.FilterSearch, };
        var list = new ListBox()
        {
            ItemsSource = options,
            ItemTemplate = (IDataTemplate)Resources["FilterOptionTemplate"]!,
            MaxHeight = 250,
        };
        var empty = new TextBlock() { Text = Localization.Issues.NoFilterValues, IsVisible = options.Length == 0, };
        var panel = new StackPanel() { Width = 240, Spacing = 6, };
        panel.Children.Add(input);
        panel.Children.Add(list);
        panel.Children.Add(empty);
        var flyout = new Flyout() { Content = panel, Placement = PlacementMode.BottomEdgeAlignedLeft, };
        input.TextChanged += (_, _) =>
        {
            var matches = options.Where(option => option.Value.Contains(input.Text ?? "", StringComparison.OrdinalIgnoreCase)).ToArray();
            list.ItemsSource = matches;
            empty.IsVisible = matches.Length == 0;
        };
        list.SelectionChanged += (_, _) =>
        {
            if (list.SelectedItem is not IssueQueryOption option)
            {
                return;
            }

            model.Search = IssueQuery.Toggle(model.Search, option);
            flyout.Hide();
        };
        flyout.ShowAt(button);
        input.Focus();
    }

    private void RemoveFilter(object? sender, RoutedEventArgs args)
    {
        if (DataContext is not WorkspaceBrowserViewModel model || sender is not Button { DataContext: IssueQueryChip chip, })
        {
            return;
        }

        model.Search = IssueQuery.Remove(model.Search, chip.Token);
    }

    private void ClearQuery(object? sender, RoutedEventArgs args)
    {
        if (DataContext is not WorkspaceBrowserViewModel model)
        {
            return;
        }

        model.Search = "";
    }
}