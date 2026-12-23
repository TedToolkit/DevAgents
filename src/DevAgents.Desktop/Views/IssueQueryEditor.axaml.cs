// -----------------------------------------------------------------------
// <copyright file="IssueQueryEditor.axaml.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Templates;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Threading;

using DevAgents.Desktop.Services;
using DevAgents.Desktop.ViewModels;

namespace DevAgents.Desktop.Views;

internal sealed partial class IssueQueryEditor : UserControl
{
    private string? _appliedQuery;

    private bool _clearingQuery;

    public IssueQueryEditor()
    {
        InitializeComponent();
        PopupCoordinator.Register(IssueMoreFilters.Flyout);
        PopupCoordinator.RegisterInline(IssueSearchBox, QuerySuggestions);
        IssueSearchBox.AddHandler(KeyDownEvent, QueryKeyDown, RoutingStrategies.Tunnel);
    }

    private void QueryTextChanged(object? sender, TextChangedEventArgs args)
    {
        if (_clearingQuery)
        {
            return;
        }

        if (DataContext is WorkspaceBrowserViewModel model && IssueSearchBox.IsKeyboardFocusWithin
            && model.IssueQueryText != (IssueSearchBox.Text ?? ""))
        {
            model.IssueQueryText = IssueSearchBox.Text ?? "";
        }

        Dispatcher.UIThread.Post(() =>
        {
            if (!IssueSearchBox.IsKeyboardFocusWithin || _appliedQuery == IssueSearchBox.Text
                || DataContext is not WorkspaceBrowserViewModel activeModel || activeModel.IssueQueryText != IssueSearchBox.Text)
            {
                return;
            }

            activeModel.CommitCompletedIssueQuery();
            _appliedQuery = null;
            PopulateSuggestions();
        });
    }

    private void QueryFocused(object? sender, RoutedEventArgs args)
    {
        PopupCoordinator.CloseActive();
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

        var query = IssueSearchBox.Text ?? "";
        if (string.IsNullOrWhiteSpace(query))
        {
            QuerySuggestions.ItemsSource = Array.Empty<IssueQuerySuggestion>();
            QuerySuggestions.IsVisible = false;
            return;
        }

        var suggestions = IssueQuery.Suggest(query, IssueSearchBox.CaretIndex, model.IssueQueryOptions);
        QuerySuggestions.ItemsSource = suggestions;
        QuerySuggestions.SelectedIndex = -1;
        QuerySuggestions.IsVisible = suggestions.Count > 0;
    }

    private void QueryKeyDown(object? sender, KeyEventArgs args)
    {
        if (args.Key == Key.Enter && (!QuerySuggestions.IsVisible || QuerySuggestions.SelectedItem is not IssueQuerySuggestion))
        {
            ApplySearch();
            args.Handled = true;
            return;
        }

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

        model.IssueQueryText = suggestion.Query;
        model.CommitCompletedIssueQuery();
        _appliedQuery = model.IssueQueryText;
        IssueSearchBox.Focus();
        IssueSearchBox.CaretIndex = Math.Min(suggestion.Caret, model.IssueQueryText.Length);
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

        OpenFilterFor(button, qualifier, model);
    }

    private void OpenMoreFilter(object? sender, RoutedEventArgs args)
    {
        if (DataContext is not WorkspaceBrowserViewModel model || sender is not MenuItem { Tag: string qualifier, })
        {
            return;
        }

        Dispatcher.UIThread.Post(() =>
        {
            if (!ReferenceEquals(DataContext, model))
            {
                return;
            }

            OpenFilterFor(IssueMoreFilters, qualifier, model);
        }, DispatcherPriority.Background);
    }

