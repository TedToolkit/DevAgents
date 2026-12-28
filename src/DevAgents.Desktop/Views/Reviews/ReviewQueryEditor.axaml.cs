// -----------------------------------------------------------------------
// <copyright file="ReviewQueryEditor.axaml.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using Avalonia.Controls;
using Avalonia.Interactivity;

using DevAgents.Desktop.Services;

namespace DevAgents.Desktop.Views;

internal sealed partial class ReviewQueryEditor : UserControl
{
    private readonly StructuredQueryEditorController _controller;

    public ReviewQueryEditor()
    {
        InitializeComponent();
        PopupCoordinator.Register(ReviewStatusFilterButton.Flyout);
        _controller = new(
            this,
            ReviewSearchBox,
            QuerySuggestions,
            ReviewMoreFilters,
            "ReviewFilterOptionTemplate",
            new(
                ReviewQuery.Engine,
                model => model.ReviewSearch,
                (model, value) => model.ReviewSearch = value,
                model => model.ReviewQueryText,
                (model, value) => model.ReviewQueryText = value,
                model => model.ReviewQueryOptions,
                model => model.CommitCompletedReviewQuery(),
                model => model.ApplyReviewSearchCommand.Execute(null),
                model => model.ClearReviewQuery(),
                (model, chip) => model.RemoveReviewQueryChip(chip)));
    }

    private void QueryTextChanged(object? sender, TextChangedEventArgs args)
    {
        _controller.QueryTextChanged(sender, args);
    }

    private void QueryFocused(object? sender, RoutedEventArgs args)
    {
        _controller.QueryFocused(sender, args);
    }

    private void QueryLostFocus(object? sender, RoutedEventArgs args)
    {
        _controller.QueryLostFocus(sender, args);
    }

    private void ChooseSuggestion(object? sender, RoutedEventArgs args)
    {
        _controller.ChooseSuggestion(sender, args);
    }

    private void OpenFilter(object? sender, RoutedEventArgs args)
    {
        _controller.OpenFilter(sender, args);
    }

    private void OpenMoreFilter(object? sender, RoutedEventArgs args)
    {
        _controller.OpenMoreFilter(sender, args);
    }

    private void RemoveFilter(object? sender, RoutedEventArgs args)
    {
        _controller.RemoveFilter(sender, args);
    }

    private void ClearQuery(object? sender, RoutedEventArgs args)
    {
        _controller.ClearQuery(sender, args);
    }
}