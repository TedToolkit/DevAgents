// -----------------------------------------------------------------------
// <copyright file="RuntimeUsagePopupRow.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

namespace DevAgents.Desktop.Models;

internal sealed record RuntimeUsagePopupRow(
    string Label,
    string? ResetLabel,
    string RemainingLabel,
    double? RemainingPercent,
    bool IsStale)
{
    public bool HasResetLabel
    {
        get
        {
            return !string.IsNullOrWhiteSpace(ResetLabel);
        }
    }
}