// -----------------------------------------------------------------------
// <copyright file="IUpdateStateStore.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

namespace DevAgents.Application.Updates;

public interface IUpdateStateStore
{
    UpdatePersistedState Read();

    void Write(UpdatePersistedState state);

    void RecordNotInstalled(string reason);
}