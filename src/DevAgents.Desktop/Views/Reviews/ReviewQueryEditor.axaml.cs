// -----------------------------------------------------------------------
// <copyright file="ReviewQueryEditor.axaml.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Templates;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;

using DevAgents.Desktop.Controls;
using DevAgents.Desktop.Services;
using DevAgents.Desktop.ViewModels;

namespace DevAgents.Desktop.Views;

internal sealed partial class ReviewQueryEditor : UserControl
{
    private string? _appliedQuery;

    private bool _clearingQuery;

    public ReviewQueryEditor()
    {
        InitializeComponent();
        PopupCoordinator.Register(ReviewMoreFilters.Flyout);
        PopupCoordinator.RegisterInline(ReviewSearchBox, QuerySuggestions);
        ReviewSearchBox.AddHandler(KeyDownEvent, QueryKeyDown, RoutingStrategies.Tunnel);
    }

    private void QueryTextChanged(object? sender, TextChangedEventArgs args)
    {
        if (_clearingQuery)
        {
            return;
        }

        if (DataContext is WorkspaceBrowserViewModel model && ReviewSearchBox.IsKeyboardFocusWithin
            && model.ReviewQueryText != (ReviewSearchBox.Text ?? ""))
        {
            model.ReviewQueryText = ReviewSearchBox.Text ?? "";
        }

        Dispatcher.UIThread.Post(() =>
        {
            if (!ReviewSearchBox.IsKeyboardFocusWithin || _appliedQuery == ReviewSearchBox.Text
                || DataContext is not WorkspaceBrowserViewModel activeModel || activeModel.ReviewQueryText != ReviewSearchBox.Text)
            {
                return;
            }

            activeModel.CommitCompletedReviewQuery();
            _appliedQuery = null;
            PopulateSuggestions();
        });
    }

    private void QueryFocused(object? sender, RoutedEventArgs args)
    {
        PopupCoordinator.CloseActive();
        if (_appliedQuery == ReviewSearchBox.Text)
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
            if (ReviewSearchBox.IsKeyboardFocusWithin || QuerySuggestions.IsKeyboardFocusWithin)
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

        var query = ReviewSearchBox.Text ?? "";
        if (string.IsNullOrWhiteSpace(query))
        {
            QuerySuggestions.ItemsSource = Array.Empty<IssueQuerySuggestion>();
            QuerySuggestions.IsVisible = false;
            return;
        }

        var suggestions = ReviewQuery.Suggest(query, ReviewSearchBox.CaretIndex, model.ReviewQueryOptions);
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

        model.ReviewQueryText = suggestion.Query;
        model.CommitCompletedReviewQuery();
        _appliedQuery = model.ReviewQueryText;
        ReviewSearchBox.Focus();
        ReviewSearchBox.CaretIndex = Math.Min(suggestion.Caret, model.ReviewQueryText.Length);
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

            OpenFilterFor(ReviewMoreFilters, qualifier, model);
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

        var options = model.ReviewQueryOptions
            .Where(option => option.Qualifier == qualifier || (option.Qualifier == "no" && option.Value == qualifier))
            .OrderBy(option => option switch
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
            ItemTemplate = (IDataTemplate)Resources["ReviewFilterOptionTemplate"]!,
            MaxHeight = 250,
        };
        list.Classes.Add("issueFilterOptions");
        var empty = new TextBlock() { Text = Localization.Issues.NoFilterValues, IsVisible = options.Length == 0, };
        empty.Classes.Add("muted");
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

            model.ReviewSearch = ReviewQuery.Toggle(model.ReviewSearch, option);
            flyout.Hide();
        };
        flyout.ShowAt(button);
        input.Focus();
    }

    private static void OpenTimeFilter(Button button, WorkspaceBrowserViewModel model)
    {
        var time = new IssueTimeFilterView();
        time.Initialize(model.ReviewSearch);
        var flyout = CreateFilterFlyout(time);
        time.Applied += (_, option) =>
        {
            model.ReviewSearch = ReviewQuery.Set(model.ReviewSearch, option);
            flyout.Hide();
        };
        flyout.ShowAt(button);
    }

    private static WorkspaceFlyout CreateFilterFlyout(Control content)
    {
        return new()
        {
            IsCompact = true,
            Placement = PlacementMode.BottomEdgeAlignedLeft,
            Content = new Border() { Child = content, },
        };
    }

    private void RemoveFilter(object? sender, RoutedEventArgs args)
    {
        if (DataContext is not WorkspaceBrowserViewModel model || sender is not Button { DataContext: IssueQueryChip chip, })
        {
            return;
        }

        model.RemoveReviewQueryChip(chip);
    }

    private void ApplySearch()
    {
        PopupCoordinator.CloseActive();
        QuerySuggestions.IsVisible = false;
        if (DataContext is not WorkspaceBrowserViewModel model)
        {
            return;
        }

        model.ApplyReviewSearchCommand.Execute(null);
        _appliedQuery = model.ReviewQueryText;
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
            model.ClearReviewQuery();
            ReviewSearchBox.SetCurrentValue(TextBox.TextProperty, "");
            ReviewSearchBox.CaretIndex = 0;
            QuerySuggestions.ItemsSource = Array.Empty<IssueQuerySuggestion>();
            QuerySuggestions.IsVisible = false;
        }
        finally
        {
            _clearingQuery = false;
        }
    }
}