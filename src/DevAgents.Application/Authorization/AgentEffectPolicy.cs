// -----------------------------------------------------------------------
// <copyright file="AgentEffectPolicy.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

namespace DevAgents.Application.Authorization;

internal static class AgentEffectPolicy
{
    internal const AgentEffect CHAT_AGENT = AgentEffect.ReadRepositoryRevision | AgentEffect.InspectSemanticCode
        | AgentEffect.ReadRemoteProvider;

    internal const AgentEffect WORKTREE_WRITE = AgentEffect.WriteWorktreeTests | AgentEffect.WriteWorktreeCode
        | AgentEffect.RunVerificationScript;

    internal const AgentEffect REMOTE_DELIVERY = AgentEffect.WriteRemoteDraftPr | AgentEffect.MutateTargetBranch;

    internal const AgentEffect HOST_DECISIONS = AgentEffect.ReviseTaskDefinition | AgentEffect.WriteRemoteIssueOrComment;

    internal static AgentEffect Intersect(AgentEffect stage, AgentEffect project, AgentEffect approval, AgentEffect suspended)
    {
        var effective = stage & project & approval & ~suspended & ~AgentEffect.HostCredentialAccess
            & (CHAT_AGENT | WORKTREE_WRITE | REMOTE_DELIVERY | HOST_DECISIONS);
        if (suspended != AgentEffect.None)
        {
            effective &= ~(WORKTREE_WRITE | REMOTE_DELIVERY | HOST_DECISIONS);
        }

        return effective;
    }

    internal static bool Allows(AgentEffect effect, AgentEffect stage, AgentEffect project, AgentEffect approval,
        AgentEffect suspended = AgentEffect.None)
    {
        return effect != AgentEffect.None && (Intersect(stage, project, approval, suspended) & effect) == effect;
    }

    internal static void ValidateFrame(AgentEffect granted, bool readOnlyFrame)
    {
        if (!readOnlyFrame || (granted & (WORKTREE_WRITE | REMOTE_DELIVERY | HOST_DECISIONS)) == 0)
        {
            return;
        }

        throw new InvalidOperationException("A read-only frame cannot grant write or mutate effects.");
    }
}