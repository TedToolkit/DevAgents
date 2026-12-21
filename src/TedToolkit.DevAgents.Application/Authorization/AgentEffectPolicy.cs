// -----------------------------------------------------------------------
// <copyright file="AgentEffectPolicy.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

namespace TedToolkit.DevAgents.Application.Authorization;

internal static class AgentEffectPolicy
{
    internal const AgentEffect CHAT_AGENT = AgentEffect.ReadRepositoryRevision | AgentEffect.InspectSemanticCode
        | AgentEffect.ReadRemoteProvider;

    internal const AgentEffect HOST_DECISIONS = AgentEffect.ReviseTaskDefinition | AgentEffect.WriteRemoteIssueOrComment;

    internal static AgentEffect Intersect(AgentEffect stage, AgentEffect project, AgentEffect approval, AgentEffect suspended)
    {
        return stage & project & approval & ~suspended & (CHAT_AGENT | HOST_DECISIONS);
    }

    internal static bool Allows(AgentEffect effect, AgentEffect stage, AgentEffect project, AgentEffect approval,
        AgentEffect suspended = AgentEffect.None)
    {
        return effect != AgentEffect.None && (Intersect(stage, project, approval, suspended) & effect) == effect;
    }
}