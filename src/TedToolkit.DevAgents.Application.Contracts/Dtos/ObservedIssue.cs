namespace TedToolkit.DevAgents.Application.Contracts.Dtos;

public sealed record ObservedIssue(NativeIssue Issue, string Revision, bool IsCandidate);