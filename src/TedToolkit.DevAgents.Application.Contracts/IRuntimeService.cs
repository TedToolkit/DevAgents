namespace TedToolkit.DevAgents.Application.Contracts;

public interface IRuntimeService
{
    event EventHandler<RuntimeStateChangedEventArgs>? Changed;

    RuntimeSettingsState State { get; }

    Task<RuntimeSettingsState> RefreshAsync(CancellationToken cancellationToken);

    Task<RuntimeSettingsState> SignInAsync(IProgress<Uri> browser, CancellationToken cancellationToken);

    Task<RuntimeSettingsState> SetPreferenceAsync(RuntimePreference preference, CancellationToken cancellationToken);

    Task MonitorAsync(CancellationToken cancellationToken);
}