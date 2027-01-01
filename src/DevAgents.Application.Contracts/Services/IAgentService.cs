// -----------------------------------------------------------------------
// <copyright file="IAgentService.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using DevAgents.Application.Contracts.Dtos;

namespace DevAgents.Application.Contracts.Services;

public interface IAgentService
{
    Task<AgentRunResult> AnalyzeAsync(
        string workingDirectory, string prompt, IProgress<AgentRunEvent>? progress, CancellationToken cancellationToken);
}