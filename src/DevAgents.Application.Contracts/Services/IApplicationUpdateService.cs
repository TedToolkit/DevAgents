// -----------------------------------------------------------------------
// <copyright file="IApplicationUpdateService.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using DevAgents.Application.Contracts.Dtos;

namespace DevAgents.Application.Contracts.Services;

public interface IApplicationUpdateService
{
    event EventHandler<ApplicationUpdateStateChangedEventArgs>? Changed;

    event EventHandler? RestartShutdownRequested;

    ApplicationUpdateState State { get; }

    Task<ApplicationUpdateState> CheckForUpdatesAsync(bool userInitiated, CancellationToken cancellationToken);

    Task<ApplicationUpdateState> DownloadAvailableUpdateAsync(CancellationToken cancellationToken);

    Task<ApplicationUpdateActionResult> RequestRestartToUpdateAsync(CancellationToken cancellationToken);

    Task<ApplicationUpdateState> SetPreferenceAsync(ApplicationUpdatePreference preference, CancellationToken cancellationToken);

    Task MonitorAsync(CancellationToken cancellationToken);

    void PrepareForWindowClose();

    void InstallPendingOnExit();
}