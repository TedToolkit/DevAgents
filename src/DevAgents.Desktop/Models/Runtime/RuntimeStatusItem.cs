// -----------------------------------------------------------------------
// <copyright file="RuntimeStatusItem.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using DevAgents.Application.Contracts.Dtos;
using DevAgents.Desktop.Services;

namespace DevAgents.Desktop.Models;

internal sealed record RuntimeStatusItem(
    RuntimeKind Runtime,
    bool IsConnected,
    bool IsStale,
    bool IsSplit,
    double? PrimaryPercent,
    double? SecondaryPercent,
    Guid? ProfileId = null,
    bool IsLoading = false,
    UsageIndicatorState State = UsageIndicatorState.Normal,
    string? Tooltip = null,
    bool IsPreferred = false,
    RuntimeQuotaPool Pool = RuntimeQuotaPool.Default)
{
    public RuntimeKind IconRuntime
    {
        get
        {
            return RuntimeUsagePresenter.PoolIcon(Runtime, Pool);
        }
    }

    public double LogoOpacity
    {
        get
        {
            return State switch
            {
                UsageIndicatorState.Unavailable => 0.45,
                UsageIndicatorState.Exhausted => 0.65,
                _ => 1.0,
            };
        }
    }
}