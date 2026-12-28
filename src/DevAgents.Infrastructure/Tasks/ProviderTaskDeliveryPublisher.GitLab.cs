// -----------------------------------------------------------------------
// <copyright file="ProviderTaskDeliveryPublisher.GitLab.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using DevAgents.Application.Contracts.Dtos;
using DevAgents.Application.Tasks;

using NGitLab;
using NGitLab.Models;

namespace DevAgents.Infrastructure.Tasks;

public sealed partial class ProviderTaskDeliveryPublisher
{
    private static Task<DraftCandidate[]> ListGitLabCandidatesAsync(
        IMergeRequestClient mrClient, TaskPullRequestIdentity identity, in CancellationToken cancellationToken)
    {
        return Task.Run(
            () => mrClient.Get(new MergeRequestQuery() { SourceBranch = identity.BranchName, })
                .Select(GitLabCandidate).ToArray(),
            cancellationToken);
    }

    private static async Task<TaskDraftPullRequestResult> EnsureGitLabDraftMrAsync(
        TaskDraftPullRequestRequest request, string token, CancellationToken cancellationToken)
    {
        var identity = request.Identity;
        var client = CreateGitLabClient(identity.Project, token);
        var mrClient = client.GetMergeRequest(checked((int)identity.Project.RepositoryId));
        var draftTitle = EnsureGitLabDraftPrefix(request.Title);
        var number = request.ExistingPullRequestNumber;
        if (number is null)
        {
            var candidates = await ListGitLabCandidatesAsync(mrClient, identity, cancellationToken).ConfigureAwait(false);
            number = SelectDraft(identity, candidates);
        }

        var selfId = request.AssignToSelf
            ? await TryGetGitLabSelfIdAsync(client, cancellationToken).ConfigureAwait(false)
            : null;
        if (number is { } existingIid)
        {
            await VerifyGitLabDraftAsync(mrClient, identity, existingIid, cancellationToken).ConfigureAwait(false);
            var updated = await Task.Run(
                () => mrClient.Update(existingIid, new MergeRequestUpdate()
                {
                    Title = draftTitle,
                    Description = request.Body,
                    AssigneeId = selfId,
                }),
                cancellationToken).ConfigureAwait(false);
            GitLabCandidate(updated).Verify(identity, existingIid);
            return new((int)updated.Iid, new Uri(updated.WebUrl), updated.Draft, updated.State);
        }

        var created = await Task.Run(
            () => mrClient.Create(new MergeRequestCreate()
            {
                SourceBranch = identity.BranchName,
                TargetBranch = identity.TargetBranch,
                Title = draftTitle,
                Description = request.Body,
                AssigneeId = selfId,
            }),
            cancellationToken).ConfigureAwait(false);
        GitLabCandidate(created).Verify(identity with { Url = new(created.WebUrl), }, checked((int)created.Iid));
        return new((int)created.Iid, new Uri(created.WebUrl), created.Draft, created.State);
    }

    private static DraftCandidate GitLabCandidate(MergeRequest mr)
    {
        if (mr is null)
        {
            throw Conflict("The merge request is missing.");
        }

        return new(checked((int)mr.Iid), mr.WebUrl, mr.SourceProjectId, mr.SourceBranch, mr.TargetProjectId, mr.TargetBranch,
            mr.ProjectId == mr.TargetProjectId && mr.State == "opened", mr.Draft, mr.Description);
    }

    private static async Task VerifyGitLabDraftAsync(
        IMergeRequestClient client, TaskPullRequestIdentity identity, int number, CancellationToken cancellationToken,
        bool requireDraft = true)
    {
        if (number <= 0 || identity.Url is null)
        {
            throw Conflict("The Task has no verified merge request link.");
        }

        try
        {
            var mr = await client.GetByIidAsync(number, new(), cancellationToken).ConfigureAwait(false);
            GitLabCandidate(mr).Verify(identity, number, requireDraft);
        }
        catch (GitLabException exception) when (exception.StatusCode == System.Net.HttpStatusCode.NotFound)
        {
            throw Conflict("The linked merge request was not found.");
        }
    }

