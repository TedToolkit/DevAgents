// -----------------------------------------------------------------------
// <copyright file="RowHost.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using Avalonia.Controls;

namespace DevAgents.Desktop.Controls;

/// <summary>Separates a recyclable visual from its row or metadata control in the logical tree.</summary>
internal sealed class RowHost : Control
{
    public RowHost(Control row)
    {
        Row = row;
        VisualChildren.Add(row);
    }

    public Control Row { get; }
}