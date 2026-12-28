// -----------------------------------------------------------------------
// <copyright file="ITaskDeliveryDiffReader.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using DevAgents.Application.Contracts.Dtos;

namespace DevAgents.Application.Tasks;

public interface ITaskDeliveryDiffReader
{
    Task<TaskDeliveryDiffSummary> ReadSummaryAsync(
        string checkout,
        TaskDeliveryRecord delivery,
        int taskId,
        CancellationToken cancellationToken);

    Task<TaskDeliveryFileDiff> ReadFileDiffAsync(
        string checkout,
        TaskDeliveryRecord delivery,
        int taskId,
        string filePath,
        bool loadFull,
        CancellationToken cancellationToken);
}