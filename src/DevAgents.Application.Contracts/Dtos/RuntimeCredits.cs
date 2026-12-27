// -----------------------------------------------------------------------
// <copyright file="RuntimeCredits.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

namespace DevAgents.Application.Contracts.Dtos;

public sealed record RuntimeCredits(
    bool HasCredits,
    bool IsUnlimited,
    decimal? RemainingBalance,
    bool? OverageEnabled = null)
{
    public bool HasAvailableCredits
    {
        get
        {
            if (IsUnlimited)
            {
                return true;
            }

            if (RemainingBalance is { } balance)
            {
                return balance > 0m;
            }

            return HasCredits;
        }
    }

    public bool CanUseForOverage
    {
        get
        {
            return HasAvailableCredits && OverageEnabled is not false;
        }
    }
}