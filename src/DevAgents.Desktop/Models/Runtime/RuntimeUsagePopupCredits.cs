// -----------------------------------------------------------------------
// <copyright file="RuntimeUsagePopupCredits.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

namespace DevAgents.Desktop.Models;

internal sealed record RuntimeUsagePopupCredits(
    string Label,
    string? StatusLabel,
    string BalanceLabel)
{
    public bool HasStatusLabel
    {
        get
        {
            return !string.IsNullOrWhiteSpace(StatusLabel);
        }
    }
}