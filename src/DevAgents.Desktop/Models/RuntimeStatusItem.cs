// -----------------------------------------------------------------------
// <copyright file="RuntimeStatusItem.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using DevAgents.Application.Contracts.Dtos;

namespace DevAgents.Desktop.Models;

internal sealed record RuntimeStatusItem(
    RuntimeKind Runtime,
    string Name,
    string ConnectionLabel,
    bool IsConnected,
    bool IsAvailableRuntime,
    bool IsStale,
    bool IsExhausted,
    bool IsSplit,
    double? PrimaryPercent,
    double? SecondaryPercent,
    string Tooltip,
    string ObservedLabel,
    string? Diagnostic,
    IReadOnlyList<RuntimeUsageRow> Windows,
    bool CanSignIn,
    Guid? ProfileId = null,
    bool IsLoading = false)
{
    public bool HasWindows
    {
        get
        {
            return Windows.Count > 0;
        }
    }

    public bool HasDiagnostic
    {
        get
        {
            return !string.IsNullOrWhiteSpace(Diagnostic);
        }
    }

    public double IndicatorOpacity
    {
        get
        {
            return IsConnected ? 1.0 : 0.52;
        }
    }
}