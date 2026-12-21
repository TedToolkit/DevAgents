// -----------------------------------------------------------------------
// <copyright file="TaskSource.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Text.Json.Serialization;

namespace TedToolkit.DevAgents.Application.Contracts.Dtos;

public sealed record TaskSource(TaskIssueSelection Source, IReadOnlyList<TaskCoverage> Coverage,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IssueDefinitionReference? Definition = null);