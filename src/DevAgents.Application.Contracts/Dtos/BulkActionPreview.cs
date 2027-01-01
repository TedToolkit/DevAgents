// -----------------------------------------------------------------------
// <copyright file="BulkActionPreview.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

namespace DevAgents.Application.Contracts.Dtos;

public sealed record BulkActionPreview(
    BulkOperation Operation,
    IReadOnlyList<BulkActionDecision> Items,
    int EligibleCount,
    bool RequiresConfirmation,
    string? DisabledReason)
{
    public int SelectedCount
    {
        get
        {
            return Items.Count;
        }
    }

    public int IneligibleCount
    {
        get
        {
            return SelectedCount - EligibleCount;
        }
    }

    public bool IsEnabled
    {
        get
        {
            return EligibleCount > 0;
        }
    }
}