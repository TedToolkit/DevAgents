// -----------------------------------------------------------------------
// <copyright file="IssueDefinitionCriterion.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Text.Json.Serialization;

namespace TedToolkit.DevAgents.Application.Contracts.Dtos;

public sealed record IssueDefinitionCriterion(string Id, string RequirementId, string Outcome, string Proof,
    [property: JsonRequired] TaskCriterionKind Kind);