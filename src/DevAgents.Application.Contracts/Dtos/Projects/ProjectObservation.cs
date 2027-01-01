// -----------------------------------------------------------------------
// <copyright file="ProjectObservation.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Text.Json.Serialization;

namespace DevAgents.Application.Contracts.Dtos;

public sealed record ProjectObservation(ProjectRegistration Registration, GuidanceObservation? Guidance, IssueObservation Issues,
    string? Diagnostic)
{
    public ProjectPresentation? Presentation { get; init; }

    public bool IsRefreshing { get; init; }

    public bool IsStartupPreview { get; init; }

    public ProjectSetupObservation? Setup { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public ReviewObservation? Reviews { get; init; }
}