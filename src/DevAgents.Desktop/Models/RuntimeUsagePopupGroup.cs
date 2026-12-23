// -----------------------------------------------------------------------
// <copyright file="RuntimeUsagePopupGroup.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

namespace DevAgents.Desktop.Models;

internal sealed record RuntimeUsagePopupGroup(
    string? Title,
    IReadOnlyList<RuntimeUsagePopupRow> Rows)
{
    public bool HasTitle
    {
        get
        {
            return !string.IsNullOrWhiteSpace(Title);
        }
    }
}