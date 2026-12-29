// -----------------------------------------------------------------------
// <copyright file="ReviewQueryEditor.axaml.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using DevAgents.Desktop.Services;

namespace DevAgents.Desktop.Views;

internal sealed partial class ReviewQueryEditor : StructuredQueryEditor
{
    public ReviewQueryEditor()
        : base(new(
            ReviewQuery.Engine,
            model => model.ReviewSearch,
            (model, value) => model.ReviewSearch = value,
            model => model.ReviewQueryText,
            (model, value) => model.ReviewQueryText = value,
            model => model.ReviewQueryOptions,
            model => model.CommitCompletedReviewQuery(),
            model => model.ApplyReviewSearchCommand.Execute(null),
            model => model.ClearReviewQuery(),
            (model, chip) => model.RemoveReviewQueryChip(chip)))
    {
        InitializeComponent();
        PopupCoordinator.Register(ReviewStatusFilterButton.Flyout);
        ConnectEditor(ReviewSearchBox, QuerySuggestions, ReviewMoreFilters);
    }
}