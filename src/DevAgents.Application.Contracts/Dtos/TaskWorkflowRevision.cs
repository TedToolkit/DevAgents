// -----------------------------------------------------------------------
// <copyright file="TaskWorkflowRevision.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Text.Json.Serialization;

namespace DevAgents.Application.Contracts.Dtos;

public sealed record TaskWorkflowRevision(int Revision, int DefinitionRevision, IReadOnlyList<TaskWorkflowStage> Stages,
    IReadOnlyList<TaskImplementationSlice> Slices,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] TaskWorkflowProfile? Profile = null);