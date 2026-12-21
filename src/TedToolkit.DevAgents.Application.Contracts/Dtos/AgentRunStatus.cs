namespace TedToolkit.DevAgents.Application.Contracts.Dtos;

public enum AgentRunStatus
{
    Completed = 0,

    Failed = 1,

    Canceled = 2,

    Interrupted = 3,

    Unknown = 4,

    UsageLimited = 5,
}