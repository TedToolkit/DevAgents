using TedToolkit.DevAgents.Application.Contracts.Dtos;

namespace TedToolkit.DevAgents.Application.Contracts.Services;

public interface IAppearanceService
{
    event EventHandler<AppearanceStateChangedEventArgs>? Changed;

    AppearanceSettingsState State { get; }

    Task<AppearanceSettingsState> SetPreferenceAsync(AppearancePreference preference, CancellationToken cancellationToken);
}