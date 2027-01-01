// -----------------------------------------------------------------------
// <copyright file="AppearanceService.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Text.Json;

using DevAgents.Application.Contracts.Dtos;
using DevAgents.Application.Contracts.Services;

using TedToolkit.DependencyInjection;

namespace DevAgents.Application.Appearance;

[Singleton]
public sealed class AppearanceService : IAppearanceService, IDisposable
{
    private readonly IAppearancePreferenceStore _store;

    private readonly ISystemCultureProvider _cultureProvider;

    private readonly SemaphoreSlim _gate = new(1);

    private AppearanceSettingsState _state;

    private int _disposed;

    public AppearanceService(IAppearancePreferenceStore store, ISystemCultureProvider cultureProvider)
    {
        ArgumentNullException.ThrowIfNull(store);
        ArgumentNullException.ThrowIfNull(cultureProvider);
        _store = store;
        _cultureProvider = cultureProvider;
        var preference = new AppearancePreference();
        string? error = null;
        try
        {
            preference = store.Read();
        }
        catch (Exception exception) when (IsSettingsFailure(exception))
        {
            error = "Could not read appearance settings. Select a preference to recover.";
        }

        _state = CreateState(preference, error);
    }

    public event EventHandler<AppearanceStateChangedEventArgs>? Changed;

    public AppearanceSettingsState State
    {
        get
        {
            var state = Volatile.Read(ref _state);
            return CreateState(state.Preference, state.PreferenceError);
        }
    }

    public async Task<AppearanceSettingsState> SetPreferenceAsync(AppearancePreference preference, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(preference);
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (!Enum.IsDefined(preference.Language)
                || !Enum.IsDefined(preference.Theme)
                || !Enum.IsDefined(preference.Palette)
                || !CustomThemePalette.IsValid(preference.CustomTheme))
            {
                return Publish(CreateState(_state.Preference, "The selected appearance preference is invalid."));
            }

            try
            {
                _store.Write(preference);
                return Publish(CreateState(preference, null));
            }
            catch (Exception exception) when (IsSettingsFailure(exception))
            {
                return Publish(CreateState(_state.Preference, "Could not save appearance settings. Retry the selection."));
            }
        }
        finally
        {
            _gate.Release();
        }
    }

    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
        {
            return;
        }

        _gate.Dispose();
    }

    private AppearanceSettingsState CreateState(AppearancePreference preference, string? error)
    {
        var resolvedCulture = AppearanceCultureResolver.Resolve(preference.Language, _cultureProvider.CurrentUICulture);
        return new(preference, resolvedCulture, error);
    }

    private AppearanceSettingsState Publish(AppearanceSettingsState state)
    {
        Volatile.Write(ref _state, state);
        Changed?.Invoke(this, new AppearanceStateChangedEventArgs(state));
        return state;
    }

    private static bool IsSettingsFailure(Exception exception)
    {
        return exception is IOException or UnauthorizedAccessException or JsonException or ArgumentException;
    }

    [Singleton<IAppearanceService>]
    internal static IAppearanceService AsContract(AppearanceService service)
    {
        return service;
    }
}