// -----------------------------------------------------------------------
// <copyright file="IssueDefinitionDraft.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using DevAgents.Application.Contracts.Dtos;

namespace DevAgents.Application.Issues;

internal sealed record IssueDefinitionDraft(string Title, string Objective, string Background,
    IReadOnlyList<string> Scope, IReadOnlyList<string> Constraints, IReadOnlyList<SourceRequirement> Requirements,
    IReadOnlyList<IssueDefinitionCriterion> AcceptanceCriteria, IReadOnlyList<string> OpenQuestions,
    string? NoTaskReason = null);