// -----------------------------------------------------------------------
// <copyright file="IBulkActionService.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using DevAgents.Application.Contracts.Dtos;

namespace DevAgents.Application.Contracts.Services;

public interface IBulkActionService
{
    IReadOnlyList<BulkActionPreview> Preview(IReadOnlyList<BulkActionTarget> targets);

    Task<IReadOnlyList<BulkActionItemResult>> ExecuteAsync(
        BulkActionPreview preview, bool confirmed, ITaskService tasks, IReviewWorkflowService reviews,
        TaskPreparationGranularity granularity, IProgress<BulkActionProgress>? progress, CancellationToken cancellationToken);
}