// -----------------------------------------------------------------------
// <copyright file="UpdatePersistedState.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

namespace DevAgents.Application.Updates;

public sealed record UpdatePersistedState(
    string? AnnouncedVersion = null,
    string? InstallingVersion = null,
    string? NotInstalledReason = null);