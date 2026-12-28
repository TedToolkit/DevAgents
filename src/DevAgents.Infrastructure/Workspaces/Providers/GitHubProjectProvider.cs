// -----------------------------------------------------------------------
// <copyright file="GitHubProjectProvider.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Collections.Concurrent;
using System.Globalization;
using System.Net;

using DevAgents.Application.Authorization;
using DevAgents.Application.Chat;
using DevAgents.Application.Contracts.Dtos;
using DevAgents.Application.Contracts.Options;
using DevAgents.Application.Projects;

using Microsoft.Extensions.Options;

using Octokit;
using Octokit.Internal;

using TedToolkit.DependencyInjection;

namespace DevAgents.Infrastructure.Workspaces;

[Singleton<IProjectProvider>(Mode = ServiceRegistrationMode.TryAddEnumerable)]
[Singleton<IPlatformIssuePublisher>(Mode = ServiceRegistrationMode.TryAddEnumerable)]
public sealed class GitHubProjectProvider : IProjectProvider, IPlatformIssuePublisher
{
    private static readonly ConcurrentDictionary<long, HttpClientAdapter> _httpClients = [];

    private readonly Uri? _endpoint;

    private readonly ProviderClientOptions _providerOptions;

    private readonly HttpClientAdapter _httpClient;

    public GitHubProjectProvider(IOptions<ProviderClientOptions>? providerOptions = null)
    {
        _providerOptions = providerOptions?.Value ?? new();
        _httpClient = GetOrCreateHttpClient(_providerOptions.GitHubApiTimeout);
        ProjectAvatarReader.Configure(_providerOptions);
    }

    internal GitHubProjectProvider(Uri endpoint, ProviderClientOptions? providerOptions = null)
    {
        _endpoint = endpoint;
        _providerOptions = providerOptions ?? new();
        _httpClient = GetOrCreateHttpClient(_providerOptions.GitHubApiTimeout);
        ProjectAvatarReader.Configure(_providerOptions);
    }

    private static HttpClientAdapter GetOrCreateHttpClient(in TimeSpan timeout)
    {
        return _httpClients.GetOrAdd(timeout.Ticks, static ticks => CreateHttpClient(TimeSpan.FromTicks(ticks)));
    }

    private static HttpClientAdapter CreateHttpClient(in TimeSpan timeout)
    {
        var adapter = new HttpClientAdapter(() => new SocketsHttpHandler()
        {
            PooledConnectionLifetime = TimeSpan.FromMinutes(10),
            AutomaticDecompression = DecompressionMethods.All,
        });
        adapter.SetRequestTimeout(timeout);
        return adapter;
    }

    private GitHubClient CreateClient(Uri apiBaseUri, string token)
    {
        var connection = new Connection(
            new ProductHeaderValue("DevAgents"),
            _endpoint ?? apiBaseUri,
            new InMemoryCredentialStore(new Credentials(token)),
            _httpClient,
            new SimpleJsonSerializer());
        return new(connection);
    }

    public async Task<NativeIssue> PublishAsync(OwnerApprovalReceipt receipt, string title, string body, string token,
        CancellationToken cancellationToken, IReadOnlyList<string>? labels = null, NativeMilestone? milestone = null)
    {
        ArgumentNullException.ThrowIfNull(receipt);
        var project = receipt.Scope.Project;
        var endpoint = _endpoint ?? ProviderEndpoints.GitHubApiBaseUri;
        if (project.Provider != RepositoryPlatform.GitHub || project.ApiBaseUri != endpoint
            || project.RepositoryId <= 0 || receipt.Effect != AgentEffect.WriteRemoteIssueOrComment
            || receipt.PayloadDigest != IssuePublication.PayloadDigest(title, body, labels, milestone?.Title))
        {
            throw new IssuePublicationRejectedException("Issue publication requires approval of this exact destination and payload.");
        }

        ArgumentException.ThrowIfNullOrWhiteSpace(token);
        cancellationToken.ThrowIfCancellationRequested();
        var client = CreateClient(endpoint, token);
        try
        {
            var newIssue = new NewIssue(title) { Body = body, };
            if (labels is { Count: > 0, })
            {
                foreach (var label in labels)
                {
                    if (!string.IsNullOrWhiteSpace(label))
                    {
                        newIssue.Labels.Add(label.Trim());
                    }
                }
            }

            if (milestone is { Number: > 0, })
            {
                newIssue.Milestone = milestone.Number;
            }

            var issue = await client.Issue.Create(project.RepositoryId, newIssue)
                .WaitAsync(cancellationToken).ConfigureAwait(false);
            return Map(issue);
        }
        catch (ApiException exception) when ((int)exception.StatusCode is 400 or 401 or 403 or 404 or 422 or 429)
        {
            throw new IssuePublicationRejectedException("The provider rejected Issue publication. Review access and retry.");
        }
    }

