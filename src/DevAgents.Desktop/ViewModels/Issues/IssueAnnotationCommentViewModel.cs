// -----------------------------------------------------------------------
// <copyright file="IssueAnnotationCommentViewModel.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using CommunityToolkit.Mvvm.ComponentModel;

using DevAgents.Application.Contracts.Dtos;

namespace DevAgents.Desktop.ViewModels;

internal sealed partial class IssueAnnotationCommentViewModel : ObservableObject
{
    public IssueAnnotationCommentViewModel(IssueAnnotationComment comment)
    {
        Id = comment.Id;
        SourceRevision = comment.SourceRevision;
        Quote = comment.Quote;
        Markdown = comment.Markdown;
        TextOffset = comment.TextOffset;
    }

    [ObservableProperty]
    public partial int Number { get; set; }

    public Guid Id { get; }

    public string SourceRevision { get; }

    public string Quote { get; }

    public int? TextOffset { get; }

    [ObservableProperty]
    public partial string Markdown { get; set; }

    [ObservableProperty]
    public partial bool IsEarlierRevision { get; set; }

    [ObservableProperty]
    public partial string LocationDiagnostic { get; set; } = "";

    [ObservableProperty]
    public partial bool IsSelected { get; set; }

    public IssueAnnotationComment ToComment()
    {
        return new(Id, SourceRevision, Quote, Markdown, TextOffset);
    }
}