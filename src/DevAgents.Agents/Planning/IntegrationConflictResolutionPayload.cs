// -----------------------------------------------------------------------
// <copyright file="IntegrationConflictResolutionPayload.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

namespace DevAgents.Agents.Planning;

public sealed record IntegrationConflictResolutionPayload(
    string Outcome,
    string Summary,
    string? CommitMessage = null,
    string? ConflictExplanation = null);