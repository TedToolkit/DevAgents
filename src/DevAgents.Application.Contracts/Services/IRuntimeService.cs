// -----------------------------------------------------------------------
// <copyright file="IRuntimeService.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using DevAgents.Application.Contracts.Dtos;

namespace DevAgents.Application.Contracts.Services;

public interface IRuntimeService
{
    event EventHandler<RuntimeStateChangedEventArgs>? Changed;

    RuntimeSettingsState State { get; }

    AgentAssignmentPreview? PreviewAssignment(AgentRoleAssignment assignment, PreferredUsageWindow? proposedWindow = null);

    Task<RuntimeSettingsState> RefreshAsync(CancellationToken cancellationToken);

    Task<RuntimeSettingsState> RefreshProfileAsync(Guid profileId, CancellationToken cancellationToken);

    Task<RuntimeSettingsState> SignInAsync(IProgress<Uri> browser, CancellationToken cancellationToken);

    Task<RuntimeSettingsState> AddProfileAsync(
        RuntimeKind runtime, IProgress<Uri> browser, CancellationToken cancellationToken);

    Task<RuntimeSettingsState> ReconnectProfileAsync(
        Guid profileId, IProgress<Uri> browser, CancellationToken cancellationToken);

    Task<RuntimeSettingsState> RemoveProfileAsync(Guid profileId, CancellationToken cancellationToken);

    Task<RuntimeSettingsState> SetPreferenceAsync(RuntimePreference preference, CancellationToken cancellationToken);

    Task<RuntimeSettingsState> SetProfileCreditsOverageAsync(
        Guid profileId, bool allowCreditsOverage, CancellationToken cancellationToken);

    Task<RuntimeSettingsState> SaveExternalProfileAsync(
        RuntimeAccountProfile profile, CancellationToken cancellationToken);

    Task MonitorAsync(CancellationToken cancellationToken);
}