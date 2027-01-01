// -----------------------------------------------------------------------
// <copyright file="ProviderTaskDeliveryPublisher.Identity.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using DevAgents.Application.Contracts.Dtos;
using DevAgents.Application.Tasks;

namespace DevAgents.Infrastructure.Tasks;

public sealed partial class ProviderTaskDeliveryPublisher
{
    public async Task VerifyBranchAccessAsync(
        TaskPullRequestIdentity identity, int? number, string token, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(token);
        cancellationToken.ThrowIfCancellationRequested();
        ValidateIdentity(identity);

        if (identity.Project.Provider == RepositoryPlatform.GitHub)
        {
            using var adapter = ProviderHttp.CreateGitHubAdapter(_options.GitHubApiTimeout);
            var client = ProviderHttp.CreateGitHubClient(identity.Project.ApiBaseUri, token, adapter);
            var candidates = await ListGitHubCandidatesAsync(client, identity).ConfigureAwait(false);
            if (SelectBranchOwner(identity, number, candidates) is { } owner)
            {
                await VerifyGitHubDraftAsync(client, identity, owner, requireDraft: number is null).ConfigureAwait(false);
            }

            return;
        }

        if (identity.Project.Provider == RepositoryPlatform.GitLab)
        {
            var client = CreateGitLabClient(identity.Project, token);
            var mrClient = client.GetMergeRequest(checked((int)identity.Project.RepositoryId));
            var candidates = await ListGitLabCandidatesAsync(mrClient, identity, cancellationToken).ConfigureAwait(false);
            if (SelectBranchOwner(identity, number, candidates) is { } owner)
            {
                await VerifyGitLabDraftAsync(mrClient, identity, owner, cancellationToken, requireDraft: number is null)
                    .ConfigureAwait(false);
            }

            return;
        }

        throw new NotSupportedException($"Unsupported platform {identity.Project.Provider}.");
    }

    private static int? SelectBranchOwner(TaskPullRequestIdentity identity, int? number, DraftCandidate[] candidates)
    {
        var expected = number ?? SelectDraft(identity, candidates);
        if (expected is null)
        {
            return null;
        }

        // A push or deletion affects every open proposal sharing this source, even those targeting other branches.
        var owners = candidates.Where(candidate => candidate.Open
            && !candidate.IsOtherSourceProject(identity)
            && (string.IsNullOrWhiteSpace(candidate.SourceBranch) || candidate.SourceBranch == identity.BranchName)).Take(2).ToArray();
        if (owners is not [var owner])
        {
            throw Conflict("Cannot confirm exclusive use of the source branch.");
        }

        owner.Verify(identity, expected.Value, requireDraft: number is null);
        return expected;
    }

    private static InvalidOperationException Conflict(string reason)
    {
        return new($"Cannot publish the Task draft. {reason} Reconcile the Task delivery with the provider before retrying.");
    }

    private static void ValidateIdentity(TaskPullRequestIdentity identity)
    {
        ArgumentNullException.ThrowIfNull(identity);
        if (identity.TaskId > 0 && identity.Project.RepositoryId > 0
            && !string.IsNullOrWhiteSpace(identity.BranchName) && !string.IsNullOrWhiteSpace(identity.TargetBranch))
        {
            return;
        }

        throw Conflict("The Task or repository identity is incomplete.");
    }

    private static int? SelectDraft(TaskPullRequestIdentity identity, IReadOnlyList<DraftCandidate> candidates)
    {
        if (identity.Url is null && candidates.All(candidate => candidate.IsOtherSourceProject(identity)))
        {
            return null;
        }

        var matches = candidates.Where(candidate => candidate.MatchesBranches(identity)).Take(2).ToArray();
        if (matches is not [var draft])
        {
            throw Conflict("Expected one matching proposal for the source and target repositories and branches.");
        }

        draft.Verify(identity, draft.Number);
        return draft.Number;
    }

    private sealed record DraftCandidate(
        int Number, string? Url, long? SourceProject, string? SourceBranch, long? TargetProject, string? TargetBranch,
        bool Open, bool Draft, string? Body)
    {
        public bool IsOtherSourceProject(TaskPullRequestIdentity identity)
        {
            return SourceProject is > 0 && SourceProject != identity.Project.RepositoryId;
        }

        public bool MatchesBranches(TaskPullRequestIdentity identity)
        {
            return SourceProject == identity.Project.RepositoryId && TargetProject == identity.Project.RepositoryId
                && string.Equals(SourceBranch, identity.BranchName, StringComparison.Ordinal)
                && string.Equals(TargetBranch, identity.TargetBranch, StringComparison.Ordinal);
        }

        public void Verify(TaskPullRequestIdentity identity, int expectedNumber, bool requireDraft = true)
        {
            var validState = Open && (!requireDraft || Draft);
            if (Number <= 0 || Number != expectedNumber || !validState || !MatchesBranches(identity))
            {
                throw Conflict("The proposal number, state or branches do not match the expected delivery.");
            }

            // A public Task reference can be copied. Only the Task's locally recorded URL establishes ownership.
            if (identity.Url is not { IsAbsoluteUri: true, } linked || !Uri.TryCreate(Url, UriKind.Absolute, out var remote)
                || !linked.Equals(remote) || !IsProjectUrl(identity.Project, remote))
            {
                throw Conflict("The proposal does not match a trusted Task delivery URL.");
            }

            var header = FormattableString.Invariant($"## Summary\n\nTask `&{identity.TaskId}`\n");
            if (Body?.ReplaceLineEndings("\n").StartsWith(header, StringComparison.Ordinal) == true)
            {
                return;
            }

            throw Conflict("The proposal is missing the expected Task reference.");
        }

        private bool IsProjectUrl(RepositoryIdentity project, Uri remote)
        {
            var api = project.ApiBaseUri;
            var gitHub = project.Provider == RepositoryPlatform.GitHub;
            var authority = gitHub && api.IsDefaultPort && api.Host == "api.github.com" ? "github.com" : api.Authority;
            var prefix = api.AbsolutePath.TrimEnd('/');
            var suffix = gitHub ? "/api/v3" : "/api/v4";
            if (prefix.EndsWith(suffix, StringComparison.OrdinalIgnoreCase))
            {
                prefix = prefix[..^suffix.Length];
            }

            var path = FormattableString.Invariant($"{(gitHub ? "/pull/" : "/-/merge_requests/")}{Number}");
            return remote.Scheme == api.Scheme && remote.Authority.Equals(authority, StringComparison.OrdinalIgnoreCase)
                && remote.AbsolutePath.StartsWith(prefix + "/", StringComparison.Ordinal)
                && remote.AbsolutePath.EndsWith(path, StringComparison.Ordinal);
        }
    }
}