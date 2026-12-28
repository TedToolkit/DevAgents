// -----------------------------------------------------------------------
// <copyright file="IPlatformIssuePublisher.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using DevAgents.Application.Contracts.Dtos;

namespace DevAgents.Application.Projects;

public interface IPlatformIssuePublisher : IIssuePublisher
{
    RepositoryPlatform Platform { get; }
}