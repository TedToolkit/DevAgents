// -----------------------------------------------------------------------
// <copyright file="AllowsTests.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using TedToolkit.DevAgents.Application.Authorization;

namespace TedToolkit.DevAgents.Tests.AgentEffectPolicyTests;

internal sealed class AllowsTests
{
    /// <summary>Requires every grant, denies suspended and unsupported effects, and permanently excludes Agent credential access.</summary>
    [Test]
    [Arguments(AgentEffect.WriteRemoteIssueOrComment, AgentEffect.WriteRemoteIssueOrComment, AgentEffect.WriteRemoteIssueOrComment,
        AgentEffect.None, true)]
    [Arguments(AgentEffect.WriteRemoteIssueOrComment, AgentEffect.ReadRemoteProvider, AgentEffect.WriteRemoteIssueOrComment,
        AgentEffect.None, false)]
    [Arguments(AgentEffect.None, AgentEffect.WriteRemoteIssueOrComment, AgentEffect.WriteRemoteIssueOrComment,
        AgentEffect.None, false)]
    [Arguments(AgentEffect.WriteRemoteIssueOrComment, AgentEffect.WriteRemoteIssueOrComment, AgentEffect.None,
        AgentEffect.None, false)]
    [Arguments(AgentEffect.WriteRemoteIssueOrComment, AgentEffect.WriteRemoteIssueOrComment, AgentEffect.WriteRemoteIssueOrComment,
        AgentEffect.WriteRemoteIssueOrComment, false)]
    public async Task RequiresCurrentIntersectionAsync(AgentEffect stage, AgentEffect project, AgentEffect approval, AgentEffect suspended,
        bool allowed)
    {
        await Assert.That(AgentEffectPolicy.Allows(AgentEffect.WriteRemoteIssueOrComment, stage, project, approval, suspended))
            .IsEqualTo(allowed);
    }

    /// <summary>Even overlapping grants cannot authorize a credential or an unsupported effect.</summary>
    [Test]
    [Arguments(AgentEffect.HostCredentialAccess)]
    [Arguments((AgentEffect)64)]
    public async Task HardDenialAsync(AgentEffect effect)
    {
        await Assert.That(AgentEffectPolicy.Allows(effect, effect, effect, effect)).IsFalse();
    }
}