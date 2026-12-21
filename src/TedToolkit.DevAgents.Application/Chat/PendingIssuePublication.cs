// -----------------------------------------------------------------------
// <copyright file="PendingIssuePublication.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

namespace TedToolkit.DevAgents.Application.Chat;

/// <summary>Installation-wide record of an approved native publication whose outcome remains unresolved.</summary>
public sealed record PendingIssuePublication(Guid DecisionId, string GoalMarker, string Title, string OperationMarker,
    Guid? ProjectStateId = null, string? Checkout = null, string? PayloadDigest = null, string? ContextDigest = null,
    DateTimeOffset? ApprovedAt = null);