namespace TedToolkit.DevAgents.Application.Contracts.Dtos;

public sealed record RepositoryIssue(int Number, string Title, string Body, bool IsClosed, Uri WebUrl);