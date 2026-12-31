// -----------------------------------------------------------------------
// <copyright file="TaskWorkspaceContext.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using DevAgents.Application.Contracts.Dtos;

namespace DevAgents.Application.Tasks;

internal sealed record TaskWorkspaceContext(Guid WorkspaceId, string Root, ProjectRegistration Registration,
    object Slot, string CredentialFingerprint, Guid CredentialId, string WorkingDirectory, IReadOnlyList<ObservedIssue> Sources,
    TaskBranchContext Target, string? RepositoryDefaultBranch = null, TaskDispatchSources? DispatchSources = null);