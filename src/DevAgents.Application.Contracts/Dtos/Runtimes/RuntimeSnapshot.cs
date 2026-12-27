// -----------------------------------------------------------------------
// <copyright file="RuntimeSnapshot.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

namespace DevAgents.Application.Contracts.Dtos;

public sealed record RuntimeSnapshot(
    RuntimeKind Runtime, RuntimeConnection Connection, bool PassengerAvailable, string? AccountKey, string? Plan,
    ObservationState CatalogState, DateTimeOffset? CatalogObservedAt, IReadOnlyList<RuntimeModel> Models,
    RuntimeUsage Usage, string? Diagnostic, Guid? ProfileId = null, string? AccountName = null,
    bool IsRegistered = false,
    RuntimeBillingMode BillingMode = RuntimeBillingMode.SubscriptionManaged,
    RuntimeCapabilities? Capabilities = null)
{
    public RuntimeCapabilities EffectiveCapabilities
    {
        get
        {
            return Capabilities ?? (BillingMode == RuntimeBillingMode.UserManaged
                ? RuntimeCapabilities.ExternalAcpDefault
                : RuntimeCapabilities.OfficialSubscriptionDefault);
        }
    }
}