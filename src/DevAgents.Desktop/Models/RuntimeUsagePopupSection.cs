// -----------------------------------------------------------------------
// <copyright file="RuntimeUsagePopupSection.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using DevAgents.Application.Contracts.Dtos;

namespace DevAgents.Desktop.Models;

internal sealed record RuntimeUsagePopupSection(
    RuntimeKind Runtime,
    string Title,
    string? AccountSubtitle,
    IReadOnlyList<RuntimeUsagePopupGroup> Groups,
    string? EmptyMessage)
{
    public bool HasAccountSubtitle
    {
        get
        {
            return !string.IsNullOrWhiteSpace(AccountSubtitle);
        }
    }

    public bool HasGroups
    {
        get
        {
            return Groups.Count > 0;
        }
    }

    public bool HasEmptyMessage
    {
        get
        {
            return !HasGroups && !string.IsNullOrWhiteSpace(EmptyMessage);
        }
    }
}