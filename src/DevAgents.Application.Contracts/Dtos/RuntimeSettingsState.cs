// -----------------------------------------------------------------------
// <copyright file="RuntimeSettingsState.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

namespace DevAgents.Application.Contracts.Dtos;

public sealed record RuntimeSettingsState(
    RuntimeSnapshot Snapshot, RuntimePreference Preference, bool CanRunManually, bool CanRunAutomatically,
    string? DispatchDiagnostic, string? PreferenceError, IReadOnlyList<RuntimeSnapshot>? Runtimes = null)
{
    public IReadOnlyList<RuntimeSnapshot> AllRuntimes
    {
        get
        {
            return Runtimes ?? [Snapshot,];
        }
    }
}