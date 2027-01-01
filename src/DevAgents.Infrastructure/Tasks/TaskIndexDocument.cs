// -----------------------------------------------------------------------
// <copyright file="TaskIndexDocument.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Text.Json.Serialization;

using DevAgents.Application.Contracts.Dtos;
using DevAgents.Application.Tasks;

namespace DevAgents.Infrastructure.Tasks;

internal sealed record TaskIndexDocument(int SchemaVersion, Guid WorkspaceId, RepositoryIdentity Project, long Revision,
    int TaskHighWater, IReadOnlyList<int> TaskIds, IReadOnlyList<Guid> PreparationIds,
    IReadOnlyList<RequirementInventory> Inventories, IReadOnlyList<ObservedIssue> IssueSnapshots,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IReadOnlyList<TaskRevisionReceipt>? RevisionReceipts = null)
{
    internal const int CURRENT_SCHEMA_VERSION = 4;
}