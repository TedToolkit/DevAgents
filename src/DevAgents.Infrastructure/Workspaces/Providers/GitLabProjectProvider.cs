// -----------------------------------------------------------------------
// <copyright file="GitLabProjectProvider.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Collections.Concurrent;
using System.Globalization;
using System.Runtime.ExceptionServices;

using DevAgents.Application.Authorization;
using DevAgents.Application.Chat;
using DevAgents.Application.Contracts.Dtos;
using DevAgents.Application.Contracts.Options;
using DevAgents.Application.Projects;

using Microsoft.Extensions.Options;

using NGitLab;
using NGitLab.Models;

using TedToolkit.DependencyInjection;

namespace DevAgents.Infrastructure.Workspaces;

[Singleton<IProjectProvider>(Mode = ServiceRegistrationMode.TryAddEnumerable)]
[Singleton<IPlatformIssuePublisher>(Mode = ServiceRegistrationMode.TryAddEnumerable)]
public sealed class GitLabProjectProvider(IOptions<ProviderClientOptions>? providerOptions = null)
    : IProjectProvider, IPlatformIssuePublisher
{
    private readonly ProviderClientOptions _providerOptions = providerOptions?.Value ?? new();

    private readonly ConcurrentDictionary<(string Server, string Token, long TimeoutTicks), GitLabClient> _clients = [];

    public RepositoryPlatform Platform
    {
        get
        {
            return RepositoryPlatform.GitLab;
        }
    }

    public async Task<NativeIssue> PublishAsync(OwnerApprovalReceipt receipt, string title, string body, string token,
        CancellationToken cancellationToken, IReadOnlyList<string>? labels = null, NativeMilestone? milestone = null)
    {
        ArgumentNullException.ThrowIfNull(receipt);
        var project = receipt.Scope.Project;
        if (project.Provider != RepositoryPlatform.GitLab || project.RepositoryId <= 0
            || receipt.Effect != AgentEffect.WriteRemoteIssueOrComment
            || receipt.PayloadDigest != IssuePublication.PayloadDigest(title, body, labels, milestone?.Title))
        {
            throw new IssuePublicationRejectedException("Issue publication requires approval of this exact destination and payload.");
        }

        ArgumentException.ThrowIfNullOrWhiteSpace(token);
        cancellationToken.ThrowIfCancellationRequested();
        var client = CreateClient(project.ApiBaseUri, token, _providerOptions.GitLabApiTimeout);
        var server = ResolveServerUrl(project.ApiBaseUri);
        try
        {
            var request = new IssueCreate() { ProjectId = project.RepositoryId, Title = title, Description = body, };
            if (labels is { Count: > 0, })
            {
                var joined = string.Join(',', labels.Where(item => !string.IsNullOrWhiteSpace(item)).Select(item => item.Trim()));
                if (!string.IsNullOrEmpty(joined))
                {
                    request.Labels = joined;
                }
            }

            if (milestone is { Id: > 0, })
            {
                request.MileStoneId = milestone.Id;
            }

            var issue = await client.Issues.CreateAsync(request, cancellationToken).ConfigureAwait(false);
            return Map(issue, new Dictionary<string, Label>(StringComparer.Ordinal));
        }
        catch (GitLabException exception) when ((int)exception.StatusCode is 400 or 401 or 403 or 404 or 422 or 429)
        {
            throw new IssuePublicationRejectedException("The provider rejected Issue publication. Review access and retry.");
        }
        catch (Exception exception) when (exception is GitLabException or HttpRequestException or OperationCanceledException)
        {
            throw TranslateReadException(exception, "publish Issue", server, null,
                _providerOptions.RateLimitFallbackDelay, cancellationToken);
        }
    }

    public Task<IReadOnlyList<string>> ListProjectGroupsAsync(Uri apiBaseUri, string token, CancellationToken cancellationToken)
    {
        return ReadAsync<IReadOnlyList<string>>(apiBaseUri, token, "list groups", async client =>
        {
            var query = new GroupQuery() { MinAccessLevel = AccessLevel.Developer, };
            var paths = new List<string>();
            await foreach (var group in client.Groups.GetAsync(query).WithCancellation(cancellationToken).ConfigureAwait(false))
            {
                paths.Add(group.FullPath);
            }

            return paths;
        }, cancellationToken);
    }

    public Task<NativeAccount> VerifyAccountAsync(Uri apiBaseUri, string token, CancellationToken cancellationToken)
    {
        return ReadAsync(apiBaseUri, token, "read the signed-in account", async client =>
        {
            var user = await client.Users.GetCurrentUserAsync(cancellationToken).ConfigureAwait(false);
            return new NativeAccount(user.Id, user.Username)
            {
                DisplayName = user.Name,
                AvatarUrl = Uri.TryCreate(user.AvatarURL, UriKind.RelativeOrAbsolute, out var avatar) ? avatar : null,
            };
        }, cancellationToken);
    }

    public Task<byte[]?> ReadAccountAvatarAsync(Uri apiBaseUri, NativeAccount account, string token, in CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(apiBaseUri);
        ArgumentNullException.ThrowIfNull(account);
        return ProjectAvatarReader.ReadGitLabAccountAsync(apiBaseUri, account.AvatarUrl, token, cancellationToken);
    }

    public Task EnsureDefaultBranchAsync(Uri apiBaseUri, long id, string branch, string token, CancellationToken cancellationToken)
    {
        return ReadAsync(apiBaseUri, token, "set the default branch", async client =>
        {
            var current = await client.Projects.GetByIdAsync(id, new SingleProjectQuery(), cancellationToken).ConfigureAwait(false);
            if (current.DefaultBranch == branch)
            {
                return current.Id;
            }

            var update = new ProjectUpdate() { DefaultBranch = branch, };
            var updated = await client.Projects.UpdateAsync(id, update, cancellationToken).ConfigureAwait(false);
            return updated.DefaultBranch == branch ? updated.Id : throw new InvalidOperationException("Check the GitLab default branch.");
        }, cancellationToken);
    }

    public Task<NativeRepository> CreateRepositoryAsync(Uri apiBaseUri, ProjectLaunchPlan plan, string token,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(plan);
        return ReadAsync(apiBaseUri, token, "create a project", async client =>
        {
            var request = new ProjectCreate()
            {
                Name = plan.Name,
                Description = plan.CreationMarker,
                Path = plan.Name,
                VisibilityLevel = plan.IsPrivate ? VisibilityLevel.Private : VisibilityLevel.Public,
            };
            if (!string.Equals(plan.NamespacePath, plan.Account.LastKnownLogin, StringComparison.OrdinalIgnoreCase))
            {
                var group = await client.Groups.GetGroupAsync(plan.NamespacePath, cancellationToken).ConfigureAwait(false);
                if (!string.Equals(group.FullPath, plan.NamespacePath, StringComparison.OrdinalIgnoreCase))
                {
                    throw new InvalidOperationException("The GitLab namespace changed.");
                }

                request.NamespaceId = group.Id;
            }

            return Map(await client.Projects.CreateAsync(request, cancellationToken).ConfigureAwait(false));
        }, cancellationToken, plan.FullName);
    }

    public Task<NativeRepository> FindRepositoryAsync(Uri apiBaseUri, string fullName, string token, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(fullName);
        return ReadAsync(apiBaseUri, token, "read repository metadata", async client =>
        {
            var project = await client.Projects.GetByNamespacedPathAsync(fullName, new SingleProjectQuery(), cancellationToken)
                .ConfigureAwait(false);
            return Map(project);
        }, cancellationToken, fullName);
    }

    public Task<NativeRepository> GetRepositoryAsync(Uri apiBaseUri, long id, string token, CancellationToken cancellationToken)
    {
        return ReadAsync(apiBaseUri, token, "read repository metadata", async client =>
        {
            var project = await client.Projects.GetByIdAsync(id, new SingleProjectQuery(), cancellationToken)
                .ConfigureAwait(false);
            return Map(project);
        }, cancellationToken);
    }

    public Task<byte[]?> ReadAvatarAsync(Uri apiBaseUri, NativeRepository repository, string token, in CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(apiBaseUri);
        ArgumentNullException.ThrowIfNull(repository);
        return ProjectAvatarReader.ReadGitLabAsync(apiBaseUri, repository, token, cancellationToken);
    }

    public Task<byte[]?> ReadGroupAvatarAsync(Uri apiBaseUri, string groupPath, string token, in CancellationToken cancellationToken)
    {
        var cancellation = cancellationToken;
        return ReadAsync<byte[]?>(apiBaseUri, token, "read group avatar", async client =>
        {
            var group = await client.Groups.GetByFullPathAsync(groupPath, cancellation).ConfigureAwait(false);
            if (!Uri.TryCreate(group.AvatarUrl, UriKind.RelativeOrAbsolute, out var url))
            {
                return null;
            }

            return await ProjectAvatarReader.ReadGitLabAccountAsync(apiBaseUri, url, token, cancellation).ConfigureAwait(false);
        }, cancellation, groupPath);
    }

    public Task<string> GetTargetRevisionAsync(Uri apiBaseUri, long id, string branch, string token, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(branch);
        return ReadAsync(apiBaseUri, token, "read the target branch", async client =>
        {
            var resolved = await RunBlockingAsync(() => client.GetRepository(id).Branches[branch], cancellationToken)
                .ConfigureAwait(false);
            return CultureInfo.InvariantCulture.TextInfo.ToLower(resolved.Commit.Id.ToString());
        }, cancellationToken);
    }

    public async Task<IReadOnlyList<NativeIssue>> ListIssuesAsync(Uri apiBaseUri, long id, string token,
        CancellationToken cancellationToken)
    {
        var all = new List<NativeIssue>();
        await foreach (var batch in StreamIssuesAsync(apiBaseUri, id, token, cancellationToken).ConfigureAwait(false))
        {
            all.AddRange(batch);
        }

        return all;
    }

    public Task<IReadOnlyList<NativeIssueComment>> ListIssueCommentsAsync(Uri apiBaseUri, long id, int issueNumber, string token,
        in CancellationToken cancellationToken)
    {
        var cancellation = cancellationToken;
        return ReadAsync<IReadOnlyList<NativeIssueComment>>(apiBaseUri, token, "read Issue discussion", async client =>
        {
            return await RunBlockingAsync(() => client.GetProjectIssueNoteClient(id).ForIssue(issueNumber)
                .Select(note => new NativeIssueComment(note.NoteId,
                    note.Author is { } author ? new NativeAccount(author.Id, author.Username) : null, note.Body ?? "",
                    ToUtc(note.CreatedAt), ToUtc(note.UpdatedAt != default ? note.UpdatedAt : note.CreatedAt))).ToArray(),
                cancellation).ConfigureAwait(false);
        }, cancellation);
    }

    public IAsyncEnumerable<IReadOnlyList<NativeIssue>> StreamIssuesAsync(Uri apiBaseUri, long id, string token,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(apiBaseUri);
        ArgumentException.ThrowIfNullOrWhiteSpace(token);
        cancellationToken.ThrowIfCancellationRequested();
        return StreamIssuesCoreAsync(apiBaseUri, id, token, null, cancellationToken);
    }

    public IAsyncEnumerable<IReadOnlyList<NativeIssue>> StreamOpenIssuesAsync(Uri apiBaseUri, long id, string token,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(apiBaseUri);
        ArgumentException.ThrowIfNullOrWhiteSpace(token);
        cancellationToken.ThrowIfCancellationRequested();
        return StreamIssuesCoreAsync(apiBaseUri, id, token, IssueState.opened, cancellationToken);
    }

    private async IAsyncEnumerable<IReadOnlyList<NativeIssue>> StreamIssuesCoreAsync(Uri apiBaseUri, long id, string token,
        IssueState? state, [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken cancellationToken)
    {
        var client = CreateClient(apiBaseUri, token, _providerOptions.GitLabApiTimeout);
        var server = ResolveServerUrl(apiBaseUri);
        var labels = await ReadAsync(apiBaseUri, token, "list Issues",
            c => ListLabelsAsync(c, id, cancellationToken), cancellationToken).ConfigureAwait(false);

        var labelMap = labels
            .GroupBy(label => label.Name, StringComparer.Ordinal)
            .ToDictionary(group => group.Key, group => group.First(), StringComparer.Ordinal);
        var batch = new List<NativeIssue>(_providerOptions.GitLabIssueBatchSize);
        var enumerator = client.Issues.ForProjectAsync(id, new IssueQuery() { PerPage = 100, State = state, })
            .GetAsyncEnumerator(cancellationToken);
        await using var enumeratorLifetime = enumerator.ConfigureAwait(false);
        while (true)
        {
            bool hasNext;
            try
            {
                hasNext = await enumerator.MoveNextAsync().AsTask().WaitAsync(cancellationToken).ConfigureAwait(false);
            }
            catch (Exception exception) when (exception is GitLabException or HttpRequestException or OperationCanceledException)
            {
                throw TranslateReadException(exception, "list Issues", server, null,
                    _providerOptions.RateLimitFallbackDelay, cancellationToken);
            }

            if (!hasNext)
            {
                break;
            }

            var issue = Map(enumerator.Current, labelMap);
            if (state == IssueState.opened && !issue.IsOpen)
            {
                continue;
            }

            batch.Add(issue);
            if (batch.Count >= _providerOptions.GitLabIssueBatchSize)
            {
                yield return batch.ToArray();
                batch.Clear();
            }
        }

        if (batch.Count > 0)
        {
            yield return batch.ToArray();
        }
    }

    public Task<IReadOnlyList<NativePullRequest>> ListPullRequestsAsync(Uri apiBaseUri, long id, string token,
        in CancellationToken cancellationToken)
    {
        var cancellation = cancellationToken;
        return ReadAsync<IReadOnlyList<NativePullRequest>>(apiBaseUri, token, "list Merge Requests", async client =>
        {
            var labelsTask = ListLabelsAsync(client, id, cancellation);
            var mergeRequestsTask = RunBlockingAsync(() => client.GetMergeRequest(id)
                .Get(new MergeRequestQuery() { PerPage = 100, State = MergeRequestState.opened, })
                .ToArray(), cancellation);
            await Task.WhenAll(labelsTask, mergeRequestsTask).ConfigureAwait(false);
            var labels = await labelsTask.ConfigureAwait(false);
            var mergeRequests = await mergeRequestsTask.ConfigureAwait(false);
            var labelMap = labels
                .GroupBy(label => label.Name, StringComparer.Ordinal)
                .ToDictionary(group => group.Key, group => group.First(), StringComparer.Ordinal);
            var forkProjectIds = mergeRequests
                .Select(mr => mr.SourceProjectId)
                .Where(sourceId => sourceId > 0 && sourceId != id)
                .Distinct()
                .ToArray();
            var sourceRepositoryUrls = new ConcurrentDictionary<long, Uri>();
            if (forkProjectIds.Length > 0)
            {
                await Parallel.ForEachAsync(forkProjectIds,
                    new ParallelOptions() { MaxDegreeOfParallelism = 4, CancellationToken = cancellation, },
                    async (sourceProjectId, token) =>
                    {
                        try
                        {
                            var sourceProject = await client.Projects.GetByIdAsync(sourceProjectId, new SingleProjectQuery(), token)
                                .ConfigureAwait(false);
                            if (Uri.TryCreate(sourceProject.WebUrl, UriKind.Absolute, out var sourceUrl))
                            {
                                sourceRepositoryUrls[sourceProjectId] = sourceUrl;
                            }
                        }
                        catch (GitLabException)
                        {
                            // Skip private or deleted fork projects without failing MR listing.
                        }
                        catch (HttpRequestException)
                        {
                            // Skip transient fork project lookup errors without failing MR listing.
                        }
                    }).ConfigureAwait(false);
            }

            return mergeRequests
                .Select(mr => Map(mr, labelMap, sourceRepositoryUrls))
                .Where(item => item.IsOpen)
                .ToArray();
        }, cancellation);
    }

    public async Task<IssueChoices> ListChoicesAsync(Uri apiBaseUri, long id, string token, CancellationToken cancellationToken)
    {
        var projectTask = ReadAsync(apiBaseUri, token, "read repository metadata",
            client => client.Projects.GetByIdAsync(id, new SingleProjectQuery(), cancellationToken), cancellationToken);

        var membersTask = ReadAsync(apiBaseUri, token, "list issue assignees", async client =>
        {
            var members = new List<Membership>();
            await foreach (var member in client.Members.OfProjectAsync(id, true)
                .WithCancellation(cancellationToken).ConfigureAwait(false))
            {
                members.Add(member);
            }

            return members;
        }, cancellationToken);

        var labelsTask = ReadAsync(apiBaseUri, token, "list issue labels",
            client => ListLabelsAsync(client, id, cancellationToken), cancellationToken);

        var milestonesTask = ReadAsync(apiBaseUri, token, "list milestones",
            async client =>
            {
                var project = await projectTask.ConfigureAwait(false);
                var milestones = (await RunBlockingAsync(() => client.GetMilestone(id).All.ToArray(), cancellationToken)
                    .ConfigureAwait(false)).ToList();
                if (project.Namespace is { FullPath: { Length: > 0, } fullPath, }
                    && string.Equals(project.Namespace.Kind, "group", StringComparison.OrdinalIgnoreCase))
                {
                    foreach (var groupPath in EnumerateGroupPaths(fullPath))
                    {
                        try
                        {
                            var groupMilestones = await RunBlockingAsync(
                                    () => client.GetGroupMilestone(new GroupId(groupPath)).All.ToArray(),
                                    cancellationToken)
                                .ConfigureAwait(false);
                            milestones.AddRange(groupMilestones);
                        }
                        catch (GitLabException exception) when ((int)exception.StatusCode is 403 or 404)
                        {
                            // Skip inaccessible ancestor groups without failing project choices.
                        }
                    }
                }

                return milestones;
            },
            cancellationToken);

        await Task.WhenAll(membersTask, labelsTask, milestonesTask).ConfigureAwait(false);

        var assignees = (await membersTask.ConfigureAwait(false))
            .GroupBy(member => member.Id)
            .Select(group => new NativeAccount(group.Key, group.First().UserName))
            .ToArray();
        var labels = (await labelsTask.ConfigureAwait(false)).Select(Map).ToArray();
        var milestones = (await milestonesTask.ConfigureAwait(false))
            .GroupBy(item => item.Id)
            .Select(group => Map(group.First()))
            .ToArray();
        return new(assignees, labels, milestones);
    }

    private static Task<Label[]> ListLabelsAsync(GitLabClient client, long id, in CancellationToken cancellationToken)
    {
        return RunBlockingAsync(
            () => client.Labels.ForProject(id, new LabelQuery() { IncludeAncestorGroups = true, PerPage = 100, }).ToArray(),
            cancellationToken);
    }

    private static async Task<T> RunBlockingAsync<T>(Func<T> call, CancellationToken cancellationToken)
    {
        try
        {
            return await Task.Run(call, cancellationToken).WaitAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (AggregateException exception) when (exception.InnerExceptions.Count == 1)
        {
            ExceptionDispatchInfo.Capture(exception.InnerExceptions[0]).Throw();
            throw;
        }
    }

    private async Task<T> ReadAsync<T>(Uri apiBaseUri, string token, string operation, Func<GitLabClient, Task<T>> read,
        CancellationToken cancellationToken, string? repositoryName = null)
    {
        ArgumentNullException.ThrowIfNull(apiBaseUri);
        ArgumentException.ThrowIfNullOrWhiteSpace(token);
        cancellationToken.ThrowIfCancellationRequested();

        var server = ResolveServerUrl(apiBaseUri);
        var client = CreateClient(apiBaseUri, token, _providerOptions.GitLabApiTimeout);
        try
        {
            return await read(client).WaitAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (Exception exception) when (exception is GitLabException or HttpRequestException or OperationCanceledException)
        {
            throw TranslateReadException(exception, operation, server, repositoryName,
                _providerOptions.RateLimitFallbackDelay, cancellationToken);
        }
    }

    private GitLabClient CreateClient(Uri apiBaseUri, string token, in TimeSpan timeout)
    {
        var server = ResolveServerUrl(apiBaseUri);
        var key = (server, token, timeout.Ticks);
        if (_clients.TryGetValue(key, out var cached))
        {
            return cached;
        }

        if (_clients.Count >= 64)
        {
            _clients.Clear();
        }

        var options = RequestOptions.Default;
        options.HttpClientTimeout = timeout;
        return _clients.GetOrAdd(key, static (k, opts) => new(k.Server, k.Token, opts), options);
    }

    private static Exception TranslateReadException(Exception exception, string operation, string server, string? repositoryName,
        in TimeSpan rateLimitFallbackDelay, in CancellationToken cancellationToken)
    {
        var target = repositoryName is null ? operation : $"{operation} for {repositoryName}";
        if (exception is GitLabException gitLab)
        {
            var code = (int)gitLab.StatusCode;
            if (code == 429)
            {
                return new ProviderReadException($"GitLab rate limit reached while attempting to {operation}.", false, true,
                    DateTimeOffset.UtcNow.Add(rateLimitFallbackDelay));
            }

            var diagnostic = $"GitLab could not {target} (HTTP {code}).";
            if (code == 403)
            {
                diagnostic += " Check that the personal access token is active and includes the read_api scope.";
            }
            else if (code == 404)
            {
                diagnostic += repositoryName is null
                    ? " Confirm that the project exists and the token has read_api access."
                    : $" Confirm that {repositoryName} exists on {server} and the token has read_api access.";
            }

            return new ProviderReadException(diagnostic, code == 401, code >= 500);
        }

        if (exception is HttpRequestException)
        {
            return new ProviderReadException($"GitLab is temporarily unreachable while attempting to {target}.", false, true);
        }

        if (exception is OperationCanceledException && !cancellationToken.IsCancellationRequested)
        {
            return new ProviderReadException($"GitLab request timed out while attempting to {target}.", false, true);
        }

        return exception;
    }

    private static IEnumerable<string> EnumerateGroupPaths(string fullPath)
    {
        var current = fullPath.Trim('/');
        while (!string.IsNullOrEmpty(current))
        {
            yield return current;
            var slash = current.LastIndexOf('/', StringComparison.Ordinal);
            if (slash <= 0)
            {
                yield break;
            }

            current = current[..slash];
        }
    }

    private static string ResolveServerUrl(Uri apiBaseUri)
    {
        var path = apiBaseUri.AbsolutePath.TrimEnd('/');
        if (path.EndsWith("/api/v4", StringComparison.OrdinalIgnoreCase))
        {
            path = path[..^"/api/v4".Length];
        }

        return new UriBuilder(apiBaseUri.Scheme, apiBaseUri.Host, apiBaseUri.IsDefaultPort ? -1 : apiBaseUri.Port, path)
            .Uri.AbsoluteUri.TrimEnd('/');
    }

    private static NativeRepository Map(Project project)
    {
        var ownerId = project.Owner?.Id ?? project.Namespace?.Id ?? 0;
        var hasIssues = !string.Equals(project.IssuesAccessLevel, "disabled", StringComparison.OrdinalIgnoreCase);
        return new(project.Id, ownerId, project.PathWithNamespace, project.DefaultBranch ?? "", hasIssues,
            project.Description, Uri.TryCreate(project.AvatarUrl, UriKind.RelativeOrAbsolute, out var avatar) ? avatar : null)
        { IsPrivate = project.VisibilityLevel == VisibilityLevel.Private, };
    }

    private static NativeLabel Map(Label label)
    {
        return new(label.Id, label.Name, string.IsNullOrWhiteSpace(label.Color) ? "" : label.Color.TrimStart('#'));
    }

    private static NativeMilestone Map(Milestone milestone)
    {
        var state = string.Equals(milestone.State, "closed", StringComparison.OrdinalIgnoreCase) ? "closed" : "open";
        return new(milestone.Id, checked((int)milestone.Iid), milestone.Title, state);
    }

    private static NativeIssue Map(Issue issue, Dictionary<string, Label> labelMap)
    {
        var state = string.Equals(issue.State, "closed", StringComparison.OrdinalIgnoreCase) ? "closed" : "open";
        IEnumerable<Assignee> rawAssignees = Array.Empty<Assignee>();
        if (issue.Assignees is { Length: > 0, })
        {
            rawAssignees = issue.Assignees;
        }
        else if (issue.Assignee is { } single)
        {
            rawAssignees = [single,];
        }

        var assignees = rawAssignees
            .GroupBy(item => item.Id)
            .Select(group => group.First())
            .Select(account => new NativeAccount(account.Id, account.Username)
            {
                DisplayName = account.Name,
                AvatarUrl = Uri.TryCreate(account.AvatarURL, UriKind.RelativeOrAbsolute, out var avatar) ? avatar : null,
            })
            .ToArray();
        var labels = (issue.Labels ?? Array.Empty<string>())
            .Select(name => labelMap.TryGetValue(name, out var matched) ? Map(matched) : null)
            .OfType<NativeLabel>()
            .ToArray();
        var utc = ToUtc(issue.UpdatedAt != default ? issue.UpdatedAt : issue.CreatedAt);
        var author = issue.Author is { } nativeAuthor
            ? new NativeAccount(nativeAuthor.Id, nativeAuthor.Username)
            {
                DisplayName = nativeAuthor.Name,
                AvatarUrl = Uri.TryCreate(nativeAuthor.AvatarUrl, UriKind.RelativeOrAbsolute, out var authorAvatar) ? authorAvatar : null,
            }
            : null;
        return new(issue.Id, checked((int)issue.IssueId), issue.Title, issue.Description, new Uri(issue.WebUrl), state, null,
            assignees, labels, issue.Milestone is { } milestone ? Map(milestone) : null, utc, author)
        { CreatedAt = issue.CreatedAt != default ? ToUtc(issue.CreatedAt) : null, };
    }

    internal static NativePullRequest Map(
        MergeRequest mergeRequest,
        Dictionary<string, Label> labelMap,
        IReadOnlyDictionary<long, Uri>? sourceRepositoryUrls = null)
    {
        var state = string.Equals(mergeRequest.State, "opened", StringComparison.OrdinalIgnoreCase)
            || string.Equals(mergeRequest.State, "open", StringComparison.OrdinalIgnoreCase)
            ? "open" : mergeRequest.State;
        IEnumerable<User> rawAssignees = Array.Empty<User>();
        if (mergeRequest.Assignees is { Length: > 0, })
        {
            rawAssignees = mergeRequest.Assignees;
        }
        else if (mergeRequest.Assignee is { } singleAssignee)
        {
            rawAssignees = [singleAssignee,];
        }

        var assignees = rawAssignees
            .Where(item => item is not null)
            .GroupBy(item => item.Id)
            .Select(group => Map(group.First()))
            .ToArray();
        var reviewers = (mergeRequest.Reviewers ?? Array.Empty<User>())
            .Where(item => item is not null)
            .GroupBy(item => item.Id)
            .Select(group => Map(group.First()))
            .ToArray();
        var labels = (mergeRequest.Labels ?? Array.Empty<string>())
            .Select(name => labelMap.TryGetValue(name, out var matched) ? Map(matched) : new NativeLabel(0, name, ""))
            .ToArray();
        var utc = ToUtc(mergeRequest.UpdatedAt != default ? mergeRequest.UpdatedAt : mergeRequest.CreatedAt);
        var author = mergeRequest.Author is { } nativeAuthor ? Map(nativeAuthor) : null;
        Uri? sourceRepositoryUrl = null;
        if (sourceRepositoryUrls is not null
            && mergeRequest.SourceProjectId != mergeRequest.TargetProjectId
            && sourceRepositoryUrls.TryGetValue(mergeRequest.SourceProjectId, out var forkUrl))
        {
            sourceRepositoryUrl = forkUrl;
        }

        return new(
            mergeRequest.Id,
            checked((int)mergeRequest.Iid),
            mergeRequest.Title,
            mergeRequest.Description,
            new Uri(mergeRequest.WebUrl),
            state,
            mergeRequest.SourceBranch ?? "",
            mergeRequest.TargetBranch ?? "",
            mergeRequest.Sha,
            mergeRequest.Draft,
            reviewers,
            assignees,
            labels,
            mergeRequest.Milestone is { } milestone ? Map(milestone) : null,
            utc,
            author)
        {
            CreatedAt = mergeRequest.CreatedAt != default ? ToUtc(mergeRequest.CreatedAt) : null,
            SourceRepositoryUrl = sourceRepositoryUrl,
        };
    }

    private static NativeAccount Map(User user)
    {
        return new(user.Id, user.Username)
        {
            DisplayName = user.Name,
            AvatarUrl = Uri.TryCreate(user.AvatarURL, UriKind.RelativeOrAbsolute, out var avatar) ? avatar : null,
        };
    }

    private static DateTimeOffset ToUtc(in DateTime timestamp)
    {
        return timestamp.Kind switch
        {
            DateTimeKind.Utc => new DateTimeOffset(timestamp, TimeSpan.Zero),
            DateTimeKind.Local => new DateTimeOffset(timestamp.ToUniversalTime(), TimeSpan.Zero),
            _ => new DateTimeOffset(DateTime.SpecifyKind(timestamp, DateTimeKind.Utc), TimeSpan.Zero),
        };
    }
}