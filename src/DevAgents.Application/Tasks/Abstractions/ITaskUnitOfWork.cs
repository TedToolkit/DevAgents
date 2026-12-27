// -----------------------------------------------------------------------
// <copyright file="ITaskUnitOfWork.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

namespace DevAgents.Application.Tasks;

public interface ITaskUnitOfWork : IAsyncDisposable
{
    TaskProjectData Data { get; }

    Task CommitAsync(TaskProjectData data, CancellationToken cancellationToken);

    Task AdmitAsync(VerifiedTaskAdmission admission, CancellationToken cancellationToken);
}