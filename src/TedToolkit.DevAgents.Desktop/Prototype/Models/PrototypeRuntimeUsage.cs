// -----------------------------------------------------------------------
// <copyright file="PrototypeRuntimeUsage.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

namespace TedToolkit.DevAgents.Desktop.Prototype.Models;

[Obsolete("Prototype UI is illustrative only and will be removed once production Desktop views are complete.")]
internal sealed record PrototypeRuntimeUsage(string Runtime, string ShortWindow, string Week, string Reset)
{
    public string Tooltip
    {
        get
        {
            return $"{Runtime} · sample quota used: short window {ShortWindow}, week {Week}";
        }
    }
}