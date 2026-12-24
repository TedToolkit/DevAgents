// -----------------------------------------------------------------------
// <copyright file="TaskWorkspaceContext.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using DevAgents.Application.Contracts.Dtos;

namespace DevAgents.Application.Tasks;

internal sealed record TaskWorkspaceContext(Guid WorkspaceId, string Root, ProjectRegistration Registration, string ManifestRevision,
    object Slot, string CredentialFingerprint, Guid CredentialId, string WorkingDirectory, IReadOnlyList<ObservedIssue> Sources,
    TaskBranchContext Target, string? RepositoryDefaultBranch = null);