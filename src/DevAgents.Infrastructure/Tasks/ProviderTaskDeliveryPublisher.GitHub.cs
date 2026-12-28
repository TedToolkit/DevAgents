// -----------------------------------------------------------------------
// <copyright file="ProviderTaskDeliveryPublisher.GitHub.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;

using DevAgents.Application.Contracts.Dtos;
using DevAgents.Application.Tasks;

using Octokit;
using Octokit.Internal;

namespace DevAgents.Infrastructure.Tasks;

public sealed partial class ProviderTaskDeliveryPublisher
{
    private static async Task<DraftCandidate[]> ListGitHubCandidatesAsync(GitHubClient client, TaskPullRequestIdentity identity)
    {
        var repoId = identity.Project.RepositoryId;
        var repo = await client.Repository.Get(repoId).ConfigureAwait(false);
        var candidates = await client.PullRequest.GetAllForRepository(
            repoId,
            new PullRequestRequest()
            {
                State = ItemStateFilter.All,
                Head = $"{repo.Owner.Login}:{identity.BranchName}",
            }).ConfigureAwait(false);
        return [.. candidates.Select(GitHubCandidate),];
    }

    private async Task<TaskDraftPullRequestResult> EnsureGitHubDraftPrAsync(
        TaskDraftPullRequestRequest request, string token, CancellationToken cancellationToken)
    {
        using var adapter = CreateGitHubAdapter();
        var identity = request.Identity;
        var client = CreateGitHubClient(identity.Project, token, adapter);
        var repoId = identity.Project.RepositoryId;

        var number = request.ExistingPullRequestNumber;
        if (number is null)
        {
            var candidates = await ListGitHubCandidatesAsync(client, identity).ConfigureAwait(false);
            number = SelectDraft(identity, candidates);
        }

        PullRequest pr;
        if (number is { } existing)
        {
            await VerifyGitHubDraftAsync(client, identity, existing).ConfigureAwait(false);
            pr = await client.PullRequest.Update(
                repoId,
                existing,
                new PullRequestUpdate()
                {
                    Title = request.Title,
                    Body = request.Body,
                }).ConfigureAwait(false);
        }
        else
        {
            pr = await client.PullRequest.Create(
                repoId,
                new NewPullRequest(request.Title, identity.BranchName, identity.TargetBranch)
                {
                    Body = request.Body,
                    Draft = true,
                }).ConfigureAwait(false);
        }

        GitHubCandidate(pr).Verify(identity with { Url = identity.Url ?? new(pr.HtmlUrl), }, number ?? pr.Number);
        if (request.AssignToSelf)
        {
            await TryAssignGitHubSelfAsync(client, repoId, pr.Number, cancellationToken).ConfigureAwait(false);
        }

        return new(pr.Number, new Uri(pr.HtmlUrl), pr.Draft, pr.State.StringValue);
    }

    private static DraftCandidate GitHubCandidate(PullRequest pr)
    {
        if (pr is null)
        {
            throw Conflict("The pull request is missing.");
        }

        return new(pr.Number, pr.HtmlUrl, pr.Head?.Repository?.Id, pr.Head?.Ref, pr.Base?.Repository?.Id, pr.Base?.Ref,
            !pr.Merged && pr.State.StringValue == "open", pr.Draft, pr.Body);
    }

    private static async Task VerifyGitHubDraftAsync(
        GitHubClient client, TaskPullRequestIdentity identity, int number, bool requireDraft = true)
    {
        if (number <= 0 || identity.Url is null)
        {
            throw Conflict("The Task has no verified pull request link.");
        }

        try
        {
            var pr = await client.PullRequest.Get(identity.Project.RepositoryId, number).ConfigureAwait(false);
            GitHubCandidate(pr).Verify(identity, number, requireDraft);
        }
        catch (NotFoundException)
        {
            throw Conflict("The linked pull request was not found.");
        }
    }

