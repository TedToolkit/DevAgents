namespace TedToolkit.DevAgents.Application.Contracts.Dtos;

public sealed record TaskProjectView(IReadOnlyList<TaskOverview> Tasks, IReadOnlyList<TaskPreparation> Preparations);