// -----------------------------------------------------------------------
// <copyright file="DesktopPreferenceService.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Text.Json;

using DevAgents.Application.Contracts.Dtos;
using DevAgents.Application.Contracts.Services;

using TedToolkit.DependencyInjection;

namespace DevAgents.Application.Desktop;

[Singleton]
public sealed class DesktopPreferenceService : IDesktopPreferenceService, IDisposable
{
    private readonly IDesktopPreferenceStore _store;

    private readonly SemaphoreSlim _gate = new(1);

    private DesktopPreferenceState _state;

    private int _disposed;

    public DesktopPreferenceService(IDesktopPreferenceStore store)
    {
        ArgumentNullException.ThrowIfNull(store);
        _store = store;
        var preference = new DesktopPreference();
        string? error = null;
        try
        {
            preference = store.Read();
        }
        catch (Exception exception) when (IsSettingsFailure(exception))
        {
            error = "Could not read desktop settings. Toggle the setting to recover.";
        }

        _state = new(preference, error);
    }

    public event EventHandler<DesktopPreferenceChangedEventArgs>? Changed;

    public DesktopPreferenceState State
    {
        get
        {
            return Volatile.Read(ref _state);
        }
    }

    public async Task<DesktopPreferenceState> SetPreferenceAsync(DesktopPreference preference, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(preference);
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            try
            {
                _store.Write(preference);
                return Publish(new DesktopPreferenceState(preference, null));
            }
            catch (Exception exception) when (IsSettingsFailure(exception))
            {
                return Publish(new DesktopPreferenceState(_state.Preference, "Could not save desktop settings. Retry the change."));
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

    private DesktopPreferenceState Publish(DesktopPreferenceState state)
    {
        Volatile.Write(ref _state, state);
        Changed?.Invoke(this, new DesktopPreferenceChangedEventArgs(state));
        return state;
    }

    private static bool IsSettingsFailure(Exception exception)
    {
        return exception is IOException or UnauthorizedAccessException or JsonException or ArgumentException;
    }

    [Singleton<IDesktopPreferenceService>]
    internal static IDesktopPreferenceService AsContract(DesktopPreferenceService service)
    {
        return service;
    }
}