    private async Task<TaskDraftPullRequestResult> MarkGitHubPrReadyAsync(
        TaskPullRequestReadyRequest request, string token, CancellationToken cancellationToken)
    {
        using var adapter = CreateGitHubAdapter();
        var identity = request.Identity;
        var client = CreateGitHubClient(identity.Project, token, adapter);
        var repoId = identity.Project.RepositoryId;

        await VerifyGitHubDraftAsync(client, identity, request.PullRequestNumber, requireDraft: false).ConfigureAwait(false);
        var updated = await client.PullRequest.Update(
            repoId,
            request.PullRequestNumber,
            new PullRequestUpdate()
            {
                Title = request.Title,
                Body = request.Body,
            }).ConfigureAwait(false);

        GitHubCandidate(updated).Verify(identity, request.PullRequestNumber, requireDraft: false);
        if (request.AssignToSelf)
        {
            await TryAssignGitHubSelfAsync(client, repoId, request.PullRequestNumber, cancellationToken).ConfigureAwait(false);
        }

        var isDraft = updated.Draft;
        if (isDraft && !string.IsNullOrWhiteSpace(updated.NodeId))
        {
            isDraft = !await MarkGitHubPullRequestReadyGraphQlAsync(
                identity.Project.ApiBaseUri, token, updated.NodeId, cancellationToken).ConfigureAwait(false);
        }

        return new(updated.Number, new Uri(updated.HtmlUrl), isDraft, updated.State.StringValue);
    }

    private async Task<TaskPullRequestStatusResult> GetGitHubPrStatusAsync(
        RepositoryIdentity project, int pullRequestNumber, string token)
    {
        using var adapter = CreateGitHubAdapter();
        var client = CreateGitHubClient(project, token, adapter);
        var repoId = project.RepositoryId;

        var pr = await client.PullRequest.Get(repoId, pullRequestNumber).ConfigureAwait(false);
        var headSha = pr.Head?.Sha;
        var (checksState, checksSummary) = await EvaluateGitHubChecksAsync(client, repoId, headSha).ConfigureAwait(false);
        var state = pr.Merged ? "merged" : pr.State.StringValue;

        return new(
            pr.Number,
            new Uri(pr.HtmlUrl),
            pr.Draft,
            state,
            pr.Merged,
            headSha,
            checksState,
            checksSummary,
            pr.Mergeable);
    }

    private async Task<TaskPullRequestMergeResult> MergeGitHubPrAsync(
        TaskPullRequestMergeRequest request, string token)
    {
        using var adapter = CreateGitHubAdapter();
        var client = CreateGitHubClient(request.Project, token, adapter);
        var repoId = request.Project.RepositoryId;

        var method = request.Mode == TaskDeliveryMode.PullRequestSquashMerge
            ? PullRequestMergeMethod.Squash
            : PullRequestMergeMethod.Merge;

        try
        {
            var result = await client.PullRequest.Merge(
                repoId,
                request.PullRequestNumber,
                new MergePullRequest()
                {
                    CommitTitle = request.CommitTitle,
                    Sha = request.ExpectedHeadSha,
                    MergeMethod = method,
                }).ConfigureAwait(false);

            if (!result.Merged)
            {
                return new(false, result.Sha, result.Message, HeadMismatchOrConflict: true);
            }

            if (request.DeleteRemoteBranch)
            {
                var pr = await client.PullRequest.Get(repoId, request.PullRequestNumber).ConfigureAwait(false);
                if (!string.IsNullOrWhiteSpace(pr.Head?.Ref))
                {
                    await DeleteGitHubBranchAsync(request.Project, pr.Head.Ref, token).ConfigureAwait(false);
                }
            }

            return new(true, result.Sha, result.Message);
        }
        catch (PullRequestNotMergeableException ex)
        {
            return new(false, null, ex.Message, HeadMismatchOrConflict: true);
        }
        catch (ApiException ex) when (ex.StatusCode is HttpStatusCode.MethodNotAllowed or HttpStatusCode.Conflict)
        {
            return new(false, null, ex.Message, HeadMismatchOrConflict: true);
        }
    }

