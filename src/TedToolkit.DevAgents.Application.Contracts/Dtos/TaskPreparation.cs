// -----------------------------------------------------------------------
// <copyright file="TaskPreparation.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

namespace TedToolkit.DevAgents.Application.Contracts.Dtos;

public sealed record TaskPreparation(Guid Id, IReadOnlyList<TaskIssueSelection> Sources, string EffectiveTarget,
    bool Queue, PreparationStatus Status, IReadOnlyList<PreparationAttempt> Attempts,
    IReadOnlyList<Guid> TaskIds, IReadOnlyList<PreparationQuestion> Questions, string? Rationale, string? Diagnostic,
    string? PlanningRevision = null, Guid? ConnectionId = null, IReadOnlyList<PreparationReceipt>? Receipts = null);