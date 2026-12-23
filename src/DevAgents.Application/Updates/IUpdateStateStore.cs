// -----------------------------------------------------------------------
// <copyright file="IUpdateStateStore.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

namespace DevAgents.Application.Updates;

public interface IUpdateStateStore
{
    UpdatePersistedState Read();

    void Write(UpdatePersistedState state);

    void RecordNotInstalled(string reason);
}