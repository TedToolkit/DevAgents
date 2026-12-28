// -----------------------------------------------------------------------
// <copyright file="IssueAnnotationsViewModel.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.ComponentModel;
using System.Text.Json;

using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

using DevAgents.Application.Contracts.Dtos;
using DevAgents.Application.Contracts.Services;

namespace DevAgents.Desktop.ViewModels;

internal sealed partial class IssueAnnotationsViewModel : ObservableObject, IDisposable
{
    private readonly IManagedIssueService? _managedIssueService;

    private readonly Func<ManagedIssue?> _getDetailIssue;

    private readonly Func<ObservedIssue?> _getIssueDetailSource;

    private readonly Func<ProjectObservation?> _getSelectedProject;

    private readonly Func<ProjectPageViewModel?> _getActiveProjectPage;

    private readonly Func<string?> _getRootDirectory;

    private readonly Func<bool> _getIsSwitching;

    private readonly Func<string?, string?, bool> _sameWorkspacePath;

    private readonly Func<ProjectPageViewModel?, long?, string?, ProjectRegistration, bool> _isCurrentProjectPage;

    private readonly Action<ManagedIssue> _onAnnotationPersisted;

    private readonly Func<Task> _reloadTaskDataAsync;

    private readonly Dictionary<(Guid Project, int Issue), AnnotationEditSession> _annotationSessions = [];

    private AnnotationEditSession? _annotationSession;

    private bool _loadingAnnotation;

    public IssueAnnotationsViewModel(
        IManagedIssueService? managedIssueService,
        Func<ManagedIssue?> getDetailIssue,
        Func<ObservedIssue?> getIssueDetailSource,
        Func<ProjectObservation?> getSelectedProject,
        Func<ProjectPageViewModel?> getActiveProjectPage,
        Func<string?> getRootDirectory,
        Func<bool> getIsSwitching,
        Func<string?, string?, bool> sameWorkspacePath,
        Func<ProjectPageViewModel?, long?, string?, ProjectRegistration, bool> isCurrentProjectPage,
        Action<ManagedIssue> onAnnotationPersisted,
        Func<Task> reloadTaskDataAsync)
    {
        _managedIssueService = managedIssueService;
        _getDetailIssue = getDetailIssue;
        _getIssueDetailSource = getIssueDetailSource;
        _getSelectedProject = getSelectedProject;
        _getActiveProjectPage = getActiveProjectPage;
        _getRootDirectory = getRootDirectory;
        _getIsSwitching = getIsSwitching;
        _sameWorkspacePath = sameWorkspacePath;
        _isCurrentProjectPage = isCurrentProjectPage;
        _onAnnotationPersisted = onAnnotationPersisted;
        _reloadTaskDataAsync = reloadTaskDataAsync;
    }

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
            return _managedIssueService is not null && _getDetailIssue() is not null && !_getIsSwitching();
        }
    }

    public bool HasUnsavedIssueAnnotation
    {
        get
        {
            return _annotationSession?.NeedsSave == true;
        }
    }

    public void Dispose()
    {
        foreach (var item in IssueAnnotationComments)
        {
            item.PropertyChanged -= AnnotationCommentChanged;
        }
    }

    internal IssueAnnotationCommentViewModel? AddComment(string quote, int? textOffset)
    {
        if (!CanEditIssueAnnotations || _getIssueDetailSource() is not { } source || string.IsNullOrWhiteSpace(quote))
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

    internal void ResizeComment(IssueAnnotationCommentViewModel item, string quote, int offset)
    {
        if (!CanEditIssueAnnotations || !item.IsSelected || !IssueAnnotationComments.Contains(item)
            || _getIssueDetailSource() is not { } source || string.IsNullOrWhiteSpace(quote) || offset < 0)
        {
            return;
        }

        item.UpdateRange(source.Revision, quote, offset);
        ScheduleAnnotationSave();
    }

    internal async Task<bool> FlushAsync()
    {
        var root = _getRootDirectory();
        var sessions = _annotationSessions.Values.Where(session => _sameWorkspacePath(session.Root, root)).ToArray();
        foreach (var session in sessions)
        {
            StartAnnotationSave(session);
        }

        await Task.WhenAll(sessions.Select(session => session.SaveTask)).ConfigureAwait(true);
        return sessions.All(session => !session.NeedsSave);
    }

    internal void Load(bool reset)
    {
        var issue = _getDetailIssue();
        var project = _getSelectedProject()?.Registration;
        if (!reset && _annotationSession is { } current && issue?.Id == current.IssueId && project == current.Project
            && (current.NeedsSave || current.Saved == issue.CurrentAnnotation))
        {
            RefreshSourceRevisions();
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
                    session = new(project, issue, _getRootDirectory(), _getActiveProjectPage());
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

            RefreshSourceRevisions();
            OnPropertyChanged(nameof(HasUnsavedIssueAnnotation));
        }
        finally
        {
            _loadingAnnotation = false;
        }
    }

    internal void RefreshSourceRevisions()
    {
        var revision = _getIssueDetailSource()?.Revision;
        foreach (var item in IssueAnnotationComments)
        {
            item.IsEarlierRevision = item.SourceRevision != revision;
        }
    }

    [RelayCommand]
    private void ToggleIssueAnnotations()
    {
        HideIssueAnnotations = !HideIssueAnnotations;
    }

    [RelayCommand]
    private void RemoveIssueAnnotationComment(IssueAnnotationCommentViewModel? item)
    {
        if (!CanEditIssueAnnotations || item is not { IsSelected: true, } || !IssueAnnotationComments.Contains(item))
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
        if (!CanEditIssueAnnotations || !IsGeneralAnnotationSelected)
        {
            return;
        }

        HasGeneralIssueAnnotation = false;
        IsGeneralAnnotationSelected = false;
        IssueAnnotationDraft = "";
    }

    partial void OnIssueAnnotationCommentsChanged(IReadOnlyList<IssueAnnotationCommentViewModel> value)
    {
        for (var index = 0; index < value.Count; index++)
        {
            value[index].Number = index + 1;
        }
    }

    partial void OnIssueAnnotationDraftChanged(string value)
    {
        ScheduleAnnotationSave();
    }

    private void AnnotationCommentChanged(object? sender, PropertyChangedEventArgs args)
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

            if (_isCurrentProjectPage(session.Page, session.Authority, session.Root, session.Project))
            {
                await _reloadTaskDataAsync().ConfigureAwait(true);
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

            if (_isCurrentProjectPage(session.Page, session.Authority, session.Root, session.Project))
            {
                _onAnnotationPersisted(updated);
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