// -----------------------------------------------------------------------
// <copyright file="ProjectContextCategoryObservation.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

namespace DevAgents.Application.Contracts.Dtos;

public sealed record ProjectContextCategoryObservation(
    ProjectContextCategory Category,
    IReadOnlyList<ProjectContextMatch> Matches,
    IReadOnlyList<string> Warnings,
    string? Prompt = null);