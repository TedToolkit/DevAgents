// -----------------------------------------------------------------------
// <copyright file="RuntimeSnapshot.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

namespace DevAgents.Application.Contracts.Dtos;

public sealed record RuntimeSnapshot(
    RuntimeKind Runtime, RuntimeConnection Connection, bool PassengerAvailable, string? AccountKey, string? Plan,
    ObservationState CatalogState, DateTimeOffset? CatalogObservedAt, IReadOnlyList<RuntimeModel> Models,
    RuntimeUsage Usage, string? Diagnostic, Guid? ProfileId = null, string? ProfileName = null, string? AccountName = null,
    bool IsRegistered = false);