    public RepositoryPlatform Platform
    {
        get
        {
            return RepositoryPlatform.GitHub;
        }
    }

    public Task<IReadOnlyList<string>> ListProjectGroupsAsync(Uri apiBaseUri, string token, CancellationToken cancellationToken)
    {
        return ReadAsync<IReadOnlyList<string>>(apiBaseUri, token, "list organizations", async client =>
        {
            var organizations = await client.Organization.GetAllForCurrent().ConfigureAwait(false);
            return organizations.Select(item => item.Login).ToArray();
        }, cancellationToken);
    }

    public Task<NativeAccount> VerifyAccountAsync(Uri apiBaseUri, string token, CancellationToken cancellationToken)
    {
        return ReadAsync(apiBaseUri, token, "read the signed-in account", async client =>
        {
            var user = await client.User.Current().ConfigureAwait(false);
            return new NativeAccount(user.Id, user.Login)
            {
                DisplayName = user.Name,
                AvatarUrl = Uri.TryCreate(user.AvatarUrl, UriKind.Absolute, out var avatar) ? avatar : null,
            };
        }, cancellationToken);
    }

    public Task<byte[]?> ReadAccountAvatarAsync(Uri apiBaseUri, NativeAccount account, string token, in CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(apiBaseUri);
        ArgumentNullException.ThrowIfNull(account);
        return apiBaseUri == (_endpoint ?? ProviderEndpoints.GitHubApiBaseUri)
            ? ProjectAvatarReader.ReadGitHubAccountAsync(account.AvatarUrl, cancellationToken) : Task.FromResult<byte[]?>(null);
    }

    public Task EnsureDefaultBranchAsync(Uri apiBaseUri, long id, string branch, string token, CancellationToken cancellationToken)
    {
        return ReadAsync(apiBaseUri, token, "set the default branch", async client =>
        {
            var current = await client.Repository.Get(id).ConfigureAwait(false);
            if (current.DefaultBranch == branch)
            {
                return current.Id;
            }

            var update = new RepositoryUpdate() { DefaultBranch = branch, };
            var updated = await client.Repository.Edit(id, update).ConfigureAwait(false);
            return updated.DefaultBranch == branch ? updated.Id : throw new InvalidOperationException("Check the GitHub default branch.");
        }, cancellationToken);
    }

    public Task<NativeRepository> CreateRepositoryAsync(Uri apiBaseUri, ProjectLaunchPlan plan, string token,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(plan);
        var request = new NewRepository(plan.Name)
        {
            Private = plan.IsPrivate,
            AutoInit = false,
            Description = plan.CreationMarker,
        };
        return ReadAsync(apiBaseUri, token, "create a repository", async client =>
        {
            var created = string.Equals(plan.NamespacePath, plan.Account.LastKnownLogin, StringComparison.OrdinalIgnoreCase)
                ? await client.Repository.Create(request).ConfigureAwait(false)
                : await client.Repository.Create(plan.NamespacePath, request).ConfigureAwait(false);
            return Map(created);
        }, cancellationToken, plan.FullName);
    }

    public Task<NativeRepository> FindRepositoryAsync(Uri apiBaseUri, string fullName, string token, CancellationToken cancellationToken)
    {
        var segments = RepositoryConnection.ParseProjectPath(fullName, 2, 2);
        return ReadAsync(apiBaseUri, token, "read repository metadata",
            async client => Map(await client.Repository.Get(segments[0], segments[1]).ConfigureAwait(false)),
            cancellationToken, fullName);
    }

