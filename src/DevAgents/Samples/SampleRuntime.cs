// -----------------------------------------------------------------------
// <copyright file="SampleRuntime.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using DevAgents.Application.Contracts.Dtos;
using DevAgents.Application.Contracts.Services;

namespace DevAgents.Samples;

internal sealed class SampleRuntime : IRuntimeService
{
    public event EventHandler<RuntimeStateChangedEventArgs>? Changed;

    public RuntimeSettingsState State { get; private set; } = new(
        new(RuntimeKind.Codex, RuntimeConnection.MissingRuntime, null, null, ObservationState.Unknown, null, [],
            new(ObservationState.Unknown, null, [], false, true), null), new(), false, false, null, null);

    public AgentAssignmentPreview? PreviewAssignment(AgentRoleAssignment assignment, PreferredUsageWindow? proposedWindow = null)
    {
        return null;
    }

    public Task<RuntimeSettingsState> RefreshAsync(CancellationToken cancellationToken)
    {
        return Task.FromResult(State);
    }

    public Task<RuntimeSettingsState> RefreshProfileAsync(Guid profileId, CancellationToken cancellationToken)
    {
        return Task.FromResult(State);
    }

    public Task<RuntimeSettingsState> SignInAsync(IProgress<Uri> browser, CancellationToken cancellationToken)
    {
        throw new InvalidOperationException("This operation is unavailable with sample data.");
    }

    public Task<RuntimeSettingsState> AddProfileAsync(
        RuntimeKind runtime, IProgress<Uri> browser, CancellationToken cancellationToken)
    {
        throw new InvalidOperationException("This operation is unavailable with sample data.");
    }

    public Task<RuntimeSettingsState> ReconnectProfileAsync(
        Guid profileId, IProgress<Uri> browser, CancellationToken cancellationToken)
    {
        throw new InvalidOperationException("This operation is unavailable with sample data.");
    }

    public Task<RuntimeSettingsState> RemoveProfileAsync(Guid profileId, CancellationToken cancellationToken)
    {
        throw new InvalidOperationException("This operation is unavailable with sample data.");
    }

    public Task<RuntimeSettingsState> SetPreferenceAsync(RuntimePreference preference, CancellationToken cancellationToken)
    {
        State = State with { Preference = preference };
        Changed?.Invoke(this, new(State));
        return Task.FromResult(State);
    }

    public Task<RuntimeSettingsState> SetProfileCreditsOverageAsync(
        Guid profileId, bool allowCreditsOverage, CancellationToken cancellationToken)
    {
        throw new InvalidOperationException("This operation is unavailable with sample data.");
    }

    public Task<RuntimeSettingsState> SaveExternalProfileAsync(
        RuntimeAccountProfile profile, CancellationToken cancellationToken)
    {
        throw new InvalidOperationException("This operation is unavailable with sample data.");
    }

    public Task MonitorAsync(CancellationToken cancellationToken)
    {
        return Task.Delay(Timeout.Infinite, cancellationToken);
    }
}