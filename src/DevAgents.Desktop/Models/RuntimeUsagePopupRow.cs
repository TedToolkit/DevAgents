// -----------------------------------------------------------------------
// <copyright file="RuntimeUsagePopupRow.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

namespace DevAgents.Desktop.Models;

internal sealed record RuntimeUsagePopupRow(
    string Label,
    string? ResetLabel,
    string RemainingLabel,
    double? RemainingPercent,
    bool IsStale,
    bool IsExhausted,
    UsageIndicatorState State = UsageIndicatorState.Normal)
{
    public bool HasResetLabel
    {
        get
        {
            return !string.IsNullOrWhiteSpace(ResetLabel);
        }
    }
}