    private async Task<bool> CloseGitHubPrAsync(
        TaskPullRequestIdentity identity, int pullRequestNumber, string? comment, string token)
    {
        var project = identity.Project;
        using var adapter = CreateGitHubAdapter();
        var client = CreateGitHubClient(project, token, adapter);
        var repoId = project.RepositoryId;

        var pr = await client.PullRequest.Get(repoId, pullRequestNumber).ConfigureAwait(false);
        if (pr.Merged || pr.State.Value != ItemState.Open)
        {
            return false;
        }

        GitHubCandidate(pr).Verify(identity, pullRequestNumber, requireDraft: false);
        if (!string.IsNullOrWhiteSpace(comment))
        {
            _ = await client.Issue.Comment.Create(repoId, pullRequestNumber, comment).ConfigureAwait(false);
        }

        var result = await client.PullRequest.Update(
            repoId,
            pullRequestNumber,
            new PullRequestUpdate() { State = ItemState.Closed, }).ConfigureAwait(false);
        return result.Number == pullRequestNumber && result.State.Value == ItemState.Closed && !result.Merged;
    }

    private async Task DeleteGitHubBranchAsync(RepositoryIdentity project, string branchName, string token)
    {
        using var adapter = CreateGitHubAdapter();
        var client = CreateGitHubClient(project, token, adapter);
        try
        {
            await client.Git.Reference.Delete(project.RepositoryId, $"heads/{branchName}").ConfigureAwait(false);
        }
        catch (NotFoundException)
        {
            // Already deleted.
        }
        catch (ApiValidationException)
        {
            // Reference does not exist.
        }
    }

    private async Task<long[]> AssignGitHubIssuesToSelfAsync(
        RepositoryIdentity project, long[] issueNumbers, string token)
    {
        using var adapter = CreateGitHubAdapter();
        var client = CreateGitHubClient(project, token, adapter);
        var repo = await client.Repository.Get(project.RepositoryId).ConfigureAwait(false);
        var user = await client.User.Current().ConfigureAwait(false);
        var assigned = new List<long>(issueNumbers.Length);
        foreach (var number in issueNumbers)
        {
            try
            {
                _ = await client.Issue.Assignee.AddAssignees(
                    repo.Owner.Login, repo.Name, number, new AssigneesUpdate([user.Login,])).ConfigureAwait(false);
                assigned.Add(number);
            }
            catch (ApiException)
            {
                // Best-effort assignment; do not block Task execution if permissions restrict assignees.
            }
        }

        return [.. assigned,];
    }

    private async Task UnassignGitHubIssuesFromSelfAsync(
        RepositoryIdentity project, long[] issueNumbers, string token)
    {
        using var adapter = CreateGitHubAdapter();
        var client = CreateGitHubClient(project, token, adapter);
        var repo = await client.Repository.Get(project.RepositoryId).ConfigureAwait(false);
        var user = await client.User.Current().ConfigureAwait(false);
        foreach (var number in issueNumbers)
        {
            try
            {
                _ = await client.Issue.Assignee.RemoveAssignees(
                    repo.Owner.Login, repo.Name, number, new AssigneesUpdate([user.Login,])).ConfigureAwait(false);
            }
            catch (ApiException)
            {
                // Best-effort cleanup.
            }
        }
    }

    private HttpClientAdapter CreateGitHubAdapter()
    {
        var adapter = new HttpClientAdapter(() => new SocketsHttpHandler()
        {
            PooledConnectionLifetime = TimeSpan.FromMinutes(10),
            AutomaticDecompression = DecompressionMethods.All,
        });
        adapter.SetRequestTimeout(_options.GitHubApiTimeout);
        return adapter;
    }

    private static GitHubClient CreateGitHubClient(RepositoryIdentity project, string token, HttpClientAdapter adapter)
    {
        var connection = new Connection(
            new("DevAgents"),
            project.ApiBaseUri,
            new InMemoryCredentialStore(new Credentials(token)),
            adapter,
            new SimpleJsonSerializer());
        return new(connection);
    }

