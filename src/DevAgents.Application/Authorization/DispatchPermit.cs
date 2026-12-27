// -----------------------------------------------------------------------
// <copyright file="DispatchPermit.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using DevAgents.Application.Contracts.Dtos;

namespace DevAgents.Application.Authorization;

public sealed record DispatchPermit
{
    internal DispatchPermit(
        in Guid workspaceInstanceId,
        in Guid projectStateId,
        RepositoryIdentity project,
        int taskId,
        int definitionRevision,
        string targetBranch,
        string workingDirectory,
        AgentEffect grantedEffects,
        bool readOnlyFrame,
        in DateTimeOffset issuedAt)
    {
        WorkspaceInstanceId = workspaceInstanceId;
        ProjectStateId = projectStateId;
        Project = project;
        TaskId = taskId;
        DefinitionRevision = definitionRevision;
        TargetBranch = targetBranch;
        WorkingDirectory = workingDirectory;
        GrantedEffects = grantedEffects;
        ReadOnlyFrame = readOnlyFrame;
        IssuedAt = issuedAt;
    }

    public Guid WorkspaceInstanceId { get; }

    public Guid ProjectStateId { get; }

    public RepositoryIdentity Project { get; }

    public int TaskId { get; }

    public int DefinitionRevision { get; }

    public string TargetBranch { get; }

    public string WorkingDirectory { get; }

    public AgentEffect GrantedEffects { get; }

    public bool ReadOnlyFrame { get; }

    public DateTimeOffset IssuedAt { get; }

    public bool AllowsWrite
    {
        get
        {
            const AgentEffect writeEffects = AgentEffect.WriteWorktreeTests
                | AgentEffect.WriteWorktreeCode
                | AgentEffect.RunVerificationScript;
            return !ReadOnlyFrame && (GrantedEffects & writeEffects) != 0;
        }
    }
}