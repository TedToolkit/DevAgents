namespace TedToolkit.DevAgents.Application.Contracts.Dtos;

public enum RuntimeConnection
{
    Unknown = 0,

    MissingRuntime = 1,

    SignInRequired = 2,

    UnsupportedAuthentication = 3,

    Connected = 4,

    Failed = 5,
}