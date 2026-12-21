namespace TedToolkit.DevAgents.Application.Contracts.Dtos;

public sealed record RuntimeSnapshot(
    RuntimeKind Runtime, RuntimeConnection Connection, bool PassengerAvailable, string? AccountKey, string? Plan,
    ObservationState CatalogState, DateTimeOffset? CatalogObservedAt, IReadOnlyList<RuntimeModel> Models,
    RuntimeUsage Usage, string? Diagnostic);