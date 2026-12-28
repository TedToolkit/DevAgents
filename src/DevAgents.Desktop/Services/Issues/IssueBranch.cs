// -----------------------------------------------------------------------
// <copyright file="IssueBranch.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using DevAgents.Application.Contracts.Dtos;

namespace DevAgents.Desktop.Services;

internal sealed class IssueBranch(ObservedIssue item, IssueBranch? parent, int rowIndex)
{
    public ObservedIssue Item { get; } = item;

    public IssueBranch? Parent { get; } = parent;

    public int RowIndex { get; } = rowIndex;

    public int Depth { get; } = parent is null ? 0 : parent.Depth + 1;

    public bool HasChildren { get; internal set; }
}