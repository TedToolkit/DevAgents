// -----------------------------------------------------------------------
// <copyright file="WorkspaceCacheJsonContext.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Text.Json.Serialization;

using DevAgents.Application.Workspaces;

namespace DevAgents.Infrastructure.Workspaces;

[JsonSourceGenerationOptions(
    PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase,
    UseStringEnumConverter = true)]
[JsonSerializable(typeof(WorkspaceObservationCache))]
internal sealed partial class WorkspaceCacheJsonContext : JsonSerializerContext;