// -----------------------------------------------------------------------
// <copyright file="IssueDefinitionReference.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Text.Json.Serialization;

namespace DevAgents.Application.Contracts.Dtos;

/// <summary>The exact version of an Issue Definition consumed during Task planning.</summary>
public sealed record IssueDefinitionReference(int IssueId, int Version, TaskIssueSelection Source, string Digest,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] bool NoTaskRequired = false);