// -----------------------------------------------------------------------
// <copyright file="AggregateChatScope.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Text.Json.Serialization;

namespace DevAgents.Application.Contracts.Dtos;

public sealed record AggregateChatScope(
    string? WorkspacePath = null,
    RepositoryPlatform? Provider = null,
    string? Server = null,
    string? GroupPath = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] ChatTabKind? Tab = null);