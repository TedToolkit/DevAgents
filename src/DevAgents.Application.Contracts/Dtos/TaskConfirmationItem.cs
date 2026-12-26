// -----------------------------------------------------------------------
// <copyright file="TaskConfirmationItem.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

namespace DevAgents.Application.Contracts.Dtos;

public sealed record TaskConfirmationItem(
    string Question,
    string? DefaultAssumption = null,
    string? AffectedArea = null,
    long? SourceIssueId = null);