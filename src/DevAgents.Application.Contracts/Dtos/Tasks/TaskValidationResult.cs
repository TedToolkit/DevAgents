// -----------------------------------------------------------------------
// <copyright file="TaskValidationResult.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

namespace DevAgents.Application.Contracts.Dtos;

public sealed record TaskValidationResult(
    bool IsComplete,
    string Summary,
    IReadOnlyList<TaskConfirmationItem> Issues,
    bool UsedAiReview,
    bool ReusedCachedProof = false,
    bool AlreadyRunning = false);