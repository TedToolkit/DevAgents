// -----------------------------------------------------------------------
// <copyright file="SampleWorkspace.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using DevAgents.Application.Contracts.Dtos;
using DevAgents.Application.Contracts.Services;

namespace DevAgents.Samples;

internal sealed class SampleWorkspace : IWorkspaceService, ITaskService
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), $"DevAgents-Sample-{Guid.NewGuid():N}");

    private readonly WorkspaceState _sample;

    private readonly WorkspaceCatalogPreview _catalog;

    private readonly TaskProjectView _tasks;

    private readonly System.Collections.Concurrent.ConcurrentDictionary<WorkspaceSettingsScope, WorkspaceScopeOverrides> _settings = [];

    public SampleWorkspace()
    {
        var identity = new RepositoryIdentity(RepositoryPlatform.GitHub, new Uri("https://example.invalid/"), 1);
        var registration = new ProjectRegistration(identity, Guid.NewGuid(), 1, "Sample/Notebook", "main",
            "Notebook", "origin", null, new(AssigneeMode.Any, null, [], null), 300)
        { ProjectStateId = Guid.NewGuid(), };
        var issue = new ObservedIssue(new(1, 1, "Keep the selected note visible", "Restore focus after saving a note.",
            new Uri("https://example.invalid/Sample/Notebook/issues/1"), "open", null, [], [], null,
            DateTimeOffset.UnixEpoch), "sample", true);
        var project = new ProjectObservation(registration, null,
            new(IssueSyncState.Fresh, [issue,], new([], [], []), null, null, null, null), null);
        _sample = new(_root, new(1, Guid.NewGuid(), [registration,]), [], [project,], []);
        State = _sample;
        var task = new PreparedTask(1, [new(1, "feature", issue.Issue.Title, issue.Issue.Body!, "Notebook editor",
            ["Editor",], [], [new("AC-1", "Preserve selection on save.", "Save with the keyboard."),],
            "main", "sample", [], [], "A keyboard-friendly editor", IsManual: true),]);
        _tasks = new([new(task, PreparedTaskStatus.Ready, null, IsSample: true),], [], [issue,], []);
        _catalog = new([], [new(project, [new(1, [issue,], []),], [task,], []),]);
    }

    public event EventHandler? StateChanged;

    public WorkspaceState State { get; private set; }

    public bool IsPreview
    {
        get
        {
            return true;
        }
    }

    public Task OpenAsync(string root, CancellationToken cancellationToken)
    {
        if (!string.Equals(root, _root, StringComparison.Ordinal))
        {
            throw new InvalidOperationException("Debug sessions only open the sample workspace.");
        }

        State = _sample;
        StateChanged?.Invoke(this, EventArgs.Empty);
        return Task.CompletedTask;
    }

    public Task<IReadOnlyList<RecentWorkspace>> ReadRecentWorkspacesAsync(CancellationToken cancellationToken)
    {
        return Task.FromResult<IReadOnlyList<RecentWorkspace>>([new("Sample workspace", _root, true),]);
    }

    public Task<WorkspaceCatalogPreview> ReadCatalogDirectoryAsync(string root, CancellationToken cancellationToken)
    {
        return Task.FromResult(_catalog);
    }

    public Task<WorkspaceCatalogPreview> ReadCatalogContentAsync(string root, WorkspaceCatalogPreview directory,
        CancellationToken cancellationToken)
    {
        return Task.FromResult(_catalog);
    }

    public Task<WorkspaceCatalogPreview> ReadCatalogPreviewAsync(string root, CancellationToken cancellationToken)
    {
        return Task.FromResult(_catalog);
    }

    public Task<WorkspaceCatalogPreview> SynchronizeCatalogAsync(string root, CancellationToken cancellationToken,
        IProgress<ProjectObservation>? progress = null, WorkspaceCatalogPreview? directory = null)
    {
        return Task.FromResult(_catalog);
    }

    public Task<WorkspaceScopeSettings> ReadScopeSettingsAsync(WorkspaceSettingsScope scope, CancellationToken cancellationToken)
    {
        var settings = _settings.GetOrAdd(scope, _ => new());
        return Task.FromResult(new WorkspaceScopeSettings(settings, settings, new()));
    }

    public Task UpdateScopeSettingsAsync(WorkspaceSettingsScope scope, WorkspaceScopeOverrides overrides,
        CancellationToken cancellationToken)
    {
        _settings[scope] = overrides;
        return Task.CompletedTask;
    }

    public Task RenameRecentWorkspaceAsync(string path, string name, CancellationToken cancellationToken)
    {
        throw new InvalidOperationException("This operation is unavailable with sample data.");
    }

    public Task ForgetRecentWorkspaceAsync(string path, CancellationToken cancellationToken)
    {
        throw new InvalidOperationException("This operation is unavailable with sample data.");
    }

    public Task DiscoverAsync(CancellationToken cancellationToken)
    {
        return Task.CompletedTask;
    }

    public string ResolveExecutionDirectory(string? relativePath)
    {
        throw new InvalidOperationException("This operation is unavailable with sample data.");
    }

    public Task CloseAsync(CancellationToken cancellationToken)
    {
        State = new(null, null, [], [], []);
        StateChanged?.Invoke(this, EventArgs.Empty);
        return Task.CompletedTask;
    }

    public Task LoadConnectionsAsync(CancellationToken cancellationToken)
    {
        return Task.CompletedTask;
    }

    public Task RenameConnectionAsync(Guid id, string displayName, CancellationToken cancellationToken)
    {
        throw new InvalidOperationException("This operation is unavailable with sample data.");
    }

    public Task RemoveConnectionAsync(Guid id, CancellationToken cancellationToken)
    {
        throw new InvalidOperationException("This operation is unavailable with sample data.");
    }

    public bool IsCompatibleConnection(GitRemote remote, ProviderConnection connection)
    {
        return false;
    }

    public Task ConnectAsync(string token, bool allowSessionOnly, Guid? reconnect, CancellationToken cancellationToken,
        WorkspaceRemoteSelection? selection = null,
        RepositoryPlatform provider = RepositoryPlatform.GitHub,
        string? serverAddress = null, string? displayName = null, bool deferSynchronization = false)
    {
        throw new InvalidOperationException("This operation is unavailable with sample data.");
    }

    public Task SignInWithGitHubAsync(IProgress<GitHubDeviceSignInChallenge> challenge, bool allowSessionOnly, Guid? reconnect,
        string? displayName, CancellationToken cancellationToken, bool deferSynchronization = false)
    {
        throw new InvalidOperationException("This operation is unavailable with sample data.");
    }

    public Task ConfigureRemoteAsync(string root, string relativePath, RepositoryPlatform provider, string address,
        CancellationToken cancellationToken)
    {
        throw new InvalidOperationException("This operation is unavailable with sample data.");
    }

    public Task<GitCheckout> InspectCheckoutAsync(string checkout, CancellationToken cancellationToken)
    {
        throw new InvalidOperationException("This operation is unavailable with sample data.");
    }

    public Task<RepositoryIdentity> RegisterAsync(string checkout, string remoteName, Guid connectionId, bool relink,
        CancellationToken cancellationToken, WorkspaceRemoteSelection? selection = null)
    {
        throw new InvalidOperationException("This operation is unavailable with sample data.");
    }

    public Task RemoveAsync(RepositoryIdentity identity, CancellationToken cancellationToken)
    {
        throw new InvalidOperationException("This operation is unavailable with sample data.");
    }

    public Task UpdateSettingsAsync(ProjectRegistration registration, CancellationToken cancellationToken)
    {
        throw new InvalidOperationException("This operation is unavailable with sample data.");
    }

    public Task<ProjectSetupObservation> SaveProjectSetupAsync(RepositoryIdentity identity, ProjectSetupConfiguration configuration,
        CancellationToken cancellationToken, string? branch = null)
    {
        throw new InvalidOperationException("This operation is unavailable with sample data.");
    }

    public Task<ProjectSetupObservation> InspectProjectSetupBranchAsync(RepositoryIdentity identity, string branch,
        CancellationToken cancellationToken)
    {
        throw new InvalidOperationException("This operation is unavailable with sample data.");
    }

    public Task RefreshAsync(RepositoryIdentity identity, CancellationToken cancellationToken)
    {
        return Task.CompletedTask;
    }

    public Task RefreshIfDueAsync(RepositoryIdentity identity, CancellationToken cancellationToken)
    {
        return Task.CompletedTask;
    }

    public Task MonitorAsync(CancellationToken cancellationToken)
    {
        return Task.Delay(Timeout.Infinite, cancellationToken);
    }

    public Task<TaskProjectView> ReadAsync(RepositoryIdentity project, CancellationToken cancellationToken)
    {
        return Task.FromResult(_tasks);
    }

    public Task<TaskPreparation> PrepareAsync(RepositoryIdentity project, IReadOnlyList<TaskIssueSelection> selection,
        bool queue, CancellationToken cancellationToken)
    {
        throw new InvalidOperationException("This operation is unavailable with sample data.");
    }

    public Task<TaskPreparation> PrepareInWorkspaceAsync(string root, Guid projectStateId, RepositoryIdentity project,
        IReadOnlyList<TaskIssueSelection> selection, bool queue, CancellationToken cancellationToken)
    {
        throw new InvalidOperationException("This operation is unavailable with sample data.");
    }

    public Task QueueAsync(RepositoryIdentity project, int id, CancellationToken cancellationToken)
    {
        throw new InvalidOperationException("This operation is unavailable with sample data.");
    }

    public Task ControlAsync(RepositoryIdentity project, int id, TaskControlAction action, CancellationToken cancellationToken)
    {
        throw new InvalidOperationException("This operation is unavailable with sample data.");
    }

    public Task ControlInWorkspaceAsync(string root, Guid projectStateId, RepositoryIdentity project, int id,
        TaskControlAction action, CancellationToken cancellationToken)
    {
        throw new InvalidOperationException("This operation is unavailable with sample data.");
    }
}