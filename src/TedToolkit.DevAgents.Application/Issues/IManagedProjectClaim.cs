// -----------------------------------------------------------------------
// <copyright file="IManagedProjectClaim.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

namespace TedToolkit.DevAgents.Application.Issues;

public interface IManagedProjectClaim : IAsyncDisposable
{
    ManagedProjectData Data { get; }

    Task WriteAsync(ManagedProjectData data, CancellationToken cancellationToken);
}