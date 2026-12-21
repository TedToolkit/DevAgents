// -----------------------------------------------------------------------
// <copyright file="WorkspaceCacheJsonContext.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Text.Json.Serialization;

using TedToolkit.DevAgents.Application.Workspaces;

namespace TedToolkit.DevAgents.Infrastructure.Workspaces;

[JsonSourceGenerationOptions(
    PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase,
    UseStringEnumConverter = true)]
[JsonSerializable(typeof(WorkspaceObservationCache))]
internal sealed partial class WorkspaceCacheJsonContext : JsonSerializerContext;