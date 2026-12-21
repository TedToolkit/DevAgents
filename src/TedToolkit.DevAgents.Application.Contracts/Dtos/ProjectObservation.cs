namespace TedToolkit.DevAgents.Application.Contracts.Dtos;

public sealed record ProjectObservation(ProjectRegistration Registration, GuidanceObservation? Guidance, IssueObservation Issues,
    string? Diagnostic);