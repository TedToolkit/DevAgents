// -----------------------------------------------------------------------
// <copyright file="SampleWorkspace.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using DevAgents.Application.Connections;
using DevAgents.Application.Contracts.Dtos;
using DevAgents.Application.Issues;
using DevAgents.Application.Projects;
using DevAgents.Application.Tasks;
using DevAgents.Application.Workspaces;
using DevAgents.Infrastructure.Workspaces;

using Microsoft.Extensions.DependencyInjection;

namespace DevAgents.Samples;

internal sealed partial class SampleWorkspace : IProjectProvider, IGitCheckoutInspector, IHostCredentialStore, IDisposable
{
    private readonly ProviderConnection _account = new(Guid.NewGuid(), RepositoryPlatform.GitHub,
        ProviderEndpoints.GitHubApiBaseUri, 1, "alex");

    private readonly Guid _credentialId = Guid.NewGuid();

    private readonly IReadOnlyList<SampleProject> _projects;

    private readonly IReadOnlyList<GitCheckout> _checkouts;

    private readonly string _root;

    public SampleWorkspace(string directory)
    {
        _projects = SampleProject.Load(_account, directory);
        _checkouts = _projects.Select(item =>
        {
            var registration = item.Preview.Project.Registration;
            return new GitCheckout(registration.CheckoutPath, [new("origin", registration.LastKnownFullName),]);
        }).ToArray();
        Session = Directory.CreateTempSubdirectory("DevAgents-Debug-");
        _root = Path.Combine(Session.FullName, "Sample workspace");
    }

    public DirectoryInfo Session { get; }

    internal AgentActivityTarget? TrialTarget { get; private set; }

    public RepositoryPlatform Platform
    {
        get
        {
            return _account.Provider;
        }
    }

    public async Task OpenAsync(IServiceProvider services)
    {
        var token = CancellationToken.None;
        await Task.WhenAll(_checkouts.Select(item => DebugDesktopStorage.InitializeCheckoutAsync(
            Path.Combine(_root, item.RelativePath), token))).ConfigureAwait(false);
        var catalog = services.GetRequiredService<IConnectionCatalogStore>();
        var claim = await catalog.ClaimAsync(token).ConfigureAwait(false);
        await using (claim.ConfigureAwait(false))
        {
            var connection = new CatalogConnection(_account.Id, Platform, _account.ApiBaseUri, _account.AccountId,
                _account.LastKnownLogin, "Sample account", _credentialId);
            await claim.WriteAsync(claim.Catalog with { Connections = [connection,], }, token).ConfigureAwait(false);
        }

        var manifests = services.GetRequiredService<IWorkspaceManifestStore>();
        var document = await manifests.OpenAsync(_root, token).ConfigureAwait(false);
        var projects = _projects.Select(item => item.Preview.Project.Registration).ToArray();
        await manifests.WriteAsync(_root, document.Manifest with { Projects = projects, }, document.Revision, token)
            .ConfigureAwait(false);
        var workspace = services.GetRequiredService<WorkspaceService>();
        await workspace.OpenAsync(_root, token).ConfigureAwait(false);
        await workspace.LoadConnectionsAsync(token).ConfigureAwait(false);
        await Task.WhenAll(projects.Select(item => workspace.RefreshAsync(item.Identity, token))).ConfigureAwait(false);
        var repository = services.GetRequiredService<ITaskRepository>();
        var artifacts = services.GetRequiredService<ITaskDeliveryArtifactStore>();
        var worktrees = services.GetRequiredService<ITaskWorktreeManager>();
        var issues = services.GetRequiredService<IManagedIssueRepository>();

        // Capturing Task context takes an exclusive claim on the shared connection catalog.
        foreach (var item in _projects)
        {
            var registration = item.Preview.Project.Registration;
            if (item.Preview.Tasks.FirstOrDefault(task => task.DeliveryApprovalRequired == true) is { } trial)
            {
                TrialTarget = new(_root, registration.ProjectStateId, registration.Identity, registration.LastKnownFullName,
                    ProjectObjectKind.Task, trial.Id);
                DebugDesktopStorage.SetTrial(artifacts, Path.Combine(_root, registration.CheckoutPath), trial.Id);
            }

            await DebugTaskSeed.InitializeAsync(workspace, repository, issues, item.Preview, worktrees, artifacts, token)
                .ConfigureAwait(false);
        }
    }

    private SampleProject Project(long id)
    {
        return _projects.Single(item => item.Preview.Project.Registration.Identity.RepositoryId == id);
    }

