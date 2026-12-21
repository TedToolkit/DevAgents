// -----------------------------------------------------------------------
// <copyright file="IGitHubProjectProvider.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using TedToolkit.DevAgents.Application.Contracts.Dtos;

namespace TedToolkit.DevAgents.Application.Projects;

public interface IGitHubProjectProvider
{
    Task<NativeAccount> VerifyAccountAsync(string token, CancellationToken cancellationToken);

    Task<NativeRepository> FindRepositoryAsync(string fullName, string token, CancellationToken cancellationToken);

    Task<NativeRepository> GetRepositoryAsync(long id, string token, CancellationToken cancellationToken);

    Task<string> GetTargetRevisionAsync(long id, string branch, string token, CancellationToken cancellationToken);

    Task<IReadOnlyList<NativeIssue>> ListIssuesAsync(long id, string token, CancellationToken cancellationToken);

    Task<IssueChoices> ListChoicesAsync(long id, string token, CancellationToken cancellationToken);
}