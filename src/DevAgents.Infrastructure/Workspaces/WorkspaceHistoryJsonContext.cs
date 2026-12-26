// -----------------------------------------------------------------------
// <copyright file="WorkspaceHistoryJsonContext.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Text.Json.Serialization;

using DevAgents.Application.Contracts.Dtos;

namespace DevAgents.Infrastructure.Workspaces;

[JsonSerializable(typeof(string[]))]
[JsonSerializable(typeof(WorkspaceHistoryEntry[]))]
[JsonSerializable(typeof(Dictionary<string, WorkspaceScopeOverrides>))]
internal sealed partial class WorkspaceHistoryJsonContext : JsonSerializerContext;