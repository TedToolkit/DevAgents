namespace TedToolkit.DevAgents.Application.Contracts.Dtos;

public sealed record AppearanceSettingsState(
    AppearancePreference Preference,
    string ResolvedCulture,
    string? PreferenceError);