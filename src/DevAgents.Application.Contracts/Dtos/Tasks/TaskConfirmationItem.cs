// -----------------------------------------------------------------------
// <copyright file="TaskConfirmationItem.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

namespace DevAgents.Application.Contracts.Dtos;

public sealed record TaskConfirmationItem(
    string Question,
    string? DefaultAssumption = null,
    string? AffectedArea = null,
    long? SourceIssueId = null);