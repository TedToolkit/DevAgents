// -----------------------------------------------------------------------
// <copyright file="ChatProjectJsonContext.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Text.Json.Serialization;

using TedToolkit.DevAgents.Application.Chat;
using TedToolkit.DevAgents.Application.Contracts.Dtos;

namespace TedToolkit.DevAgents.Infrastructure.Chat;

[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase, UseStringEnumConverter = true,
    RespectRequiredConstructorParameters = true, RespectNullableAnnotations = true,
    UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow)]
[JsonSerializable(typeof(ChatProjectData))]
[JsonSerializable(typeof(PendingIssuePublication[]))]
[JsonSerializable(typeof(RepositoryIdentity))]
[JsonSerializable(typeof(Dictionary<Guid, string>), TypeInfoPropertyName = "PublicationLocations")]
internal sealed partial class ChatProjectJsonContext : JsonSerializerContext;