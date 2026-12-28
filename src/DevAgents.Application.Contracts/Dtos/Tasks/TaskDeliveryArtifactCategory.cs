// -----------------------------------------------------------------------
// <copyright file="TaskDeliveryArtifactCategory.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

namespace DevAgents.Application.Contracts.Dtos;

public enum TaskDeliveryArtifactCategory
{
    CompiledOutput = 0,

    VerificationReport = 1,

    LogsAndMedia = 2,

    DiffPatch = 3,

    Other = 4,
}