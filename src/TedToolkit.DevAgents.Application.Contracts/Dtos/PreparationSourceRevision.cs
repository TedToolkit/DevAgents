// -----------------------------------------------------------------------
// <copyright file="PreparationSourceRevision.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Text.Json.Serialization;

namespace TedToolkit.DevAgents.Application.Contracts.Dtos;

public sealed record PreparationSourceRevision(TaskIssueSelection Source, string SnapshotDigest, string? InventoryDigest,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IssueDefinitionReference? Definition = null);