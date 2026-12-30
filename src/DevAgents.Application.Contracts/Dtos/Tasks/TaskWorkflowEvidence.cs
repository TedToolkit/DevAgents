// -----------------------------------------------------------------------
// <copyright file="TaskWorkflowEvidence.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Text.Json.Serialization;

namespace DevAgents.Application.Contracts.Dtos;

public sealed record TaskWorkflowEvidence(TaskWorkflowEvidenceKind Kind, string Summary, string? ArtifactReference,
    string? CandidateRevision,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] bool RequiresExplicitRetry = false,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] Guid? VerifiedAttemptId = null);