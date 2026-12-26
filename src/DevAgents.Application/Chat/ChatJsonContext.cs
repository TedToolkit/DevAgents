// -----------------------------------------------------------------------
// <copyright file="ChatJsonContext.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Text.Json.Serialization;

using DevAgents.Application.Contracts.Dtos;
using DevAgents.Application.Issues;
using DevAgents.Application.Tasks;

namespace DevAgents.Application.Chat;

[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase, UseStringEnumConverter = true,
    RespectRequiredConstructorParameters = true, RespectNullableAnnotations = true,
    UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow)]
[JsonSerializable(typeof(string[]))]
[JsonSerializable(typeof(ChatMessage[]))]
[JsonSerializable(typeof(ChatQuestion[]))]
[JsonSerializable(typeof(ChatQuestion))]
[JsonSerializable(typeof(ChatQuestionOption))]
[JsonSerializable(typeof(ChatTabKind))]
[JsonSerializable(typeof(ChatEventKind))]
[JsonSerializable(typeof(ChatActionEvent))]
[JsonSerializable(typeof(ChatActionEventDetail))]
[JsonSerializable(typeof(ChatActionEventDetail[]))]
[JsonSerializable(typeof(ManagedReview))]
[JsonSerializable(typeof(ManagedReview[]))]
[JsonSerializable(typeof(WorkspaceScopeOverrides))]
[JsonSerializable(typeof(TaskDefinition))]
[JsonSerializable(typeof(TaskPreparation))]
[JsonSerializable(typeof(TaskRevisionDraft))]
[JsonSerializable(typeof(NativeIssue[]))]
[JsonSerializable(typeof(IssueAuthorProposal))]
[JsonSerializable(typeof(IssueDefinition))]
[JsonSerializable(typeof(NativeIssueDiscussion))]
internal sealed partial class ChatJsonContext : JsonSerializerContext;