// -----------------------------------------------------------------------
// <copyright file="WorkspaceProjectPreview.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Text.Json.Serialization;

namespace DevAgents.Application.Contracts.Dtos;

public sealed record WorkspaceProjectPreview(ProjectObservation Project, IReadOnlyList<ManagedIssue> ManagedIssues,
    IReadOnlyList<PreparedTask> Tasks, IReadOnlyList<ManagedReview> Reviews)
{
    [JsonIgnore]
    public Guid? CredentialGeneration { get; init; }
}