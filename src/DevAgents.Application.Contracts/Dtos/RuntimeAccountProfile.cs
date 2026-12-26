// -----------------------------------------------------------------------
// <copyright file="RuntimeAccountProfile.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

namespace DevAgents.Application.Contracts.Dtos;

public sealed record RuntimeAccountProfile(
    Guid Id,
    RuntimeKind Runtime,
    string? ProfileDirectory = null,
    bool IsDefaultProfile = false,
    string? AccountName = null,
    string? Plan = null,
    bool? AllowCreditsOverage = null);