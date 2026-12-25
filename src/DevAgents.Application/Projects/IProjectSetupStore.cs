// -----------------------------------------------------------------------
// <copyright file="IProjectSetupStore.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using DevAgents.Application.Contracts.Dtos;

namespace DevAgents.Application.Projects;

public interface IProjectSetupStore
{
    Task<ProjectSetupConfiguration?> ReadAsync(string checkout, CancellationToken cancellationToken);

    Task WriteAsync(string checkout, ProjectSetupConfiguration configuration, CancellationToken cancellationToken);
}
