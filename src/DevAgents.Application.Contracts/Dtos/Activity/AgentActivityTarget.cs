// -----------------------------------------------------------------------
// <copyright file="AgentActivityTarget.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

namespace DevAgents.Application.Contracts.Dtos;

/// <summary>Identifies the Workspace, Project, and optional object or Chat destination for an activity message.</summary>
/// <param name="WorkspaceRoot"></param>
/// <param name="ProjectStateId"></param>
/// <param name="Project"></param>
/// <param name="ProjectName"></param>
/// <param name="ObjectKind"></param>
/// <param name="ObjectId"></param>
/// <param name="PreviewTaskId"></param>
/// <param name="PreparationId"></param>
/// <param name="ProposalId"></param>
/// <param name="ProposalRevision"></param>
/// <param name="OpenChat"></param>
public sealed record AgentActivityTarget(
    string WorkspaceRoot,
    Guid ProjectStateId,
    RepositoryIdentity Project,
    string ProjectName,
    ProjectObjectKind? ObjectKind = null,
    int? ObjectId = null,
    int? PreviewTaskId = null,
    Guid? PreparationId = null,
    Guid? ProposalId = null,
    int? ProposalRevision = null,
    bool OpenChat = false);