// -----------------------------------------------------------------------
// <copyright file="ChatProjectJsonContext.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Text.Json.Serialization;

using DevAgents.Application.Chat;
using DevAgents.Application.Contracts.Dtos;

namespace DevAgents.Infrastructure.Chat;

[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase, UseStringEnumConverter = true,
    RespectRequiredConstructorParameters = true, RespectNullableAnnotations = true,
    UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow)]
[JsonSerializable(typeof(ChatProjectData))]
[JsonSerializable(typeof(AggregateChatHistory))]
[JsonSerializable(typeof(AggregateChatScope))]
[JsonSerializable(typeof(ChatQuestion[]))]
[JsonSerializable(typeof(ChatQuestion))]
[JsonSerializable(typeof(ChatQuestionOption))]
[JsonSerializable(typeof(ChatTabKind))]
[JsonSerializable(typeof(ChatEventKind))]
[JsonSerializable(typeof(ChatModeId))]
[JsonSerializable(typeof(ChatModeSwitchSuggestion))]
[JsonSerializable(typeof(RuntimeKind))]
[JsonSerializable(typeof(AgentTokenUsage))]
[JsonSerializable(typeof(ChatActionEvent))]
[JsonSerializable(typeof(ChatActionEventDetail))]
[JsonSerializable(typeof(ChatActionEventDetail[]))]
[JsonSerializable(typeof(PendingIssuePublication[]))]
[JsonSerializable(typeof(RepositoryIdentity))]
[JsonSerializable(typeof(Dictionary<Guid, string>), TypeInfoPropertyName = "PublicationLocations")]
internal sealed partial class ChatProjectJsonContext : JsonSerializerContext;