// -----------------------------------------------------------------------
// <copyright file="TaskFieldSuggestionOption.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

namespace DevAgents.Application.Contracts.Dtos;

public sealed record TaskFieldSuggestionOption(
    string Label,
    string Rationale,
    string? SuggestedText = null,
    IReadOnlyList<string>? SuggestedList = null,
    IReadOnlyList<TaskCriterion>? SuggestedCriteria = null);