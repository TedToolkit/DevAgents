// -----------------------------------------------------------------------
// <copyright file="IProjectObjectResolver.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using TedToolkit.DevAgents.Application.Contracts.Dtos;

namespace TedToolkit.DevAgents.Application.Contracts.Services;

public interface IProjectObjectResolver
{
    RepositoryIdentity ResolveProject(string qualifier);

    Task<ProjectObjectResolution> ResolveAsync(string reference, RepositoryIdentity? contextProject, CancellationToken cancellationToken);
}