    private static async Task TryAssignGitHubSelfAsync(
        GitHubClient client, long repoId, int issueOrPrNumber, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        try
        {
            var repo = await client.Repository.Get(repoId).ConfigureAwait(false);
            var user = await client.User.Current().ConfigureAwait(false);
            _ = await client.Issue.Assignee.AddAssignees(
                repo.Owner.Login, repo.Name, issueOrPrNumber, new AssigneesUpdate([user.Login,])).ConfigureAwait(false);
        }
        catch (ApiException)
        {
            // Best-effort self-assignment.
        }
    }

    private static async Task<(TaskPullRequestChecksState State, string? Summary)> EvaluateGitHubChecksAsync(
        GitHubClient client, long repoId, string? headSha)
    {
        if (string.IsNullOrWhiteSpace(headSha))
        {
            return (TaskPullRequestChecksState.None, null);
        }

        var checkRuns = await client.Check.Run.GetAllForReference(repoId, headSha).ConfigureAwait(false);
        var combined = await client.Repository.Status.GetCombined(repoId, headSha).ConfigureAwait(false);

        var totalRuns = checkRuns.TotalCount;
        var totalStatuses = combined.TotalCount;
        if (totalRuns == 0 && totalStatuses == 0)
        {
            return (TaskPullRequestChecksState.None, "No CI checks configured.");
        }

        foreach (var run in checkRuns.CheckRuns)
        {
            if (run.Status.Value == CheckStatus.Completed)
            {
                var conclusion = run.Conclusion?.StringValue;
                if (string.Equals(conclusion, "failure", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(conclusion, "timed_out", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(conclusion, "cancelled", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(conclusion, "action_required", StringComparison.OrdinalIgnoreCase))
                {
                    return (TaskPullRequestChecksState.Failed, $"Check `{run.Name}` ended with `{conclusion}`.");
                }
            }
            else
            {
                return (TaskPullRequestChecksState.Pending, $"Check `{run.Name}` is `{run.Status.StringValue}`.");
            }
        }

        if (combined.TotalCount > 0)
        {
            if (combined.State.Value is CommitState.Failure or CommitState.Error)
            {
                return (TaskPullRequestChecksState.Failed, $"Commit status is `{combined.State.StringValue}`.");
            }

            if (combined.State.Value == CommitState.Pending)
            {
                return (TaskPullRequestChecksState.Pending, "Commit status checks are pending.");
            }
        }

        return (TaskPullRequestChecksState.Passed, $"{totalRuns + totalStatuses} CI check(s) passed.");
    }

    private async Task<bool> MarkGitHubPullRequestReadyGraphQlAsync(
        Uri apiBaseUri, string token, string nodeId, CancellationToken cancellationToken)
    {
        var graphqlUri = ResolveGitHubGraphQlUri(apiBaseUri);
        using var http = new HttpClient() { Timeout = _options.GitHubApiTimeout, };
        using var request = new HttpRequestMessage(HttpMethod.Post, graphqlUri);
        request.Headers.Authorization = new("Bearer", token);
        request.Headers.UserAgent.Add(new ProductInfoHeaderValue("DevAgents", "1.0"));

        var payload = JsonSerializer.Serialize(new
        {
            query = "mutation($id: ID!) { markPullRequestReadyForReview(input: { pullRequestId: $id }) { pullRequest { isDraft } } }",
            variables = new { id = nodeId, },
        });
        request.Content = new StringContent(payload, Encoding.UTF8, "application/json");

        using var response = await http.SendAsync(request, cancellationToken).ConfigureAwait(false);
        if (!response.IsSuccessStatusCode)
        {
            return false;
        }

        using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false));
        return !doc.RootElement.TryGetProperty("errors", out _);
    }

    private static Uri ResolveGitHubGraphQlUri(Uri apiBaseUri)
    {
        if (string.Equals(apiBaseUri.Host, "api.github.com", StringComparison.OrdinalIgnoreCase))
        {
            return new("https://api.github.com/graphql");
        }

        var raw = apiBaseUri.AbsoluteUri.TrimEnd('/');
        if (raw.EndsWith("/api/v3", StringComparison.OrdinalIgnoreCase))
        {
            return new(raw[..^3] + "/graphql");
        }

        return new(apiBaseUri.GetLeftPart(UriPartial.Authority).TrimEnd('/') + "/api/graphql");
    }
}