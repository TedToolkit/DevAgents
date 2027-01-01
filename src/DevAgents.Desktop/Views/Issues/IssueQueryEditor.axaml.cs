// -----------------------------------------------------------------------
// <copyright file="IssueQueryEditor.axaml.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using DevAgents.Desktop.Services;

namespace DevAgents.Desktop.Views;

internal sealed partial class IssueQueryEditor : StructuredQueryEditor
{
    public IssueQueryEditor()
        : base(new(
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
            option => StructuredQueryEngine.GetFieldName(option.Qualifier == "no" ? option.Value : option.Qualifier)))
    {
        InitializeComponent();
        ConnectEditor(IssueSearchBox, QuerySuggestions, IssueMoreFilters);
    }
}