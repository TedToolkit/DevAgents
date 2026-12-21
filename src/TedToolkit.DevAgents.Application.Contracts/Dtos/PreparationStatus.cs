namespace TedToolkit.DevAgents.Application.Contracts.Dtos;

public enum PreparationStatus
{
    Preparing = 0,

    Prepared = 1,

    NeedsInput = 2,

    Failed = 3,

    Interrupted = 4,
}