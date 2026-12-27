// -----------------------------------------------------------------------
// <copyright file="WorkspaceBreadcrumb.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Windows.Input;

using Avalonia.Media.Imaging;

using Material.Icons;

namespace DevAgents.Desktop.Models;

internal sealed record WorkspaceBreadcrumb(string Label, ICommand? Navigate, MaterialIconKind? Icon = null, Bitmap? Avatar = null,
    Func<Task<IReadOnlyList<WorkspaceBreadcrumb>>>? Siblings = null, Func<Task<IReadOnlyList<WorkspaceBreadcrumb>>>? Children = null,
    string? SearchText = null)
{
    public bool HasIcon
    {
        get
        {
            return Icon is not null || Avatar is not null;
        }
    }

    public MaterialIconKind DisplayIcon
    {
        get
        {
            return Icon ?? MaterialIconKind.FolderOutline;
        }
    }

    public bool IsLink
    {
        get
        {
            return Navigate is not null;
        }
    }
}