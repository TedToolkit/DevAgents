// -----------------------------------------------------------------------
// <copyright file="IssueDefinitionDraft.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using TedToolkit.DevAgents.Application.Contracts.Dtos;

namespace TedToolkit.DevAgents.Application.Issues;

internal sealed record IssueDefinitionDraft(string Title, string Objective, string Background,
    IReadOnlyList<string> Scope, IReadOnlyList<string> Constraints, IReadOnlyList<SourceRequirement> Requirements,
    IReadOnlyList<IssueDefinitionCriterion> AcceptanceCriteria, IReadOnlyList<string> OpenQuestions);