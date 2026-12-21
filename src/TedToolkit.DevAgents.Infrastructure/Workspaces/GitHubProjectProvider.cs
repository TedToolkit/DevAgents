using System.Globalization;
using System.Net;

using Octokit;

using TedToolkit.DependencyInjection;
using TedToolkit.DevAgents.Application.Contracts.Dtos;
using TedToolkit.DevAgents.Application.Projects;

namespace TedToolkit.DevAgents.Infrastructure.Workspaces;

[Singleton<IGitHubProjectProvider>]
public sealed class GitHubProjectProvider : IGitHubProjectProvider
{
    private readonly Uri _endpoint = new("https://api.github.com/");

    public GitHubProjectProvider()
    {
    }

    internal GitHubProjectProvider(Uri endpoint)
    {
        _endpoint = endpoint;
    }

    public Task<NativeAccount> VerifyAccountAsync(string token, CancellationToken cancellationToken)
    {
        return ReadAsync(token, async client =>
        {
            var user = await client.User.Current().ConfigureAwait(false);
            return new NativeAccount(user.Id, user.Login);
        }, cancellationToken);
    }

    public Task<NativeRepository> FindRepositoryAsync(string fullName, string token, CancellationToken cancellationToken)
    {
        var segments = RepositoryConnection.ParseProjectPath(fullName, 2, 2);
        return ReadAsync(token, async client => Map(await client.Repository.Get(segments[0], segments[1]).ConfigureAwait(false)),
            cancellationToken);
    }

    public Task<NativeRepository> GetRepositoryAsync(long id, string token, CancellationToken cancellationToken)
    {
        return ReadAsync(token, async client => Map(await client.Repository.Get(id).ConfigureAwait(false)), cancellationToken);
    }

    public Task<string> GetTargetRevisionAsync(long id, string branch, string token, CancellationToken cancellationToken)
    {
        return ReadAsync(token, async client =>
        {
            var result = await client.Repository.Branch.Get(id, branch).ConfigureAwait(false);
            return result.Commit.Sha;
        }, cancellationToken);
    }

    public Task<IReadOnlyList<NativeIssue>> ListIssuesAsync(long id, string token, CancellationToken cancellationToken)
    {
        return ReadAsync<IReadOnlyList<NativeIssue>>(token, async client =>
        {
            var issues = await client.Issue.GetAllForRepository(id, new RepositoryIssueRequest() { State = ItemStateFilter.All, })
                .ConfigureAwait(false);
            return issues.Where(item => item.PullRequest is null).Select(Map).ToArray();
        }, cancellationToken);
    }

    public Task<IssueChoices> ListChoicesAsync(long id, string token, CancellationToken cancellationToken)
    {
        return ReadAsync(token, async client =>
        {
            var users = await client.Issue.Assignee.GetAllForRepository(id).ConfigureAwait(false);
            var labels = await client.Issue.Labels.GetAllForRepository(id).ConfigureAwait(false);
            var milestones = await client.Issue.Milestone.GetAllForRepository(id,
                new MilestoneRequest() { State = ItemStateFilter.All, }).ConfigureAwait(false);
            return new IssueChoices(users.Select(Map).ToArray(), labels.Select(Map).ToArray(), milestones.Select(Map).ToArray());
        }, cancellationToken);
    }

    private async Task<T> ReadAsync<T>(string token, Func<GitHubClient, Task<T>> read, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(token);
        cancellationToken.ThrowIfCancellationRequested();
        var connection = new Connection(new ProductHeaderValue("TedToolkit.DevAgents"), _endpoint);
        var client = new GitHubClient(connection) { Credentials = new(token), };
        client.SetRequestTimeout(TimeSpan.FromSeconds(30));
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
            var unauthorized = exception.StatusCode == HttpStatusCode.Unauthorized;
            var code = (int)exception.StatusCode;
            throw new ProviderReadException($"GitHub request failed (HTTP {code}). Check connection and repository permissions.",
                unauthorized, code is >= 500 or 429, code == 429 ? RetryAt(exception) : null);
        }
        catch (HttpRequestException)
        {
            throw new ProviderReadException("GitHub is temporarily unreachable.", false, true);
        }
    }

    private static DateTimeOffset RetryAt(ApiException exception)
    {
        if (exception.HttpResponse.Headers.TryGetValue("Retry-After", out var value)
            && int.TryParse(value, CultureInfo.InvariantCulture, out var seconds) && seconds >= 0)
        {
            return DateTimeOffset.UtcNow.AddSeconds(seconds);
        }

        return DateTimeOffset.UtcNow.AddMinutes(1);
    }

    private static NativeRepository Map(Repository repository)
    {
        return new(repository.Id, repository.Owner.Id, repository.FullName, repository.DefaultBranch, repository.HasIssues);
    }

    private static NativeAccount Map(User user)
    {
        return new(user.Id, user.Login);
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
            issue.Milestone is { } milestone ? Map(milestone) : null, issue.UpdatedAt ?? issue.CreatedAt);
    }
}