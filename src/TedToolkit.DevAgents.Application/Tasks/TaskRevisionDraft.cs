// -----------------------------------------------------------------------
// <copyright file="TaskRevisionDraft.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Text.Json.Serialization;

using TedToolkit.DevAgents.Application.Contracts.Dtos;

namespace TedToolkit.DevAgents.Application.Tasks;

public sealed record TaskRevisionDraft(ChatContext Scope, int PreviousRevision, TaskDefinition Definition, string PayloadDigest,
    string ContextDigest, PreparationAttempt Attempt,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IReadOnlyDictionary<int, Guid>? LegacyTaskIds = null);