// -----------------------------------------------------------------------
// <copyright file="IRuntimePreferenceStore.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using DevAgents.Application.Contracts.Dtos;

namespace DevAgents.Application.Runtimes;

public interface IRuntimePreferenceStore
{
    RuntimePreference Read();

    void Write(RuntimePreference preference);

    IReadOnlyList<RuntimeAccountProfile> ReadKnownProfiles()
    {
        return [];
    }

    void WriteKnownProfiles(IReadOnlyList<RuntimeAccountProfile> profiles)
    {
    }
}