    private static async Task<TaskDraftPullRequestResult> MarkGitLabMrReadyAsync(
        TaskPullRequestReadyRequest request, string token, CancellationToken cancellationToken)
    {
        var identity = request.Identity;
        var client = CreateGitLabClient(identity.Project, token);
        var mrClient = client.GetMergeRequest(checked((int)identity.Project.RepositoryId));
        var readyTitle = StripGitLabDraftPrefix(request.Title);
        var selfId = request.AssignToSelf
            ? await TryGetGitLabSelfIdAsync(client, cancellationToken).ConfigureAwait(false)
            : null;

        await VerifyGitLabDraftAsync(mrClient, identity, request.PullRequestNumber, cancellationToken, requireDraft: false)
            .ConfigureAwait(false);
        var updated = await Task.Run(
            () => mrClient.Update(request.PullRequestNumber, new MergeRequestUpdate()
            {
                Title = readyTitle,
                Description = request.Body,
                AssigneeId = selfId,
            }),
            cancellationToken).ConfigureAwait(false);

        GitLabCandidate(updated).Verify(identity, request.PullRequestNumber, requireDraft: false);
        return new((int)updated.Iid, new Uri(updated.WebUrl), updated.Draft, updated.State);
    }

    private static async Task<TaskPullRequestStatusResult> GetGitLabMrStatusAsync(
        RepositoryIdentity project, int pullRequestNumber, string token, CancellationToken cancellationToken)
    {
        var client = CreateGitLabClient(project, token);
        var mrClient = client.GetMergeRequest((int)project.RepositoryId);
        var mr = await Task.Run(() => mrClient[pullRequestNumber], cancellationToken).ConfigureAwait(false);
        var isMerged = string.Equals(mr.State, "merged", StringComparison.OrdinalIgnoreCase);

        var (checksState, checksSummary) = EvaluateGitLabPipeline(mr.HeadPipeline);
        return new(
            (int)mr.Iid,
            new Uri(mr.WebUrl),
            mr.Draft,
            mr.State,
            isMerged,
            mr.Sha,
            checksState,
            checksSummary,
            !mr.HasConflicts);
    }

    private static async Task<TaskPullRequestMergeResult> MergeGitLabMrAsync(
        TaskPullRequestMergeRequest request, string token, CancellationToken cancellationToken)
    {
        var client = CreateGitLabClient(request.Project, token);
        var mrClient = client.GetMergeRequest((int)request.Project.RepositoryId);

        try
        {
            var merged = await Task.Run(
                () => mrClient.Accept(
                    request.PullRequestNumber,
                    new MergeRequestMerge()
                    {
                        Sha = request.ExpectedHeadSha,
                        Squash = request.Mode == TaskDeliveryMode.PullRequestSquashMerge,
                        ShouldRemoveSourceBranch = request.DeleteRemoteBranch,
                        MergeCommitMessage = request.CommitTitle,
                    }),
                cancellationToken).ConfigureAwait(false);

            return new(
                string.Equals(merged.State, "merged", StringComparison.OrdinalIgnoreCase),
                merged.MergeCommitSha,
                $"MR !{merged.Iid} merged.");
        }
        catch (GitLabException ex)
        {
            return new(false, null, ex.Message, HeadMismatchOrConflict: true);
        }
    }

