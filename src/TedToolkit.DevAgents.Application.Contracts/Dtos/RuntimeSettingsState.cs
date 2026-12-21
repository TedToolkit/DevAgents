namespace TedToolkit.DevAgents.Application.Contracts.Dtos;

public sealed record RuntimeSettingsState(
    RuntimeSnapshot Snapshot, RuntimePreference Preference, bool CanRunManually, bool CanRunAutomatically,
    string? DispatchDiagnostic, string? PreferenceError);