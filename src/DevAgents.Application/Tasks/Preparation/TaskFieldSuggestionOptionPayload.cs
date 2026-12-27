// -----------------------------------------------------------------------
// <copyright file="TaskFieldSuggestionOptionPayload.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using DevAgents.Application.Contracts.Dtos;

namespace DevAgents.Application.Tasks;

internal sealed record TaskFieldSuggestionOptionPayload(
    string Label,
    string Rationale,
    string? SuggestedText,
    IReadOnlyList<string>? SuggestedList,
    IReadOnlyList<TaskCriterion>? SuggestedCriteria);