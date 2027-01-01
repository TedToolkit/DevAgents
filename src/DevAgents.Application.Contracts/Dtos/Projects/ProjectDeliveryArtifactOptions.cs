// -----------------------------------------------------------------------
// <copyright file="ProjectDeliveryArtifactOptions.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Text.Json.Serialization;

namespace DevAgents.Application.Contracts.Dtos;

public sealed record ProjectDeliveryArtifactOptions(
    bool Enabled = false,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IReadOnlyList<string>? IncludePatterns = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? PackagingCommand = null,
    int MaxSizeMegabytes = ProjectDeliveryArtifactOptions.DEFAULT_MAX_SIZE_MEGABYTES)
{
    public const int DEFAULT_MAX_SIZE_MEGABYTES = 512;
}