// -----------------------------------------------------------------------
// <copyright file="IssueDefinitionReference.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

namespace TedToolkit.DevAgents.Application.Contracts.Dtos;

/// <summary>The exact version of an Issue Definition consumed during Task planning.</summary>
public sealed record IssueDefinitionReference(int IssueId, int Version, TaskIssueSelection Source, string Digest);