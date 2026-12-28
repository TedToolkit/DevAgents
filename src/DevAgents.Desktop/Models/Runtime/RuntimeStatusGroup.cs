// -----------------------------------------------------------------------
// <copyright file="RuntimeStatusGroup.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

namespace DevAgents.Desktop.Models;

internal sealed record RuntimeStatusGroup(IReadOnlyList<RuntimeStatusItem> Rings)
{
    public bool IsPreferred
    {
        get
        {
            return Rings.Any(item => item.IsPreferred);
        }
    }

    public bool IsMultiRing
    {
        get
        {
            return Rings.Count > 1;
        }
    }

    public bool IsSingleRing
    {
        get
        {
            return Rings.Count == 1;
        }
    }

    public RuntimeStatusItem? SingleRing
    {
        get
        {
            return Rings.Count == 1 ? Rings[0] : null;
        }
    }
}