// -----------------------------------------------------------------------
// <copyright file="PreparationReceipt.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Text.Json.Serialization;

namespace TedToolkit.DevAgents.Application.Contracts.Dtos;

public sealed record PreparationReceipt(int SchemaVersion, Guid Id, Guid RequestId, Guid WorkspaceId, RepositoryIdentity Project,
    DateTimeOffset VerifiedAt, IReadOnlyList<PreparationSourceRevision> Sources, IReadOnlyList<PreparationTarget> Targets,
    string? AttemptDigest, IReadOnlyList<PreparationTaskRevision> TaskRevisions)
{
    [JsonIgnore]
    public IReadOnlyList<PreparationCheck> Checks
    {
        get
        {
            return [PreparationCheck.SourceAuthority, PreparationCheck.TargetContext, PreparationCheck.Coverage,
                PreparationCheck.UniqueIdentityAndIntent, PreparationCheck.PrerequisiteGraph,
                TaskRevisions.Count > 0 ? PreparationCheck.AtomicAdmission : PreparationCheck.AtomicPreparation,
                AttemptDigest is not null ? PreparationCheck.StructuredPlannerResult : PreparationCheck.ExistingCoverage,];
        }
    }
}