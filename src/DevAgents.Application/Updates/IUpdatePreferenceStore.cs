// -----------------------------------------------------------------------
// <copyright file="IUpdatePreferenceStore.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using DevAgents.Application.Contracts.Dtos;

namespace DevAgents.Application.Updates;

public interface IUpdatePreferenceStore
{
    ApplicationUpdatePreference Read();

    void Write(ApplicationUpdatePreference preference);
}