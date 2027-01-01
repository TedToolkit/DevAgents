// -----------------------------------------------------------------------
// <copyright file="WorkspaceBreadcrumb.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Windows.Input;

using Avalonia.Media;
using Avalonia.Media.Imaging;

using Material.Icons;

namespace DevAgents.Desktop.Models;

internal sealed record WorkspaceBreadcrumb(string Label, ICommand? Navigate, MaterialIconKind? Icon = null, Bitmap? Avatar = null,
    Func<Task<IReadOnlyList<WorkspaceBreadcrumb>>>? Siblings = null, Func<Task<IReadOnlyList<WorkspaceBreadcrumb>>>? Children = null,
    string? SearchText = null, IBrush? IconBrush = null)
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

    public IBrush DisplayIconBrush
    {
        get
        {
            return IconBrush ?? Services.ThemeBrushes.StatusNeutral;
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