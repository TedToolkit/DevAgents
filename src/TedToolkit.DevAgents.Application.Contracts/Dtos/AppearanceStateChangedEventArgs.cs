namespace TedToolkit.DevAgents.Application.Contracts.Dtos;

public sealed class AppearanceStateChangedEventArgs(AppearanceSettingsState state) : EventArgs
{
    public AppearanceSettingsState State { get; } = state;
}