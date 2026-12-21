namespace TedToolkit.DevAgents.Application.Contracts.Dtos;

public enum IssueSyncState
{
    Pending = 0,

    Fresh = 1,

    Stale = 2,

    Unavailable = 3,

    Disconnected = 4,
}