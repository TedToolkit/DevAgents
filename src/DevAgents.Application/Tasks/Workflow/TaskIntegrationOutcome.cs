// -----------------------------------------------------------------------
// <copyright file="TaskIntegrationOutcome.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

namespace DevAgents.Application.Tasks;

internal sealed record TaskIntegrationOutcome(
    bool Completed,
    bool BounceBackConflict = false,
    IntegrationConflictKind ConflictKind = IntegrationConflictKind.None,
    string? NewTargetSha = null,
    string? OldBaseSha = null,
    string? CandidateSha = null,
    IReadOnlyList<string>? ConflictingFiles = null,
    string? FailureDigest = null,
    string? UpstreamSummary = null,
    string? UpstreamDiff = null,
    bool DeferredWaitingForChecks = false,
    bool AwaitingOwner = false)
{
    public static TaskIntegrationOutcome Done()
    {
        return new(true);
    }

    public static TaskIntegrationOutcome Escalated()
    {
        return new(false);
    }

    public static TaskIntegrationOutcome Deferred()
    {
        return new(Completed: false, DeferredWaitingForChecks: true);
    }

    public static TaskIntegrationOutcome BounceBack(
        IntegrationConflictKind kind,
        string newTargetSha,
        string oldBaseSha,
        string candidateSha,
        IReadOnlyList<string> conflictingFiles,
        string? failureDigest = null,
        string? upstreamSummary = null,
        string? upstreamDiff = null)
    {
        return new(
            Completed: false,
            BounceBackConflict: true,
            ConflictKind: kind,
            NewTargetSha: newTargetSha,
            OldBaseSha: oldBaseSha,
            CandidateSha: candidateSha,
            ConflictingFiles: conflictingFiles,
            FailureDigest: failureDigest,
            UpstreamSummary: upstreamSummary,
            UpstreamDiff: upstreamDiff);
    }
}