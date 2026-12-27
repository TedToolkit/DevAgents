// -----------------------------------------------------------------------
// <copyright file="IAppearanceService.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using DevAgents.Application.Contracts.Dtos;

namespace DevAgents.Application.Contracts.Services;

public interface IAppearanceService
{
    event EventHandler<AppearanceStateChangedEventArgs>? Changed;

    AppearanceSettingsState State { get; }

    Task<AppearanceSettingsState> SetPreferenceAsync(AppearancePreference preference, CancellationToken cancellationToken);
}