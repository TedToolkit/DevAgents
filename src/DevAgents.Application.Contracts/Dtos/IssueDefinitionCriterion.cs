// -----------------------------------------------------------------------
// <copyright file="IssueDefinitionCriterion.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Text.Json.Serialization;

namespace DevAgents.Application.Contracts.Dtos;

public sealed record IssueDefinitionCriterion(string Id, string RequirementId, string Outcome, string Proof,
    [property: JsonRequired] TaskCriterionKind Kind);