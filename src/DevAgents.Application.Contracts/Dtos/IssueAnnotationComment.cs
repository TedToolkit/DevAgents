// -----------------------------------------------------------------------
// <copyright file="IssueAnnotationComment.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Text.Json.Serialization;

namespace DevAgents.Application.Contracts.Dtos;

public sealed record IssueAnnotationComment(Guid Id, string SourceRevision, string Quote, string Markdown,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] int? TextOffset = null);