// -----------------------------------------------------------------------
// <copyright file="IDesktopPreferenceService.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using DevAgents.Application.Contracts.Dtos;

namespace DevAgents.Application.Contracts.Services;

public interface IDesktopPreferenceService
{
    event EventHandler<DesktopPreferenceChangedEventArgs>? Changed;

    DesktopPreferenceState State { get; }

    Task<DesktopPreferenceState> SetPreferenceAsync(DesktopPreference preference, CancellationToken cancellationToken);
}