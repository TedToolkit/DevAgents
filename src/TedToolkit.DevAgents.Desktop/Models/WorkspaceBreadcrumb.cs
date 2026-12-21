// -----------------------------------------------------------------------
// <copyright file="WorkspaceBreadcrumb.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Windows.Input;

namespace TedToolkit.DevAgents.Desktop.Models;

internal sealed record WorkspaceBreadcrumb(string Label, ICommand? Navigate)
{
    public bool IsLink
    {
        get
        {
            return Navigate is not null;
        }
    }
}