    public Task<NativeRepository> GetRepositoryAsync(Uri apiBaseUri, long id, string token, CancellationToken cancellationToken)
    {
        return ReadAsync(apiBaseUri, token, "read repository metadata",
            async client => Map(await client.Repository.Get(id).ConfigureAwait(false)), cancellationToken);
    }

    public Task<byte[]?> ReadAvatarAsync(Uri apiBaseUri, NativeRepository repository, string token, in CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(apiBaseUri);
        ArgumentNullException.ThrowIfNull(repository);
        return apiBaseUri == (_endpoint ?? ProviderEndpoints.GitHubApiBaseUri)
            ? ProjectAvatarReader.ReadGitHubAsync(apiBaseUri, repository, token, cancellationToken) : Task.FromResult<byte[]?>(null);
    }

    public Task<string> GetTargetRevisionAsync(Uri apiBaseUri, long id, string branch, string token, CancellationToken cancellationToken)
    {
        return ReadAsync(apiBaseUri, token, "read the target branch", async client =>
        {
            var result = await client.Repository.Branch.Get(id, branch).ConfigureAwait(false);
            return result.Commit.Sha;
        }, cancellationToken);
    }

    public Task<IReadOnlyList<NativeIssue>> ListIssuesAsync(Uri apiBaseUri, long id, string token, CancellationToken cancellationToken)
    {
        return ListIssuesCoreAsync(apiBaseUri, id, token, ItemStateFilter.All, cancellationToken);
    }

