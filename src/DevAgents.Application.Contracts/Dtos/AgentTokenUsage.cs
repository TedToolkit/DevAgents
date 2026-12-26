// -----------------------------------------------------------------------
// <copyright file="AgentTokenUsage.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

namespace DevAgents.Application.Contracts.Dtos;

public sealed record AgentTokenUsage(
    long? InputTokens = null,
    long? OutputTokens = null,
    long? ThinkingTokens = null,
    long? CachedInputTokens = null,
    long? TotalTokens = null)
{
    public long? EffectiveTotal
    {
        get
        {
            if (TotalTokens is > 0)
            {
                return TotalTokens;
            }

            if (InputTokens is null && OutputTokens is null && ThinkingTokens is null)
            {
                return TotalTokens;
            }

            return (InputTokens ?? 0) + (OutputTokens ?? 0) + (ThinkingTokens ?? 0);
        }
    }
}