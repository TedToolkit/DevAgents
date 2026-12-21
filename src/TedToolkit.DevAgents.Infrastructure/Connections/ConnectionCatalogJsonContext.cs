// -----------------------------------------------------------------------
// <copyright file="ConnectionCatalogJsonContext.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Text.Json.Serialization;

using TedToolkit.DevAgents.Application.Connections;

namespace TedToolkit.DevAgents.Infrastructure.Connections;

[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase, WriteIndented = true,
    RespectRequiredConstructorParameters = true, RespectNullableAnnotations = true,
    UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow, UseStringEnumConverter = true, AllowDuplicateProperties = false)]
[JsonSerializable(typeof(ConnectionCatalog))]
internal sealed partial class ConnectionCatalogJsonContext : JsonSerializerContext;