// -----------------------------------------------------------------------
// <copyright file="TaskProjectView.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

namespace DevAgents.Application.Contracts.Dtos;

public sealed record TaskProjectView(IReadOnlyList<TaskOverview> Tasks, IReadOnlyList<TaskPreparation> Preparations,
    IReadOnlyList<ObservedIssue> IssueSnapshots, IReadOnlyList<RequirementInventory> Inventories);