namespace TedToolkit.DevAgents.Application.Contracts.Dtos;

public sealed class RuntimeStateChangedEventArgs(RuntimeSettingsState state) : EventArgs
{
    public RuntimeSettingsState State { get; } = state;
}