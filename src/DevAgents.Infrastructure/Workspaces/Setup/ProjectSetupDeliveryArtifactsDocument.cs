// -----------------------------------------------------------------------
// <copyright file="ProjectSetupDeliveryArtifactsDocument.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Text.Json.Serialization;

namespace DevAgents.Infrastructure.Workspaces;

internal sealed record ProjectSetupDeliveryArtifactsDocument(
    bool Enabled = false,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IReadOnlyList<string>? IncludePatterns = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? PackagingCommand = null,
    int MaxSizeMegabytes = 512);