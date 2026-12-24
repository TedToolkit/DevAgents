// -----------------------------------------------------------------------
// <copyright file="UpdatePersistedState.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

namespace DevAgents.Application.Updates;

public sealed record UpdatePersistedState(
    string? AnnouncedVersion = null,
    string? InstallingVersion = null,
    string? NotInstalledReason = null);