    public async IAsyncEnumerable<IReadOnlyList<NativeIssue>> StreamOpenIssuesAsync(Uri apiBaseUri, long id, string token,
        [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken cancellationToken)
    {
        var issues = await ListIssuesCoreAsync(apiBaseUri, id, token, ItemStateFilter.Open, cancellationToken).ConfigureAwait(false);
        if (issues.Count > 0)
        {
            yield return issues;
        }
    }

    private Task<IReadOnlyList<NativeIssue>> ListIssuesCoreAsync(Uri apiBaseUri, long id, string token, ItemStateFilter state,
        in CancellationToken cancellationToken)
    {
        var cancellation = cancellationToken;
        return ReadAsync<IReadOnlyList<NativeIssue>>(apiBaseUri, token, "list Issues", async client =>
        {
            var request = new RepositoryIssueRequest() { State = state, };
            var api = new ApiConnection(client.Connection);
            var issues = await api.GetAll<GitHubIssue>(ApiUrls.Issues(id), request.ToParametersDictionary(),
                new ApiOptions() { PageSize = 100, })
                .ConfigureAwait(false);
            var sources = issues.Where(item => item.PullRequest is null && (state != ItemStateFilter.Open || item.State == "open"))
                .ToArray();
            var relationships = await new GitHubIssueRelationships(api).LoadAsync(sources.Select(item => item.NodeId), cancellation)
                .ConfigureAwait(false);
            var unavailable = new NativeIssueRelationships(null, [], [], [], false);
            return sources.Select(item => Map(item, relationships.GetValueOrDefault(item.NodeId ?? "", unavailable))).ToArray();
        }, cancellationToken);
    }

    public Task<IReadOnlyList<NativePullRequest>> ListPullRequestsAsync(Uri apiBaseUri, long id, string token,
        in CancellationToken cancellationToken)
    {
        return ReadAsync<IReadOnlyList<NativePullRequest>>(apiBaseUri, token, "list Pull Requests", async client =>
        {
            var request = new PullRequestRequest() { State = ItemStateFilter.Open, };
            var pullRequests = await client.PullRequest.GetAllForRepository(id, request, new ApiOptions() { PageSize = 100, })
                .ConfigureAwait(false);
            return pullRequests.Where(item => item.State.Value == ItemState.Open).Select(Map).ToArray();
        }, cancellationToken);
    }

    public Task<IReadOnlyList<NativeIssueComment>> ListIssueCommentsAsync(Uri apiBaseUri, long id, int issueNumber, string token,
        in CancellationToken cancellationToken)
    {
        return ReadAsync<IReadOnlyList<NativeIssueComment>>(apiBaseUri, token, "read Issue discussion", async client =>
        {
            var comments = await client.Issue.Comment.GetAllForIssue(id, issueNumber).ConfigureAwait(false);
            return comments.Select(comment => new NativeIssueComment(comment.Id,
                comment.User is { } user ? Map(user) : null, comment.Body ?? "", comment.CreatedAt,
                comment.UpdatedAt ?? comment.CreatedAt, Uri.TryCreate(comment.HtmlUrl, UriKind.Absolute, out var url) ? url : null))
                .ToArray();
        }, cancellationToken);
    }

    public async Task<IssueChoices> ListChoicesAsync(Uri apiBaseUri, long id, string token, CancellationToken cancellationToken)
    {
        var usersTask = ReadAsync(apiBaseUri, token, "list issue assignees", client => client.Issue.Assignee.GetAllForRepository(id),
            cancellationToken);
        var labelsTask = ReadAsync(apiBaseUri, token, "list issue labels", client => client.Issue.Labels.GetAllForRepository(id),
            cancellationToken);
        var milestonesTask = ReadAsync(apiBaseUri, token, "list milestones",
            client => client.Issue.Milestone.GetAllForRepository(id, new MilestoneRequest() { State = ItemStateFilter.All, }),
            cancellationToken);
        await Task.WhenAll(usersTask, labelsTask, milestonesTask).ConfigureAwait(false);
        var users = await usersTask.ConfigureAwait(false);
        var labels = await labelsTask.ConfigureAwait(false);
        var milestones = await milestonesTask.ConfigureAwait(false);
        return new(users.Select(Map).ToArray(), labels.Select(Map).ToArray(), milestones.Select(Map).ToArray());
    }

    private async Task<T> ReadAsync<T>(Uri apiBaseUri, string token, string operation, Func<GitHubClient, Task<T>> read,
        CancellationToken cancellationToken, string? repositoryName = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(token);
        cancellationToken.ThrowIfCancellationRequested();
        var client = CreateClient(apiBaseUri, token);
        var target = repositoryName is null ? operation : $"{operation} for {repositoryName}";
        try
        {
            return await read(client).WaitAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (RateLimitExceededException exception)
        {
            throw new ProviderReadException("GitHub rate limit reached.", false, true, exception.Reset);
        }
        catch (SecondaryRateLimitExceededException exception)
        {
            throw new ProviderReadException("GitHub secondary rate limit reached.", false, true, RetryAt(exception));
        }
        catch (ApiException exception)
        {
            var code = (int)exception.StatusCode;
            var rateLimited = code == 429 || (code == 403
                && (Header(exception, "Retry-After") is not null || Header(exception, "X-RateLimit-Remaining") == "0"));
            if (rateLimited)
            {
                throw new ProviderReadException($"GitHub rate limit reached while attempting to {operation}.", false, true,
                    RetryAt(exception));
            }

            var diagnostic = $"GitHub could not {target} (HTTP {code}).";
            if (code == 403)
            {
                diagnostic += PermissionHint(operation, exception);
            }
            else if (code == 404)
            {
                diagnostic += repositoryName is null
                    ? " Confirm that the repository exists and the token has access to its resource owner."
                    : $" GitHub hides inaccessible private repositories. Check Resource owner: {repositoryName.Split('/')[0]}, "
                        + $"Repository access: {repositoryName}, Metadata: Read, and organization approval.";
            }

            throw new ProviderReadException(diagnostic, code == 401, code >= 500);
        }
        catch (HttpRequestException)
        {
            throw new ProviderReadException($"GitHub is temporarily unreachable while attempting to {target}.", false, true);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            throw new ProviderReadException($"GitHub request timed out while attempting to {target}.", false, true);
        }
    }

    private static string PermissionHint(string operation, ApiException exception)
    {
        if (Header(exception, "X-GitHub-SSO")?.StartsWith("required", StringComparison.OrdinalIgnoreCase) == true)
        {
            return " Authorize organization SSO for this token.";
        }

        var permission = operation switch
        {
            "read repository metadata" => "Metadata: Read",
            "read the target branch" => "Contents: Read",
            "read the signed-in account" => "an active personal access token",
            "list Pull Requests" => "Pull requests: Read",
            _ => "Issues: Read",
        };
        return $" Check {permission}, the token's resource owner, selected repositories, and any organization approval requirements.";
    }

    private static string? Header(ApiException exception, string name)
    {
        return exception.HttpResponse?.Headers
            .FirstOrDefault(pair => string.Equals(pair.Key, name, StringComparison.OrdinalIgnoreCase)).Value;
    }

    private DateTimeOffset RetryAt(ApiException exception)
    {
        if (Header(exception, "Retry-After") is { } value
            && int.TryParse(value, CultureInfo.InvariantCulture, out var seconds) && seconds >= 0)
        {
            return DateTimeOffset.UtcNow.AddSeconds(seconds);
        }

        if (Header(exception, "X-RateLimit-Reset") is { } reset
            && long.TryParse(reset, CultureInfo.InvariantCulture, out var timestamp)
            && timestamp >= DateTimeOffset.UtcNow.ToUnixTimeSeconds() && timestamp <= DateTimeOffset.UtcNow.AddDays(1).ToUnixTimeSeconds())
        {
            return DateTimeOffset.FromUnixTimeSeconds(timestamp);
        }

        return DateTimeOffset.UtcNow.Add(_providerOptions.RateLimitFallbackDelay);
    }

    private static NativeRepository Map(Repository repository)
    {
        return new(repository.Id, repository.Owner.Id, repository.FullName, repository.DefaultBranch, repository.HasIssues,
            repository.Description, Uri.TryCreate(repository.Owner.AvatarUrl, UriKind.Absolute, out var avatar) ? avatar : null)
        { IsPrivate = repository.Private, };
    }

    private static NativeAccount Map(User user)
    {
        return new(user.Id, user.Login)
        {
            DisplayName = user.Name,
            AvatarUrl = Uri.TryCreate(user.AvatarUrl, UriKind.Absolute, out var avatar) ? avatar : null,
        };
    }

    private static NativeLabel Map(Label label)
    {
        return new(label.Id, label.Name, label.Color);
    }

    private static NativeMilestone Map(Milestone milestone)
    {
        return new(milestone.Id, milestone.Number, milestone.Title, milestone.State.Value == ItemState.Open ? "open" : "closed");
    }

    private static NativeIssue Map(Issue issue)
    {
        return new(issue.Id, issue.Number, issue.Title, issue.Body, new Uri(issue.HtmlUrl),
            issue.State.Value == ItemState.Open ? "open" : "closed",
            issue.StateReason?.StringValue, issue.Assignees.Select(Map).ToArray(), issue.Labels.Select(Map).ToArray(),
            issue.Milestone is { } milestone ? Map(milestone) : null, issue.UpdatedAt ?? issue.CreatedAt,
            issue.User is { } user ? Map(user) : null)
        { CreatedAt = issue.CreatedAt != default ? issue.CreatedAt : null, };
    }

    internal static NativePullRequest Map(PullRequest pullRequest)
    {
        IEnumerable<User> rawAssignees = Array.Empty<User>();
        if (pullRequest.Assignees is { Count: > 0, })
        {
            rawAssignees = pullRequest.Assignees;
        }
        else if (pullRequest.Assignee is { } singleAssignee)
        {
            rawAssignees = [singleAssignee,];
        }

        var assignees = rawAssignees
            .Where(item => item is not null)
            .GroupBy(item => item.Login, StringComparer.OrdinalIgnoreCase)
            .Select(group => Map(group.First()))
            .ToArray();
        var reviewers = (pullRequest.RequestedReviewers ?? Array.Empty<User>())
            .Where(item => item is not null)
            .GroupBy(item => item.Login, StringComparer.OrdinalIgnoreCase)
            .Select(group => Map(group.First()))
            .ToArray();
        var sourceRepositoryUrl = Uri.TryCreate(pullRequest.Head?.Repository?.HtmlUrl, UriKind.Absolute, out var parsedSourceRepo)
            ? parsedSourceRepo : null;
        return new(
            pullRequest.Id,
            pullRequest.Number,
            pullRequest.Title,
            pullRequest.Body,
            new Uri(pullRequest.HtmlUrl),
            pullRequest.State.Value == ItemState.Open ? "open" : "closed",
            pullRequest.Head?.Ref ?? "",
            pullRequest.Base?.Ref ?? "",
            pullRequest.Head?.Sha,
            pullRequest.Draft,
            reviewers,
            assignees,
            (pullRequest.Labels ?? Array.Empty<Label>()).Select(Map).ToArray(),
            pullRequest.Milestone is { } milestone ? Map(milestone) : null,
            pullRequest.UpdatedAt != default ? pullRequest.UpdatedAt : pullRequest.CreatedAt,
            pullRequest.User is { } user ? Map(user) : null)
        {
            CreatedAt = pullRequest.CreatedAt != default ? pullRequest.CreatedAt : null,
            SourceRepositoryUrl = sourceRepositoryUrl,
        };
    }

    private static NativeIssue Map(GitHubIssue issue, NativeIssueRelationships relationships)
    {
        return new(issue.Id, issue.Number, issue.Title, issue.Body, new Uri(issue.HtmlUrl),
            issue.State == "open" ? "open" : "closed", issue.StateReason,
            (issue.Assignees ?? Array.Empty<User>()).Select(Map).ToArray(), (issue.Labels ?? Array.Empty<Label>()).Select(Map).ToArray(),
            issue.Milestone is { } milestone ? Map(milestone) : null, issue.UpdatedAt ?? issue.CreatedAt,
            issue.User is { } user ? Map(user) : null)
        {
            IssueType = issue.Type?.Name,
            IssueTypeColor = issue.Type?.Color,
            Fields = MapFields(issue.IssueFieldValues),
            Relationships = relationships,
            CreatedAt = issue.CreatedAt != default ? issue.CreatedAt : null,
        };
    }

    private static List<NativeIssueField>? MapFields(GitHubIssueField[]? fields)
    {
        var result = new List<NativeIssueField>();
        foreach (var field in fields ?? Array.Empty<GitHubIssueField>())
        {
            if (field.IssueFieldId <= 0 || string.IsNullOrWhiteSpace(field.IssueFieldName))
            {
                continue;
            }

            GitHubIssueFieldOption[]? options = field.DataType switch
            {
                "single_select" => field.SingleSelectOption is { } option ? [option,] : [],
                "multi_select" => field.MultiSelectOptions ?? Array.Empty<GitHubIssueFieldOption>(),
                _ => null,
            };
            if (options is not null)
            {
                result.AddRange(options.Where(option => !string.IsNullOrWhiteSpace(option.Name))
                    .Select(option => new NativeIssueField(field.IssueFieldId, field.IssueFieldName,
                        field.DataType, option.Name, option.Color)));
                continue;
            }

            var value = field.Value switch
            {
                string text => text,
                IFormattable number when field.DataType == "number" => number.ToString(null, CultureInfo.InvariantCulture),
                _ => null,
            };
            if (!string.IsNullOrWhiteSpace(value))
            {
                result.Add(new(field.IssueFieldId, field.IssueFieldName, field.DataType, value));
            }
        }

        return result.Count > 0 ? result : null;
    }

    internal sealed class GitHubIssue
    {
        public string? NodeId { get; set; }

        public long Id { get; set; }

        public int Number { get; set; }

        public string Title { get; set; } = "";

        public string? Body { get; set; }

        public string HtmlUrl { get; set; } = "";

        public string State { get; set; } = "";

        public string? StateReason { get; set; }

        public User[]? Assignees { get; set; }

        public Label[]? Labels { get; set; }

        public Milestone? Milestone { get; set; }

        public DateTimeOffset? UpdatedAt { get; set; }

        public DateTimeOffset CreatedAt { get; set; }

        public User? User { get; set; }

        public PullRequest? PullRequest { get; set; }

        public GitHubIssueType? Type { get; set; }

        public GitHubIssueField[]? IssueFieldValues { get; set; }
    }

    internal sealed class GitHubIssueField
    {
        public long IssueFieldId { get; set; }

        public string IssueFieldName { get; set; } = "";

        public string DataType { get; set; } = "";

        public object? Value { get; set; }

        public GitHubIssueFieldOption? SingleSelectOption { get; set; }

        public GitHubIssueFieldOption[]? MultiSelectOptions { get; set; }
    }

    internal sealed class GitHubIssueFieldOption
    {
        public string Name { get; set; } = "";

        public string? Color { get; set; }
    }

    internal sealed class GitHubIssueType
    {
        public string? Name { get; set; }

        public string? Color { get; set; }
    }
}