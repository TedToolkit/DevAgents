// -----------------------------------------------------------------------
// <copyright file="AgentRunResultExtensions.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using DevAgents.Application.Contracts.Dtos;

namespace DevAgents.Application.Agents;

internal static class AgentRunResultExtensions
{
    internal static string? GetCompleteResponse(this AgentRunResult result)
    {
        return result.Status == AgentRunStatus.Completed && !result.IsPartial && !string.IsNullOrWhiteSpace(result.FinalResponse)
            ? result.FinalResponse
            : null;
    }
}