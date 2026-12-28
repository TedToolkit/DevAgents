// -----------------------------------------------------------------------
// <copyright file="StructuredQueryEditorController.cs" company="TedToolkit">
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

internal sealed class StructuredQueryEditorController
{
    private readonly UserControl _owner;

    private readonly TextBox _searchBox;

    private readonly ListBox _suggestions;

    private readonly Button _moreFilters;

    private readonly string _optionTemplateKey;

    private readonly StructuredQueryEditorAdapter _adapter;

    private string? _appliedQuery;

    private bool _clearingQuery;

    public StructuredQueryEditorController(
        UserControl owner,
        TextBox searchBox,
        ListBox suggestions,
        Button moreFilters,
        string optionTemplateKey,
        StructuredQueryEditorAdapter adapter)
    {
        _owner = owner;
        _searchBox = searchBox;
        _suggestions = suggestions;
        _moreFilters = moreFilters;
        _optionTemplateKey = optionTemplateKey;
        _adapter = adapter;

        PopupCoordinator.Register(moreFilters.Flyout);
        PopupCoordinator.RegisterInline(searchBox, suggestions);
        searchBox.AddHandler(InputElement.KeyDownEvent, QueryKeyDown, RoutingStrategies.Tunnel);
    }

    private WorkspaceBrowserViewModel? Model
    {
        get
        {
            return _owner.DataContext as WorkspaceBrowserViewModel;
        }
    }

    public void QueryTextChanged(object? sender, TextChangedEventArgs args)
    {
        if (_clearingQuery)
        {
            return;
        }

        if (Model is { } model && _searchBox.IsKeyboardFocusWithin
            && _adapter.GetQueryText(model) != (_searchBox.Text ?? ""))
        {
            _adapter.SetQueryText(model, _searchBox.Text ?? "");
        }

        Dispatcher.UIThread.Post(() =>
        {
            if (!_searchBox.IsKeyboardFocusWithin || _appliedQuery == _searchBox.Text
                || Model is not { } activeModel || _adapter.GetQueryText(activeModel) != _searchBox.Text)
            {
                return;
            }

            _adapter.Commit(activeModel);
            _appliedQuery = null;
            PopulateSuggestions();
        });
    }

    public void QueryFocused(object? sender, RoutedEventArgs args)
    {
        PopupCoordinator.CloseActive();
        if (_appliedQuery == _searchBox.Text)
        {
            return;
        }

        _appliedQuery = null;
        PopulateSuggestions();
    }

    public void QueryLostFocus(object? sender, RoutedEventArgs args)
    {
        Dispatcher.UIThread.Post(() =>
        {
            if (_searchBox.IsKeyboardFocusWithin || _suggestions.IsKeyboardFocusWithin)
            {
                return;
            }

            _suggestions.IsVisible = false;
        }, DispatcherPriority.Background);
    }

    public void ChooseSuggestion(object? sender, RoutedEventArgs args)
    {
        if (sender is not Button { DataContext: IssueQuerySuggestion suggestion, })
        {
            return;
        }

        ApplySuggestion(suggestion);
    }

    public void OpenFilter(object? sender, RoutedEventArgs args)
    {
        if (Model is not { } model || sender is not Button { Tag: string qualifier, } button)
        {
            return;
        }

        OpenFilterFor(button, qualifier, model);
    }

    public void OpenMoreFilter(object? sender, RoutedEventArgs args)
    {
        if (Model is not { } model || sender is not MenuItem { Tag: string qualifier, })
        {
            return;
        }

        Dispatcher.UIThread.Post(() =>
        {
            if (!ReferenceEquals(_owner.DataContext, model))
            {
                return;
            }

            OpenFilterFor(_moreFilters, qualifier, model);
        }, DispatcherPriority.Background);
    }

    public void RemoveFilter(object? sender, RoutedEventArgs args)
    {
        if (Model is not { } model || sender is not Button { DataContext: IssueQueryChip chip, })
        {
            return;
        }

        _adapter.RemoveChip(model, chip);
    }

    public void ClearQuery(object? sender, RoutedEventArgs args)
    {
        if (Model is not { } model)
        {
            return;
        }

        _clearingQuery = true;
        _appliedQuery = "";
        try
        {
            PopupCoordinator.CloseActive();
            _adapter.Clear(model);
            _searchBox.SetCurrentValue(TextBox.TextProperty, "");
            _searchBox.CaretIndex = 0;
            _suggestions.ItemsSource = Array.Empty<IssueQuerySuggestion>();
            _suggestions.IsVisible = false;
        }
        finally
        {
            _clearingQuery = false;
        }
    }