    private static async Task<bool> CloseGitLabMrAsync(
        TaskPullRequestIdentity identity, int pullRequestNumber, string? comment, string token,
        CancellationToken cancellationToken)
    {
        var project = identity.Project;
        var client = CreateGitLabClient(project, token);
        var mrClient = client.GetMergeRequest((int)project.RepositoryId);
        var mr = await Task.Run(() => mrClient[pullRequestNumber], cancellationToken).ConfigureAwait(false);
        if (!string.Equals(mr.State, "opened", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        GitLabCandidate(mr).Verify(identity, pullRequestNumber, requireDraft: false);
        if (!string.IsNullOrWhiteSpace(comment))
        {
            var notes = mrClient.Comments(pullRequestNumber);
            _ = await Task.Run(() => notes.Add(new MergeRequestCommentCreate() { Body = comment, }), cancellationToken)
                .ConfigureAwait(false);
        }

        var result = await Task.Run(
            () => mrClient.Update(pullRequestNumber, new MergeRequestUpdate() { NewState = "close", }),
            cancellationToken).ConfigureAwait(false);
        return result.Iid == pullRequestNumber && result.State == "closed";
    }

    private static async Task DeleteGitLabBranchAsync(
        RepositoryIdentity project, string branchName, string token, CancellationToken cancellationToken)
    {
        var client = CreateGitLabClient(project, token);
        var repoClient = client.GetRepository((int)project.RepositoryId);
        try
        {
            await Task.Run(() => repoClient.Branches.Delete(branchName), cancellationToken).ConfigureAwait(false);
        }
        catch (GitLabException)
        {
            // Ignore already-deleted branches.
        }
    }

    private static async Task<long[]> AssignGitLabIssuesToSelfAsync(
        RepositoryIdentity project, long[] issueNumbers, string token, CancellationToken cancellationToken)
    {
        var client = CreateGitLabClient(project, token);
        var selfId = await TryGetGitLabSelfIdAsync(client, cancellationToken).ConfigureAwait(false);
        if (selfId is not { } userId)
        {
            return Array.Empty<long>();
        }

        var assigned = new List<long>(issueNumbers.Length);
        foreach (var iid in issueNumbers)
        {
            try
            {
                var issue = await Task.Run(
                    () => client.Issues.Get((int)project.RepositoryId, iid), cancellationToken).ConfigureAwait(false);
                var existingIds = issue.Assignees?.Select(a => a.Id).ToList() ?? [];
                if (!existingIds.Contains(userId))
                {
                    existingIds.Add(userId);
                    _ = await Task.Run(
                        () => client.Issues.Edit(new IssueEdit()
                        {
                            ProjectId = project.RepositoryId,
                            IssueId = iid,
                            AssigneeIds = [.. existingIds,],
                        }),
                        cancellationToken).ConfigureAwait(false);
                }

                assigned.Add(iid);
            }
            catch (GitLabException)
            {
                // Best-effort assignment.
            }
        }

        return [.. assigned,];
    }

    private static async Task UnassignGitLabIssuesFromSelfAsync(
        RepositoryIdentity project, long[] issueNumbers, string token, CancellationToken cancellationToken)
    {
        var client = CreateGitLabClient(project, token);
        var selfId = await TryGetGitLabSelfIdAsync(client, cancellationToken).ConfigureAwait(false);
        if (selfId is not { } userId)
        {
            return;
        }

        foreach (var iid in issueNumbers)
        {
            try
            {
                var issue = await Task.Run(
                    () => client.Issues.Get((int)project.RepositoryId, iid), cancellationToken).ConfigureAwait(false);
                var remaining = issue.Assignees?.Select(a => a.Id).Where(id => id != userId).ToArray() ?? Array.Empty<long>();
                _ = await Task.Run(
                    () => client.Issues.Edit(new IssueEdit()
                    {
                        ProjectId = project.RepositoryId,
                        IssueId = iid,
                        AssigneeIds = remaining,
                    }),
                    cancellationToken).ConfigureAwait(false);
            }
            catch (GitLabException)
            {
                // Best-effort cleanup.
            }
        }
    }

    private static GitLabClient CreateGitLabClient(RepositoryIdentity project, string token)
    {
        return new(project.ApiBaseUri.AbsoluteUri.TrimEnd('/'), token);
    }

    private static async Task<long?> TryGetGitLabSelfIdAsync(GitLabClient client, CancellationToken cancellationToken)
    {
        try
        {
            var user = await client.Users.GetCurrentUserAsync(cancellationToken).ConfigureAwait(false);
            return user.Id;
        }
        catch (GitLabException)
        {
            return null;
        }
    }

    private static string EnsureGitLabDraftPrefix(string title)
    {
        return title.StartsWith("Draft:", StringComparison.OrdinalIgnoreCase)
            ? title
            : $"Draft: {title}";
    }

    private static string StripGitLabDraftPrefix(string title)
    {
        var trimmed = title.TrimStart();
        if (trimmed.StartsWith("Draft:", StringComparison.OrdinalIgnoreCase))
        {
            return trimmed["Draft:".Length..].TrimStart();
        }

        if (trimmed.StartsWith("WIP:", StringComparison.OrdinalIgnoreCase))
        {
            return trimmed["WIP:".Length..].TrimStart();
        }

        return trimmed;
    }

    private static (TaskPullRequestChecksState State, string? Summary) EvaluateGitLabPipeline(Pipeline? pipeline)
    {
        if (pipeline is null)
        {
            return (TaskPullRequestChecksState.None, "No CI pipeline configured.");
        }

        return pipeline.Status switch
        {
            JobStatus.Success => (TaskPullRequestChecksState.Passed, "GitLab pipeline passed."),
            JobStatus.Failed or JobStatus.Canceled => (TaskPullRequestChecksState.Failed, $"GitLab pipeline `{pipeline.Status}`."),
            JobStatus.Running or JobStatus.Pending or JobStatus.Created =>
                (TaskPullRequestChecksState.Pending, $"GitLab pipeline `{pipeline.Status}`."),
            _ => (TaskPullRequestChecksState.None, $"GitLab pipeline `{pipeline.Status}`."),
        };
    }
}