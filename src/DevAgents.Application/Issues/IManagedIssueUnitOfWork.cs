// -----------------------------------------------------------------------
// <copyright file="IManagedIssueUnitOfWork.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

namespace DevAgents.Application.Issues;

public interface IManagedIssueUnitOfWork : IAsyncDisposable
{
    ManagedProjectData Data { get; }

    Task CommitAsync(ManagedProjectData data, CancellationToken cancellationToken);
}