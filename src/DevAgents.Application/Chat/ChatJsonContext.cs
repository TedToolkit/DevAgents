// -----------------------------------------------------------------------
// <copyright file="ChatJsonContext.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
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
[JsonSerializable(typeof(ProjectDraft))]
[JsonSerializable(typeof(AggregateChatScope))]
[JsonSerializable(typeof(ChatQuestion[]))]
[JsonSerializable(typeof(ChatQuestion))]
[JsonSerializable(typeof(ChatQuestionOption))]
[JsonSerializable(typeof(ChatTabKind))]
[JsonSerializable(typeof(ChatEventKind))]
[JsonSerializable(typeof(ChatModeId))]
[JsonSerializable(typeof(ChatModeSwitchSuggestion))]
[JsonSerializable(typeof(ChatModeDefinition))]
[JsonSerializable(typeof(RuntimeKind))]
[JsonSerializable(typeof(AgentTokenUsage))]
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
[JsonSerializable(typeof(BranchAuditPlan))]
[JsonSerializable(typeof(BranchAuditCandidate))]
[JsonSerializable(typeof(BranchAuditCategory))]
[JsonSerializable(typeof(BranchAuditSeverity))]
internal sealed partial class ChatJsonContext : JsonSerializerContext;