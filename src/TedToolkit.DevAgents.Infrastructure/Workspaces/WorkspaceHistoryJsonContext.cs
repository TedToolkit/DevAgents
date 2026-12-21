// -----------------------------------------------------------------------
// <copyright file="WorkspaceHistoryJsonContext.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Text.Json.Serialization;

namespace TedToolkit.DevAgents.Infrastructure.Workspaces;

[JsonSerializable(typeof(string[]))]
internal sealed partial class WorkspaceHistoryJsonContext : JsonSerializerContext;