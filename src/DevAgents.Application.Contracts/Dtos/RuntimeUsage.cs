// -----------------------------------------------------------------------
// <copyright file="RuntimeUsage.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

namespace DevAgents.Application.Contracts.Dtos;

public sealed record RuntimeUsage(
    ObservationState State, DateTimeOffset? ObservedAt, IReadOnlyList<UsageWindow> Windows,
    bool? OrdinaryUsageAllowed, bool PaidFallbackExcluded, DateTimeOffset? BillingObservedAt = null,
    RuntimeCredits? Credits = null);