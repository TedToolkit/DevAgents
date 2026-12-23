// -----------------------------------------------------------------------
// <copyright file="IRuntimeService.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using DevAgents.Application.Contracts.Dtos;

namespace DevAgents.Application.Contracts.Services;

public interface IRuntimeService
{
    event EventHandler<RuntimeStateChangedEventArgs>? Changed;

    RuntimeSettingsState State { get; }

    Task<RuntimeSettingsState> RefreshAsync(CancellationToken cancellationToken);

    Task<RuntimeSettingsState> RefreshAsync(RuntimeKind runtime, CancellationToken cancellationToken);

    Task<RuntimeSettingsState> RefreshProfileAsync(Guid profileId, CancellationToken cancellationToken);

    Task<RuntimeSettingsState> SignInAsync(IProgress<Uri> browser, CancellationToken cancellationToken);

    Task<RuntimeSettingsState> SignInAsync(RuntimeKind runtime, IProgress<Uri> browser, CancellationToken cancellationToken);

    Task<RuntimeSettingsState> AddProfileAsync(
        RuntimeKind runtime, string? displayName, IProgress<Uri> browser, CancellationToken cancellationToken);

    Task<RuntimeSettingsState> ReconnectProfileAsync(
        Guid profileId, IProgress<Uri> browser, CancellationToken cancellationToken);

    Task<RuntimeSettingsState> RenameProfileAsync(
        Guid profileId, string? displayName, CancellationToken cancellationToken);

    Task<RuntimeSettingsState> RemoveProfileAsync(Guid profileId, CancellationToken cancellationToken);

    Task<RuntimeSettingsState> SetPreferenceAsync(RuntimePreference preference, CancellationToken cancellationToken);

    Task MonitorAsync(CancellationToken cancellationToken);
}