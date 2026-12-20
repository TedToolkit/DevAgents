namespace TedToolkit.DevAgents.Application.Contracts;

public sealed class RuntimeStateChangedEventArgs(RuntimeSettingsState state) : EventArgs
{
    public RuntimeSettingsState State { get; } = state;
}