// -----------------------------------------------------------------------
// <copyright file="ITaskProjectClaim.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

namespace TedToolkit.DevAgents.Application.Tasks;

public interface ITaskProjectClaim : IAsyncDisposable
{
    TaskProjectData Data { get; }

    Task WriteAsync(TaskProjectData data, CancellationToken cancellationToken);

    Task AdmitAsync(VerifiedTaskAdmission admission, CancellationToken cancellationToken);
}