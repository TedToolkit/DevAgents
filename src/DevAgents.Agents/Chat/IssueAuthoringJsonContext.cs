// -----------------------------------------------------------------------
// <copyright file="IssueAuthoringJsonContext.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Text.Json.Serialization;

namespace DevAgents.Agents.Chat;

[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase,
    PropertyNameCaseInsensitive = true)]
[JsonSerializable(typeof(IssueAuthoringTurnResponse))]
[JsonSerializable(typeof(IssueAuthoringDraftResponse))]
[JsonSerializable(typeof(IssueAuthoringBatchDraftsResponse))]
[JsonSerializable(typeof(LegacyIssueAuthorProposalResponse))]
internal sealed partial class IssueAuthoringJsonContext : JsonSerializerContext;