    public Task<NativeAccount> VerifyAccountAsync(Uri apiBaseUri, string token, CancellationToken cancellationToken)
    {
        return Task.FromResult(new NativeAccount(_account.AccountId, _account.LastKnownLogin));
    }

    public Task<NativeRepository> FindRepositoryAsync(Uri apiBaseUri, string fullName, string token, CancellationToken cancellationToken)
    {
        var registration = _projects.Single(item => item.Preview.Project.Registration.LastKnownFullName == fullName)
            .Preview.Project.Registration;
        return GetRepositoryAsync(apiBaseUri, registration.Identity.RepositoryId, token, cancellationToken);
    }

    public Task<NativeRepository> GetRepositoryAsync(Uri apiBaseUri, long id, string token, CancellationToken cancellationToken)
    {
        var registration = Project(id).Preview.Project.Registration;
        return Task.FromResult(new NativeRepository(id, registration.LastKnownOwnerId, registration.LastKnownFullName, "main", true));
    }

    public async Task<string> GetTargetRevisionAsync(Uri apiBaseUri, long id, string branch, string token,
        CancellationToken cancellationToken)
    {
        var checkout = Path.Combine(_root, Project(id).Preview.Project.Registration.CheckoutPath);
        return await _git.ResolveLocalBranchRevisionAsync(checkout, branch, null, cancellationToken).ConfigureAwait(false)
            ?? throw new InvalidOperationException("The local sample branch is unavailable.");
    }

    public Task<IReadOnlyList<NativeIssue>> ListIssuesAsync(Uri apiBaseUri, long id, string token, CancellationToken cancellationToken)
    {
        return Task.FromResult<IReadOnlyList<NativeIssue>>(Project(id).Preview.Project.Issues.Issues.Select(item => item.Issue).ToArray());
    }

    public Task<IReadOnlyList<NativeIssueComment>> ListIssueCommentsAsync(Uri apiBaseUri, long id, int issueNumber, string token,
        in CancellationToken cancellationToken)
    {
        var issue = Project(id).Preview.ManagedIssues.Single(item => item.Observations[0].Issue.Number == issueNumber);
        return Task.FromResult(issue.Discussion!.Comments);
    }

    public Task<IssueChoices> ListChoicesAsync(Uri apiBaseUri, long id, string token, CancellationToken cancellationToken)
    {
        return Task.FromResult(Project(id).Preview.Project.Issues.Choices);
    }

    public Task<IReadOnlyList<NativePullRequest>> ListPullRequestsAsync(Uri apiBaseUri, long id, string token,
        in CancellationToken cancellationToken)
    {
        return Task.FromResult<IReadOnlyList<NativePullRequest>>([Project(id).Preview.Project.Reviews!.Reviews[0].PullRequest,]);
    }

    public Task<IAsyncDisposable> ClaimAsync(Guid id, CancellationToken cancellationToken)
    {
        return Task.FromResult<IAsyncDisposable>(new MemoryStream());
    }

    public Task<HostCredential?> ReadAsync(Guid id, CancellationToken cancellationToken)
    {
        return Task.FromResult(id == _credentialId ? new HostCredential(_credentialId.ToString("N"), true) : null);
    }

    public Task<HostCredential?> ReadLegacyGitHubAsync(Guid id, CancellationToken cancellationToken)
    {
        return Task.FromResult<HostCredential?>(null);
    }

    public Task<bool> SaveAsync(Guid id, string token, bool allowSessionOnly, CancellationToken cancellationToken)
    {
        throw ReadOnly();
    }

    public Task<bool> SaveAsync(Guid id, HostCredential credential, bool allowSessionOnly, CancellationToken cancellationToken)
    {
        throw ReadOnly();
    }

    public Task DeleteAsync(Guid id, CancellationToken cancellationToken)
    {
        throw ReadOnly();
    }

    private static InvalidOperationException ReadOnly()
    {
        return new("This sample data source is read-only.");
    }

    public void Dispose()
    {
        try
        {
            Session.Refresh();
            if (!Session.Exists || Session.LinkTarget is not null)
            {
                return;
            }

            // Git creates read-only objects on Windows. Never follow links out of a sample session.
            if (OperatingSystem.IsWindows())
            {
                var options = new EnumerationOptions() { RecurseSubdirectories = true, AttributesToSkip = FileAttributes.ReparsePoint, };
                foreach (var file in Session.EnumerateFiles("*", options))
                {
                    if (file.IsReadOnly)
                    {
                        file.IsReadOnly = false;
                    }
                }
            }

            Session.Delete(recursive: true);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            // A runtime can still hold files open during shutdown.
        }
    }
}