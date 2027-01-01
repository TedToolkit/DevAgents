// -----------------------------------------------------------------------
// <copyright file="BatchDefinitionDraft.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using DevAgents.Application.Contracts.Dtos;

namespace DevAgents.Application.Issues;

internal sealed record BatchDefinitionDraft(TaskIssueSelection Source, IssueDefinitionDraft Definition);