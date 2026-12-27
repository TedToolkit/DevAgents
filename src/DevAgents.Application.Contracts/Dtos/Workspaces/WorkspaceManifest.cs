// -----------------------------------------------------------------------
// <copyright file="WorkspaceManifest.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Text.Json.Serialization;

namespace DevAgents.Application.Contracts.Dtos;

public sealed record WorkspaceManifest(int SchemaVersion, Guid WorkspaceId, IReadOnlyList<ProjectRegistration> Projects,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IReadOnlyList<ProviderConnection>? Connections = null);