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

    [ObservableProperty]
    public partial string SourceRevision { get; private set; }

    [ObservableProperty]
    public partial string Quote { get; private set; }

    [ObservableProperty]
    public partial int? TextOffset { get; private set; }

    [ObservableProperty]
    public partial string Markdown { get; set; }

    [ObservableProperty]
    public partial bool IsEarlierRevision { get; set; }

    [ObservableProperty]
    public partial string LocationDiagnostic { get; set; } = "";

    [ObservableProperty]
    public partial bool IsSelected { get; set; }

    internal void UpdateRange(string revision, string quote, int offset)
    {
        SourceRevision = revision;
        TextOffset = offset;
        Quote = quote;
        IsEarlierRevision = false;
    }

    public IssueAnnotationComment ToComment()
    {
        return new(Id, SourceRevision, Quote, Markdown, TextOffset);
    }
}