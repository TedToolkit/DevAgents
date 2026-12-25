// -----------------------------------------------------------------------
// <copyright file="TaskValidationResponse.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using DevAgents.Application.Contracts.Dtos;

namespace DevAgents.Agents.Validation;

public sealed record TaskValidationResponse(
    bool IsComplete,
    string Summary,
    IReadOnlyList<TaskConfirmationItem> Issues);