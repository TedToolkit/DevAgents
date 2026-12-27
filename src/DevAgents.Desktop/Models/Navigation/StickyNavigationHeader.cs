// -----------------------------------------------------------------------
// <copyright file="StickyNavigationHeader.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using Avalonia;

namespace DevAgents.Desktop.Models;

internal sealed record StickyNavigationHeader(object Node, int Depth)
{
    public Thickness Indentation
    {
        get
        {
            return new(14 + (Depth * 16), 3, 5, 3);
        }
    }
}