// -----------------------------------------------------------------------
// <copyright file="RuntimeUsagePopupGroup.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using DevAgents.Application.Contracts.Dtos;

namespace DevAgents.Desktop.Models;

internal sealed record RuntimeUsagePopupGroup(
    string? Title,
    IReadOnlyList<RuntimeUsagePopupRow> Rows,
    RuntimeKind? BrandRuntime = null,
    UsageIndicatorState State = UsageIndicatorState.Normal,
    string? StatusBadge = null,
    RuntimeQuotaPool Pool = RuntimeQuotaPool.Default)
{
    public bool HasTitle
    {
        get
        {
            return !string.IsNullOrWhiteSpace(Title);
        }
    }

    public bool HasBrandRuntime
    {
        get
        {
            return BrandRuntime is not null;
        }
    }

    public RuntimeKind DisplayBrandRuntime
    {
        get
        {
            return BrandRuntime ?? RuntimeKind.Gemini;
        }
    }

    public bool HasStatusBadge
    {
        get
        {
            return !string.IsNullOrWhiteSpace(StatusBadge);
        }
    }

    public bool HasHeader
    {
        get
        {
            return HasTitle || HasStatusBadge;
        }
    }

    public bool IsNormal
    {
        get
        {
            return State == UsageIndicatorState.Normal;
        }
    }

    public bool IsUsingCredits
    {
        get
        {
            return State == UsageIndicatorState.UsingCredits;
        }
    }

    public bool IsExhausted
    {
        get
        {
            return State == UsageIndicatorState.Exhausted;
        }
    }
}