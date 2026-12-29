// -----------------------------------------------------------------------
// <copyright file="SampleWorkspace.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using DevAgents.Application.Contracts.Dtos;
using DevAgents.Application.Contracts.Services;

namespace DevAgents.Samples;

internal sealed class SampleWorkspace : IWorkspaceService, ITaskService, IManagedIssueService
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), $"DevAgents-Sample-{Guid.NewGuid():N}");

    private readonly WorkspaceState _sample;

    private readonly WorkspaceCatalogPreview _catalog;

    private readonly Dictionary<RepositoryIdentity, SampleProject> _projects;

    private readonly HashSet<(Guid Project, int Task)> _running;

    private readonly System.Collections.Concurrent.ConcurrentDictionary<WorkspaceSettingsScope, WorkspaceScopeOverrides> _settings = [];

    public SampleWorkspace()
    {
        var connection = new ProviderConnection(Guid.NewGuid(), RepositoryPlatform.GitHub,
            new Uri("https://example.invalid/"), 1, "alex");
        var projects = SampleProject.CreateCatalog(connection, DateTimeOffset.UtcNow);
        _projects = projects.ToDictionary(item => item.Preview.Project.Registration.Identity);
        _running = projects.SelectMany(item => item.Tasks.Tasks.Where(row => row.IsRunning)
            .Select(row => (item.Preview.Project.Registration.ProjectStateId, row.Task.Id))).ToHashSet();
        _catalog = new([], projects.Select(item => item.Preview).ToArray());
        var observations = _catalog.Projects.Select(item => item.Project).ToArray();
        var manifest = new WorkspaceManifest(1, Guid.NewGuid(), observations.Select(item => item.Registration).ToArray(),
            [connection,]);
        _sample = new(_root, manifest, [new(connection, Connected: true, SessionOnly: true, Name: "Sample account"),],
            observations, []);
        State = _sample;
    }

    public event EventHandler? StateChanged;

    public WorkspaceState State { get; private set; }

    internal (string Summary, AgentRoleAssignment? Assignment) ChatContextFor(object scope)
    {
        WorkspaceSettingsScope settings;
        IEnumerable<SampleProject> projects = _projects.Values;
        if (scope is ChatContext context)
        {
            if (State.Manifest is null || !_projects.TryGetValue(context.Project, out var project)
                || context.WorkspaceId != project.Preview.Project.Registration.ProjectStateId)
            {
                throw new InvalidOperationException("The sample Project is unavailable.");
            }

            projects = [project,];
            var registration = project.Preview.Project.Registration;
            settings = new(State.Root, context.Project.Provider,
                RepositoryIdentity.ServerLabel(context.Project.Provider, context.Project.ApiBaseUri),
                registration.LastKnownFullName.Split('/')[0], registration.ProjectStateId, context.Project);
        }
        else
        {
            var aggregate = (AggregateChatScope)scope;
            settings = new(aggregate.WorkspacePath, aggregate.Provider, aggregate.Server, aggregate.GroupPath);
            if (!string.IsNullOrWhiteSpace(aggregate.GroupPath))
            {
                projects = projects.Where(item => item.Preview.Project.Registration.LastKnownFullName
                    .StartsWith(aggregate.GroupPath + "/", StringComparison.OrdinalIgnoreCase));
            }
        }

        var roles = _settings.GetValueOrDefault(settings)?.AgentAssignments
            ?? _settings.GetValueOrDefault(new(null))?.AgentAssignments;
        var assignment = roles?.FirstOrDefault(item => item.Role == AgentRole.Chat)
            ?? roles?.FirstOrDefault(item => item.Role == AgentRole.Default);
        return ("Sample data only.\n" + string.Join("\n\n", projects.Select(item => item.DescribeForChat())), assignment);
    }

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

    public bool IsTaskRunning(in Guid projectStateId, int taskId)
    {
        return _running.Contains((projectStateId, taskId));
    }

    public Task<TaskProjectView> ReadAsync(RepositoryIdentity project, CancellationToken cancellationToken)
    {
        return Task.FromResult(_projects[project].Tasks);
    }

    Task<IReadOnlyList<ManagedIssue>> IManagedIssueService.ReadAsync(RepositoryIdentity project, CancellationToken cancellationToken)
    {
        return Task.FromResult(_projects[project].Preview.ManagedIssues);
    }

    public Task<IReadOnlyList<ManagedReview>> ReadReviewsAsync(RepositoryIdentity project, CancellationToken cancellationToken)
    {
        return Task.FromResult(_projects[project].Preview.Reviews);
    }

    public Task<ManagedReview> ObserveReviewAsync(RepositoryIdentity project, long nativeId, int nativeNumber, Uri nativeUrl,
        string candidateRevision, CancellationToken cancellationToken)
    {
        return Task.FromResult(_projects[project].Preview.Reviews.Single(item => item.NativeId == nativeId));
    }

    public Task<ManagedIssue> AnalyzeAsync(RepositoryIdentity project, int issueId, string? guidance, CancellationToken cancellationToken)
    {
        throw new InvalidOperationException("Analysis is unavailable with sample data.");
    }

    public Task<ManagedIssue> SaveAnnotationAsync(RepositoryIdentity project, int issueId, int expectedRevision, string markdown,
        CancellationToken cancellationToken, IReadOnlyList<IssueAnnotationComment>? comments = null)
    {
        throw new InvalidOperationException("Sample Issues are read-only.");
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