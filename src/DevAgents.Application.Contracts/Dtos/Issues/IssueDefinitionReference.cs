// -----------------------------------------------------------------------
// <copyright file="IssueDefinitionReference.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

namespace DevAgents.Application.Contracts.Dtos;

/// <summary>The exact version of an Issue Definition consumed during Task planning.</summary>
/// <param name="IssueId"></param>
/// <param name="Version"></param>
/// <param name="Source"></param>
/// <param name="Digest"></param>
public sealed record IssueDefinitionReference(int IssueId, int Version, TaskIssueSelection Source, string Digest);