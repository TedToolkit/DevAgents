// -----------------------------------------------------------------------
// <copyright file="TaskValidationHandler.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using DevAgents.Application.Contracts.Dtos;

namespace DevAgents.Application.Tasks;

public delegate Task<TaskValidationResult> TaskValidationHandler(
    string root, Guid projectStateId, RepositoryIdentity project, PreparedTask task, Func<Task> enterExecution,
    CancellationToken cancellationToken);