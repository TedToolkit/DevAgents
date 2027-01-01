// -----------------------------------------------------------------------
// <copyright file="IRepositoryService.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using DevAgents.Application.Contracts.Dtos;

namespace DevAgents.Application.Contracts.Services;

public interface IRepositoryService
{
    string DefaultApiAddress(RepositoryPlatform platform);

    Task<RepositorySnapshot> InspectAsync(
        RepositoryPlatform platform, string apiAddress, string project, string credentialVariable, CancellationToken cancellationToken);
}