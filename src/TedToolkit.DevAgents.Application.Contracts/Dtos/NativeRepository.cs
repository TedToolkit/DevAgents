namespace TedToolkit.DevAgents.Application.Contracts.Dtos;

public sealed record NativeRepository(long Id, long OwnerId, string FullName, string DefaultBranch, bool HasIssues);