    private void OpenFilterFor(Button button, string qualifier, WorkspaceBrowserViewModel model)
    {
        QuerySuggestions.IsVisible = false;
        if (qualifier == "time")
        {
            OpenTimeFilter(button, model);
            return;
        }

        var options = model.IssueQueryOptions.Where(option => qualifier switch
        {
            "field" => IssueQuery.IsFieldQualifier(option.Qualifier)
                || (option.Qualifier == "no" && IssueQuery.IsFieldQualifier(option.Value)),
            _ => option.Qualifier == qualifier || (option.Qualifier == "no" && option.Value == qualifier),
        }).OrderBy(option => IssueQuery.GetFieldName(option.Qualifier == "no" ? option.Value : option.Qualifier),
            StringComparer.OrdinalIgnoreCase).ThenBy(option => option switch
            {
                { IsAny: true, } => 0,
                { Qualifier: "no", } => 1,
                _ => 2,
            })
            .ThenBy(option => option.DisplayValue, StringComparer.OrdinalIgnoreCase).ToArray();
        var input = new TextBox() { PlaceholderText = Localization.Issues.FilterSearch, };
        var list = new ListBox()
        {
            ItemsSource = options,
            ItemTemplate = (IDataTemplate)Resources["FilterOptionTemplate"]!,
            MaxHeight = 250,
        };
        list.Classes.Add("issueFilterOptions");
        var empty = new TextBlock() { Text = Localization.Issues.NoFilterValues, IsVisible = options.Length == 0, };
        var panel = new StackPanel() { Width = 240, Spacing = 4, };
        panel.Children.Add(input);
        panel.Children.Add(list);
        panel.Children.Add(empty);
        var flyout = CreateFilterFlyout(panel);
        input.TextChanged += (_, _) =>
        {
            var matches = options.Where(option => option.DisplayValue.Contains(input.Text ?? "", StringComparison.OrdinalIgnoreCase)
                    || option.Value.Contains(input.Text ?? "", StringComparison.OrdinalIgnoreCase)
                    || option.FullName?.Contains(input.Text ?? "", StringComparison.OrdinalIgnoreCase) == true)
                .ToArray();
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

    private void OpenTimeFilter(Button button, WorkspaceBrowserViewModel model)
    {
        var time = new IssueTimeFilterView();
        time.Initialize(model.Search);
        var flyout = CreateFilterFlyout(time);
        time.Applied += (_, option) =>
        {
            model.Search = IssueQuery.Set(model.Search, option);
            flyout.Hide();
        };
        flyout.ShowAt(button);
    }

    private Flyout CreateFilterFlyout(Control content)
    {
        var background = Avalonia.Application.Current?.TryGetResource("PrototypePanelBrush", ActualThemeVariant, out var value) == true
            && value is IBrush brush ? brush : Brushes.White;
        var border = new Border() { Background = background, Padding = new(6), CornerRadius = new(8), Child = content, };
        var flyout = new Flyout() { Content = border, Placement = PlacementMode.BottomEdgeAlignedRight, };
        PopupCoordinator.Register(flyout);
        return flyout;
    }

    private void RemoveFilter(object? sender, RoutedEventArgs args)
    {
        if (DataContext is not WorkspaceBrowserViewModel model || sender is not Button { DataContext: IssueQueryChip chip, })
        {
            return;
        }

        model.RemoveIssueQueryChip(chip);
    }

    private void ApplySearch()
    {
        PopupCoordinator.CloseActive();
        QuerySuggestions.IsVisible = false;
        if (DataContext is not WorkspaceBrowserViewModel model)
        {
            return;
        }

        model.ApplyIssueSearchCommand.Execute(null);
        _appliedQuery = model.IssueQueryText;
    }

    private void ClearQuery(object? sender, RoutedEventArgs args)
    {
        if (DataContext is not WorkspaceBrowserViewModel model)
        {
            return;
        }

        _clearingQuery = true;
        _appliedQuery = "";
        try
        {
            PopupCoordinator.CloseActive();
            model.ClearIssueQuery();
            IssueSearchBox.SetCurrentValue(TextBox.TextProperty, "");
            IssueSearchBox.CaretIndex = 0;
            QuerySuggestions.ItemsSource = Array.Empty<IssueQuerySuggestion>();
            QuerySuggestions.IsVisible = false;
        }
        finally
        {
            _clearingQuery = false;
        }
    }
}