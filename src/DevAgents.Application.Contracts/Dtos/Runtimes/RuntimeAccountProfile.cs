// -----------------------------------------------------------------------
// <copyright file="RuntimeAccountProfile.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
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
    bool? AllowCreditsOverage = null,
    RuntimeBillingMode BillingMode = RuntimeBillingMode.SubscriptionManaged,
    string? DisplayName = null,
    string? Executable = null,
    IReadOnlyList<string>? Arguments = null,
    bool UserManagedBillingAcknowledged = false);