    private void PopulateSuggestions()
    {
        if (Model is not { } model)
        {
            return;
        }

        var query = _searchBox.Text ?? "";
        if (string.IsNullOrWhiteSpace(query))
        {
            _suggestions.ItemsSource = Array.Empty<IssueQuerySuggestion>();
            _suggestions.IsVisible = false;
            return;
        }

        var suggestions = _adapter.Engine.Suggest(query, _searchBox.CaretIndex, _adapter.GetOptions(model));
        _suggestions.ItemsSource = suggestions;
        _suggestions.SelectedIndex = -1;
        _suggestions.IsVisible = suggestions.Count > 0;
    }

    private void QueryKeyDown(object? sender, KeyEventArgs args)
    {
        if (args.Key == Key.Enter && (!_suggestions.IsVisible || _suggestions.SelectedItem is not IssueQuerySuggestion))
        {
            ApplySearch();
            args.Handled = true;
            return;
        }

        if (!_suggestions.IsVisible)
        {
            return;
        }

        switch (args.Key)
        {
            case Key.Down:
                _suggestions.SelectedIndex = Math.Min(_suggestions.ItemCount - 1, _suggestions.SelectedIndex + 1);
                _suggestions.ScrollIntoView(_suggestions.SelectedIndex);
                break;

            case Key.Up:
                _suggestions.SelectedIndex = Math.Max(0, _suggestions.SelectedIndex - 1);
                _suggestions.ScrollIntoView(_suggestions.SelectedIndex);
                break;

            case Key.Enter:
            case Key.Tab:
                if (_suggestions.SelectedItem is not IssueQuerySuggestion selected)
                {
                    return;
                }

                ApplySuggestion(selected);
                break;

            case Key.Escape:
                _suggestions.IsVisible = false;
                break;

            default:
                return;
        }

        args.Handled = true;
    }

    private void ApplySuggestion(IssueQuerySuggestion suggestion)
    {
        if (Model is not { } model)
        {
            return;
        }

        _adapter.SetQueryText(model, suggestion.Query);
        _adapter.Commit(model);
        _appliedQuery = _adapter.GetQueryText(model);
        _searchBox.Focus();
        _searchBox.CaretIndex = Math.Min(suggestion.Caret, _adapter.GetQueryText(model).Length);
        if (suggestion.Option.Value.Length == 0)
        {
            PopulateSuggestions();
            return;
        }

        _suggestions.IsVisible = false;
    }

    private void OpenFilterFor(Button button, string qualifier, WorkspaceBrowserViewModel model)
    {
        _suggestions.IsVisible = false;
        if (qualifier == "time")
        {
            OpenTimeFilter(button, model);
            return;
        }

        var rawOptions = _adapter.GetOptions(model).Where(option => _adapter.OptionFilter is not null
            ? _adapter.OptionFilter(option, qualifier)
            : option.Qualifier == qualifier || (option.Qualifier == "no" && option.Value == qualifier));
        var ordered = _adapter.OptionGroupSortKey is { } groupSortKey
            ? rawOptions.OrderBy(groupSortKey, StringComparer.OrdinalIgnoreCase)
            : rawOptions.OrderBy(_ => 0);
        var options = ordered.ThenBy(option => option switch
            {
                { IsAny: true, } => 0,
                { Qualifier: "no", } => 1,
                _ => 2,
            })
            .ThenBy(option => option.DisplayValue, StringComparer.OrdinalIgnoreCase)
            .ToArray();

        var input = new TextBox() { PlaceholderText = Localization.Issues.FilterSearch, };
        var list = new ListBox()
        {
            ItemsSource = options,
            ItemTemplate = (IDataTemplate)_owner.Resources[_optionTemplateKey]!,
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

            _adapter.SetQuery(model, _adapter.Engine.Toggle(_adapter.GetQuery(model), option));
            flyout.Hide();
        };
        flyout.ShowAt(button);
        input.Focus();
    }

    private void OpenTimeFilter(Button button, WorkspaceBrowserViewModel model)
    {
        var time = new IssueTimeFilterView();
        time.Initialize(_adapter.GetQuery(model));
        var flyout = CreateFilterFlyout(time);
        time.Applied += (_, option) =>
        {
            _adapter.SetQuery(model, _adapter.Engine.Set(_adapter.GetQuery(model), option));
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

    private void ApplySearch()
    {
        PopupCoordinator.CloseActive();
        _suggestions.IsVisible = false;
        if (Model is not { } model)
        {
            return;
        }

        _adapter.Apply(model);
        _appliedQuery = _adapter.GetQueryText(model);
    }
}