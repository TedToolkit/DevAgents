namespace TedToolkit.DevAgents.Application;

public sealed record RepositoryIssue(int Number, string Title, string Body, bool IsClosed, Uri WebUrl);