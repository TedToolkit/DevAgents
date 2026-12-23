// -----------------------------------------------------------------------
// <copyright file="WorkspaceBrowserViewModel.IssueAnnotations.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace DevAgents.Desktop.ViewModels;

internal sealed partial class WorkspaceBrowserViewModel
{
    private int _loadedAnnotationRevision;

    private string _loadedAnnotationMarkdown = "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasUnsavedIssueAnnotation))]
    [NotifyPropertyChangedFor(nameof(CanSaveIssueAnnotation))]
    [NotifyPropertyChangedFor(nameof(CanPrepareDetailIssue))]
    public partial string IssueAnnotationDraft { get; set; } = "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanSaveIssueAnnotation))]
    [NotifyPropertyChangedFor(nameof(CanPrepareDetailIssue))]
    public partial bool IssueAnnotationBusy { get; set; }

    [ObservableProperty]
    public partial string IssueAnnotationDiagnostic { get; set; } = "";

    public bool HasUnsavedIssueAnnotation
    {
        get
        {
            return IssueAnnotationDraft != _loadedAnnotationMarkdown;
        }
    }

    public bool CanSaveIssueAnnotation
    {
        get
        {
            return _managedIssueService is not null && DetailIssue is not null && !_switching && !IssueAnnotationBusy
                && HasUnsavedIssueAnnotation;
        }
    }

    private void LoadIssueAnnotation(bool reset)
    {
        if (!reset && HasUnsavedIssueAnnotation)
        {
            return;
        }

        var annotation = DetailIssue?.CurrentAnnotation;
        _loadedAnnotationRevision = annotation?.Revision ?? 0;
        _loadedAnnotationMarkdown = annotation?.Markdown ?? "";
        IssueAnnotationDraft = _loadedAnnotationMarkdown;
        OnPropertyChanged(nameof(HasUnsavedIssueAnnotation));
        OnPropertyChanged(nameof(CanSaveIssueAnnotation));
        OnPropertyChanged(nameof(CanPrepareDetailIssue));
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
            var updated = await _managedIssueService.SaveAnnotationAsync(project.Registration.Identity, issue.Id, _loadedAnnotationRevision,
                IssueAnnotationDraft, cancellationToken).ConfigureAwait(true);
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