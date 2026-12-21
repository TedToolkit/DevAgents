// -----------------------------------------------------------------------
// <copyright file="ChatContext.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Text.Json.Serialization;

namespace TedToolkit.DevAgents.Application.Contracts.Dtos;

public sealed record ChatContext(Guid WorkspaceId, RepositoryIdentity Project, Guid? TaskId = null, Guid? PreparationId = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] int? IssueId = null);