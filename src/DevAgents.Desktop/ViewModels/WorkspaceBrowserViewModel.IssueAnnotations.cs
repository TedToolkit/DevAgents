// -----------------------------------------------------------------------
// <copyright file="WorkspaceBrowserViewModel.IssueAnnotations.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

using DevAgents.Application.Contracts.Dtos;

namespace DevAgents.Desktop.ViewModels;

internal sealed partial class WorkspaceBrowserViewModel
{
    private IssueAnnotation? _loadedAnnotation;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasUnsavedIssueAnnotation))]
    [NotifyPropertyChangedFor(nameof(CanSaveIssueAnnotation))]
    public partial string IssueAnnotationDraft { get; set; } = "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanSaveIssueAnnotation))]
    [NotifyPropertyChangedFor(nameof(CanEditIssueAnnotations))]
    public partial bool IssueAnnotationBusy { get; set; }

    [ObservableProperty]
    public partial string IssueAnnotationDiagnostic { get; set; } = "";

    [ObservableProperty]
    public partial IReadOnlyList<IssueAnnotationCommentViewModel> IssueAnnotationComments { get; set; } = [];

    public bool CanEditIssueAnnotations
    {
        get
        {
            return _managedIssueService is not null && DetailIssue is not null && !_switching && !IssueAnnotationBusy;
        }
    }

    public bool HasUnsavedIssueAnnotation
    {
        get
        {
            return IssueAnnotationDraft != (_loadedAnnotation?.Markdown ?? "")
                || !(_loadedAnnotation?.Comments ?? []).SequenceEqual(IssueAnnotationComments.Select(item => item.ToComment()));
        }
    }

    public bool CanSaveIssueAnnotation
    {
        get
        {
            return CanEditIssueAnnotations && HasUnsavedIssueAnnotation
                && IssueAnnotationComments.All(item => !string.IsNullOrWhiteSpace(item.Markdown));
        }
    }

    internal IssueAnnotationCommentViewModel? AddIssueAnnotationComment(string quote)
    {
        if (!CanEditIssueAnnotations || IssueDetailSource is not { } source || string.IsNullOrWhiteSpace(quote))
        {
            return null;
        }

        var item = new IssueAnnotationCommentViewModel(new(Guid.NewGuid(), source.Revision, quote.Trim(), ""));
        item.PropertyChanged += AnnotationCommentChanged;
        IssueAnnotationComments = [.. IssueAnnotationComments, item,];
        NotifyAnnotationChanged();
        return item;
    }

    [RelayCommand]
    private void RemoveIssueAnnotationComment(IssueAnnotationCommentViewModel? item)
    {
        if (!CanEditIssueAnnotations || item is null || !IssueAnnotationComments.Contains(item))
        {
            return;
        }

        item.PropertyChanged -= AnnotationCommentChanged;
        IssueAnnotationComments = IssueAnnotationComments.Where(comment => comment != item).ToArray();
        NotifyAnnotationChanged();
    }

    private void AnnotationCommentChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs args)
    {
        if (args.PropertyName != nameof(IssueAnnotationCommentViewModel.Markdown))
        {
            return;
        }

        NotifyAnnotationChanged();
    }

    private void NotifyAnnotationChanged()
    {
        OnPropertyChanged(nameof(HasUnsavedIssueAnnotation));
        OnPropertyChanged(nameof(CanSaveIssueAnnotation));
    }

    private void LoadIssueAnnotation(bool reset)
    {
        if (!reset && HasUnsavedIssueAnnotation)
        {
            RefreshAnnotationSourceRevisions();
            return;
        }

        foreach (var item in IssueAnnotationComments)
        {
            item.PropertyChanged -= AnnotationCommentChanged;
        }

        _loadedAnnotation = DetailIssue?.CurrentAnnotation;
        IssueAnnotationComments = (_loadedAnnotation?.Comments ?? []).Select(comment => new IssueAnnotationCommentViewModel(comment))
            .ToArray();
        foreach (var item in IssueAnnotationComments)
        {
            item.PropertyChanged += AnnotationCommentChanged;
        }

        IssueAnnotationDraft = _loadedAnnotation?.Markdown ?? "";
        RefreshAnnotationSourceRevisions();
        NotifyAnnotationChanged();
    }

    private void RefreshAnnotationSourceRevisions()
    {
        foreach (var item in IssueAnnotationComments)
        {
            item.IsEarlierRevision = item.SourceRevision != IssueDetailSource?.Revision;
            item.LocationDiagnostic = "";
        }
    }

    [RelayCommand]
    private async Task SaveIssueAnnotationAsync(CancellationToken cancellationToken)
    {
        if (!CanSaveIssueAnnotation || _managedIssueService is null || DetailIssue is not { } issue || SelectedProject is not { } project)
        {
            return;
        }

        var page = _activeProjectPage;
        var authority = page?.AuthorityVersion;
        var root = RootDirectory;
        IssueAnnotationBusy = true;
        IssueAnnotationDiagnostic = "";
        try
        {
            var comments = IssueAnnotationComments.Select(item => item.ToComment()).ToArray();
            var updated = await _managedIssueService.SaveAnnotationAsync(project.Registration.Identity, issue.Id,
                _loadedAnnotation?.Revision ?? 0, IssueAnnotationDraft, cancellationToken, comments).ConfigureAwait(true);
            if (page is not null && page.AuthorityVersion == authority)
            {
                page.ManagedIssues.MarkStale();
                page.Tasks.MarkStale();
            }

            if (!IsCurrentProjectPage(page, authority, root, project.Registration) || _detailNativeId != issue.Source.Issue.Id)
            {
                return;
            }

            ManagedIssues = ManagedIssues.Select(item => item.Id == updated.Id ? updated : item).ToArray();
            UpdateIssueDetail(true);
            await LoadTaskDataAsync().ConfigureAwait(true);
        }
        catch (Exception exception) when (exception is IOException or InvalidDataException or InvalidOperationException or ArgumentException
            or UnauthorizedAccessException or OperationCanceledException or System.Text.Json.JsonException)
        {
            if (IsCurrentProjectPage(page, authority, root, project.Registration) && _detailNativeId == issue.Source.Issue.Id)
            {
                IssueAnnotationDiagnostic = exception.Message;
            }
        }
        finally
        {
            IssueAnnotationBusy = false;
        }
    }
}