// -----------------------------------------------------------------------
// <copyright file="ReviewThreadEvaluation.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

namespace DevAgents.Application.Contracts.Dtos;

public sealed record ReviewThreadEvaluation(
    string ThreadId,
    ReviewThreadEvaluationStatus Status,
    string EvidenceSummary,
    bool SelectedToResolve = false,
    bool ResolvedRemotely = false);