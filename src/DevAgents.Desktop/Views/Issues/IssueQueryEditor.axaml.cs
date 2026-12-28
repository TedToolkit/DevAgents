// -----------------------------------------------------------------------
// <copyright file="IssueQueryEditor.axaml.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using Avalonia.Controls;
using Avalonia.Interactivity;

using DevAgents.Desktop.Services;

namespace DevAgents.Desktop.Views;

internal sealed partial class IssueQueryEditor : UserControl
{
    private readonly StructuredQueryEditorController _controller;

    public IssueQueryEditor()
    {
        InitializeComponent();
        _controller = new(
            this,
            IssueSearchBox,
            QuerySuggestions,
            IssueMoreFilters,
            "FilterOptionTemplate",
            new(
                IssueQuery.Engine,
                model => model.Search,
                (model, value) => model.Search = value,
                model => model.IssueQueryText,
                (model, value) => model.IssueQueryText = value,
                model => model.IssueQueryOptions,
                model => model.CommitCompletedIssueQuery(),
                model => model.ApplyIssueSearchCommand.Execute(null),
                model => model.ClearIssueQuery(),
                (model, chip) => model.RemoveIssueQueryChip(chip),
                (option, qualifier) => qualifier switch
                {
                    "field" => IssueQuery.Engine.IsFieldQualifier(option.Qualifier)
                        || (option.Qualifier == "no" && IssueQuery.Engine.IsFieldQualifier(option.Value)),
                    _ => option.Qualifier == qualifier || (option.Qualifier == "no" && option.Value == qualifier),
                },
                option => StructuredQueryEngine.GetFieldName(option.Qualifier == "no" ? option.Value : option.Qualifier)));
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