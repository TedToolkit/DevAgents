namespace TedToolkit.DevAgents.Application.Contracts.Dtos;

public sealed record AppearancePreference(
    AppearanceLanguage Language = AppearanceLanguage.System,
    AppearanceTheme Theme = AppearanceTheme.System);