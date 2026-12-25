// -----------------------------------------------------------------------
// <copyright file="WorkspaceBrowserViewModel.IssueAnnotations.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Text.Json;

using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

using DevAgents.Application.Contracts.Dtos;

namespace DevAgents.Desktop.ViewModels;

internal sealed partial class WorkspaceBrowserViewModel
{
    private readonly Dictionary<(Guid Project, int Issue), AnnotationEditSession> _annotationSessions = [];

    private AnnotationEditSession? _annotationSession;

    private bool _loadingAnnotation;

    [ObservableProperty]
    public partial string IssueAnnotationDraft { get; set; } = "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasIssueAnnotations))]
    [NotifyPropertyChangedFor(nameof(ShowIssueAnnotations), nameof(IssueAnnotationCount), nameof(HasIssueAnnotationItems))]
    public partial bool HasGeneralIssueAnnotation { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasIssueAnnotations))]
    [NotifyPropertyChangedFor(nameof(ShowIssueAnnotations))]
    public partial string IssueAnnotationDiagnostic { get; set; } = "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasIssueAnnotations))]
    [NotifyPropertyChangedFor(nameof(ShowIssueAnnotations), nameof(IssueAnnotationCount), nameof(HasIssueAnnotationItems))]
    public partial IReadOnlyList<IssueAnnotationCommentViewModel> IssueAnnotationComments { get; set; } = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowIssueAnnotations))]
    public partial bool HideIssueAnnotations { get; set; }

    [ObservableProperty]
    public partial bool IsGeneralAnnotationSelected { get; set; }

    public int IssueAnnotationCount
    {
        get
        {
            return IssueAnnotationComments.Count + (HasGeneralIssueAnnotation ? 1 : 0);
        }
    }

    public bool HasIssueAnnotationItems
    {
        get
        {
            return IssueAnnotationCount > 0;
        }
    }

    public bool ShowIssueAnnotations
    {
        get
        {
            return HasIssueAnnotations && !HideIssueAnnotations;
        }
    }

    [RelayCommand]
    private void ToggleIssueAnnotations()
    {
        HideIssueAnnotations = !HideIssueAnnotations;
    }

    public bool HasIssueAnnotations
    {
        get
        {
            return HasGeneralIssueAnnotation || IssueAnnotationComments.Count > 0 || !string.IsNullOrEmpty(IssueAnnotationDiagnostic);
        }
    }

    public bool CanEditIssueAnnotations
    {
        get
        {
            return _managedIssueService is not null && DetailIssue is not null && !_switching;
        }
    }

    public bool HasUnsavedIssueAnnotation
    {
        get
        {
            return _annotationSession?.NeedsSave == true;
        }
    }

    partial void OnIssueAnnotationDraftChanged(string value)
    {
        ScheduleAnnotationSave();
    }

    internal IssueAnnotationCommentViewModel? AddIssueAnnotationComment(string quote, int? textOffset)
    {
        if (!CanEditIssueAnnotations || IssueDetailSource is not { } source || string.IsNullOrWhiteSpace(quote))
        {
            return null;
        }

        var item = new IssueAnnotationCommentViewModel(new(Guid.NewGuid(), source.Revision, quote.Trim(), "", textOffset));
        item.PropertyChanged += AnnotationCommentChanged;
        IssueAnnotationComments = [.. IssueAnnotationComments, item,];
        HideIssueAnnotations = false;
        ScheduleAnnotationSave();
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
        ScheduleAnnotationSave();
    }

    [RelayCommand]
    private void RemoveGeneralIssueAnnotation()
    {
        if (!CanEditIssueAnnotations)
        {
            return;
        }

        HasGeneralIssueAnnotation = false;
        IsGeneralAnnotationSelected = false;
        IssueAnnotationDraft = "";
    }

    private void AnnotationCommentChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs args)
    {
        if (args.PropertyName != nameof(IssueAnnotationCommentViewModel.Markdown))
        {
            return;
        }

        ScheduleAnnotationSave();
    }

    private void ScheduleAnnotationSave()
    {
        if (_loadingAnnotation || _annotationSession is not { } session)
        {
            return;
        }

        session.General = IssueAnnotationDraft;
        session.Comments = IssueAnnotationComments;
        session.Version++;
        OnPropertyChanged(nameof(HasUnsavedIssueAnnotation));
        StartAnnotationSave(session);
    }

    private void StartAnnotationSave(AnnotationEditSession session)
    {
        if (!session.NeedsSave || !session.SaveTask.IsCompleted)
        {
            return;
        }

        session.SaveTask = SaveAnnotationsAsync(session);
    }

    internal async Task<bool> FlushIssueAnnotationsAsync()
    {
        var sessions = _annotationSessions.Values.Where(session => SameWorkspacePath(session.Root, RootDirectory)).ToArray();
        foreach (var session in sessions)
        {
            StartAnnotationSave(session);
        }

        await Task.WhenAll(sessions.Select(session => session.SaveTask)).ConfigureAwait(true);
        return sessions.All(session => !session.NeedsSave);
    }

    private void LoadIssueAnnotation(bool reset)
    {
        var issue = DetailIssue;
        var project = SelectedProject?.Registration;
        if (!reset && _annotationSession is { } current && issue?.Id == current.IssueId && project == current.Project
            && (current.NeedsSave || current.Saved == issue.CurrentAnnotation))
        {
            RefreshAnnotationSourceRevisions();
            return;
        }

        foreach (var item in IssueAnnotationComments)
        {
            item.PropertyChanged -= AnnotationCommentChanged;
        }

        if (_annotationSession is { NeedsSave: false, } previous && previous.SaveTask.IsCompleted)
        {
            _ = _annotationSessions.Remove(previous.Key);
        }

        _annotationSession = null;
        _loadingAnnotation = true;
        try
        {
            if (reset)
            {
                HideIssueAnnotations = false;
                IsGeneralAnnotationSelected = false;
            }

            if (issue is not null && project is not null)
            {
                var key = (project.ProjectStateId, issue.Id);
                if (!_annotationSessions.TryGetValue(key, out var session))
                {
                    session = new(project, issue, RootDirectory, _activeProjectPage);
                    _annotationSessions[key] = session;
                }

                _annotationSession = session;
                IssueAnnotationComments = session.Comments;
                IssueAnnotationDraft = session.General;
                IssueAnnotationDiagnostic = session.Diagnostic;
                StartAnnotationSave(session);
            }
            else
            {
                IssueAnnotationComments = [];
                IssueAnnotationDraft = "";
                IssueAnnotationDiagnostic = "";
            }

            HasGeneralIssueAnnotation = !string.IsNullOrWhiteSpace(IssueAnnotationDraft);
            foreach (var item in IssueAnnotationComments)
            {
                item.PropertyChanged += AnnotationCommentChanged;
            }

            RefreshAnnotationSourceRevisions();
            OnPropertyChanged(nameof(HasUnsavedIssueAnnotation));
        }
        finally
        {
            _loadingAnnotation = false;
        }
    }

    private void RefreshAnnotationSourceRevisions()
    {
        foreach (var item in IssueAnnotationComments)
        {
            item.IsEarlierRevision = item.SourceRevision != IssueDetailSource?.Revision;
        }
    }

    private async Task SaveAnnotationsAsync(AnnotationEditSession session)
    {
        while (session.NeedsSave)
        {
            var version = session.Version;
            await Task.Delay(300).ConfigureAwait(true);
            if (version != session.Version)
            {
                continue;
            }

            if (!await PersistAnnotationsAsync(session).ConfigureAwait(true))
            {
                return;
            }

            if (IsCurrentProjectPage(session.Page, session.Authority, session.Root, session.Project))
            {
                await LoadTaskDataAsync().ConfigureAwait(true);
            }
        }

        if (_annotationSession == session)
        {
            return;
        }

        _ = _annotationSessions.Remove(session.Key);
    }

    private async Task<bool> PersistAnnotationsAsync(AnnotationEditSession session)
    {
        if (_managedIssueService is null)
        {
            return false;
        }

        try
        {
            var updated = await _managedIssueService.SaveAnnotationAsync(session.Project.Identity, session.IssueId,
                session.Saved?.Revision ?? 0, session.NormalizedGeneral, CancellationToken.None, session.CompletedComments)
                .ConfigureAwait(true);
            session.Saved = updated.CurrentAnnotation;
            session.Diagnostic = "";
            if (session.Page is { } page && page.AuthorityVersion == session.Authority)
            {
                page.ManagedIssues.MarkStale();
                page.Tasks.MarkStale();
            }

            if (IsCurrentProjectPage(session.Page, session.Authority, session.Root, session.Project))
            {
                ManagedIssues = ManagedIssues.Select(item => item.Id == updated.Id ? updated : item).ToArray();
                if (DetailIssue?.Id == updated.Id)
                {
                    DetailIssue = updated;
                }
            }

            return true;
        }
        catch (Exception exception) when (exception is IOException or InvalidDataException or InvalidOperationException or ArgumentException
            or UnauthorizedAccessException or OperationCanceledException or JsonException)
        {
            session.Diagnostic = exception.Message;
            return false;
        }
        finally
        {
            if (_annotationSession == session)
            {
                IssueAnnotationDiagnostic = session.Diagnostic;
                OnPropertyChanged(nameof(HasUnsavedIssueAnnotation));
            }
        }
    }

    private sealed class AnnotationEditSession(ProjectRegistration project, ManagedIssue issue, string? root, ProjectPageViewModel? page)
    {
        public (Guid Project, int Issue) Key
        {
            get
            {
                return (Project.ProjectStateId, IssueId);
            }
        }

        public ProjectRegistration Project { get; } = project;

        public int IssueId { get; } = issue.Id;

        public string? Root { get; } = root;

        public ProjectPageViewModel? Page { get; } = page;

        public long? Authority { get; } = page?.AuthorityVersion;

        public IssueAnnotation? Saved { get; set; } = issue.CurrentAnnotation;

        public string General { get; set; } = issue.CurrentAnnotation?.Markdown ?? "";

        public IReadOnlyList<IssueAnnotationCommentViewModel> Comments { get; set; } = (issue.CurrentAnnotation?.Comments ?? [])
            .Select(comment => new IssueAnnotationCommentViewModel(comment)).ToArray();

        public string Diagnostic { get; set; } = "";

        public int Version { get; set; }

        public Task SaveTask { get; set; } = Task.CompletedTask;

        public string NormalizedGeneral
        {
            get
            {
                return string.IsNullOrWhiteSpace(General) ? "" : General;
            }
        }

        public IReadOnlyList<IssueAnnotationComment> CompletedComments
        {
            get
            {
                return Comments.Where(item => !string.IsNullOrWhiteSpace(item.Markdown)).Select(item => item.ToComment()).ToArray();
            }
        }

        public bool NeedsSave
        {
            get
            {
                return NormalizedGeneral != (Saved?.Markdown ?? "") || !(Saved?.Comments ?? []).SequenceEqual(CompletedComments);
            }
        }
    }
}