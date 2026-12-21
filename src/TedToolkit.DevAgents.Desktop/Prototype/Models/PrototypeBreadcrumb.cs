// -----------------------------------------------------------------------
// <copyright file="PrototypeBreadcrumb.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using CommunityToolkit.Mvvm.Input;

namespace TedToolkit.DevAgents.Desktop.Prototype.Models;

[Obsolete("Prototype UI is illustrative only and will be removed once production Desktop views are complete.")]
internal sealed record PrototypeBreadcrumb(string Label, IRelayCommand? Navigate)
{
    public bool IsLink
    {
        get
        {
            return Navigate is not null;
        }
    }
}