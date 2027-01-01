// -----------------------------------------------------------------------
// <copyright file="IProjectObjectResolver.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using DevAgents.Application.Contracts.Dtos;

namespace DevAgents.Application.Contracts.Services;

public interface IProjectObjectResolver
{
    RepositoryIdentity ResolveProject(string qualifier);

    Task<ProjectObjectResolution> ResolveAsync(string reference, RepositoryIdentity? contextProject, CancellationToken cancellationToken);
}