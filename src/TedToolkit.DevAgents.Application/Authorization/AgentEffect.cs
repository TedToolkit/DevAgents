// -----------------------------------------------------------------------
// <copyright file="AgentEffect.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

namespace TedToolkit.DevAgents.Application.Authorization;

[Flags]
public enum AgentEffect
{
    None = 0,

    ReadRepositoryRevision = 1,

    InspectSemanticCode = 1 << 1,

    ReadRemoteProvider = 1 << 2,

    ReviseTaskDefinition = 1 << 3,

    WriteRemoteIssueOrComment = 1 << 4,

    HostCredentialAccess = 1 << 5,
}