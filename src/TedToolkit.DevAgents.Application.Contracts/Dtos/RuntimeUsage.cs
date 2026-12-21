namespace TedToolkit.DevAgents.Application.Contracts.Dtos;

public sealed record RuntimeUsage(
    ObservationState State, DateTimeOffset? ObservedAt, IReadOnlyList<UsageWindow> Windows,
    bool? OrdinaryUsageAllowed, bool PaidFallbackExcluded, DateTimeOffset? BillingObservedAt = null);