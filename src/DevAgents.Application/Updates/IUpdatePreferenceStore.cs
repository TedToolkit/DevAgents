// -----------------------------------------------------------------------
// <copyright file="IUpdatePreferenceStore.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using DevAgents.Application.Contracts.Dtos;

namespace DevAgents.Application.Updates;

public interface IUpdatePreferenceStore
{
    ApplicationUpdatePreference Read();

    void Write(ApplicationUpdatePreference preference);
}