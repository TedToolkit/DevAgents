// -----------------------------------------------------------------------
// <copyright file="SourceRequirement.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Text.Json.Serialization;

namespace DevAgents.Application.Contracts.Dtos;

public sealed record SourceRequirement(string Id, string Text, string? TargetBranch = null,
    [property: JsonRequired] TaskCriterionKind Kind = TaskCriterionKind.Outcome);