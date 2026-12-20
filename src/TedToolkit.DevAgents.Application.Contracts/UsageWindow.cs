namespace TedToolkit.DevAgents.Application.Contracts;

public sealed record UsageWindow(string Bucket, string Name, double? UsedPercent, int? DurationMinutes, DateTimeOffset? ResetsAt);