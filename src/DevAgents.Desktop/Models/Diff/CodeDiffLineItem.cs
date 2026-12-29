// -----------------------------------------------------------------------
// <copyright file="CodeDiffLineItem.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using Avalonia.Media;

using DevAgents.Desktop.Services;

namespace DevAgents.Desktop.Models;

internal sealed record CodeDiffLineItem(
    CodeDiffLineKind Kind,
    string OldLineNumberText,
    string NewLineNumberText,
    string Prefix,
    string CodeText,
    int? OldLineNumber = null,
    int? NewLineNumber = null,
    IReadOnlyList<CodeDiffInlineAnnotation>? Annotations = null)
{
    public bool HasAnnotations
    {
        get
        {
            return Annotations is { Count: > 0, };
        }
    }

    public IBrush BackgroundBrush
    {
        get
        {
            return Kind switch
            {
                CodeDiffLineKind.Added => ThemeBrushes.DiffAddedSurface,
                CodeDiffLineKind.Removed => ThemeBrushes.DiffRemovedSurface,
                CodeDiffLineKind.HunkHeader => ThemeBrushes.DiffHunkSurface,
                _ => Brushes.Transparent,
            };
        }
    }

    public IBrush ForegroundBrush
    {
        get
        {
            return Kind switch
            {
                CodeDiffLineKind.Added => ThemeBrushes.DiffAddedText,
                CodeDiffLineKind.Removed => ThemeBrushes.DiffRemovedText,
                CodeDiffLineKind.HunkHeader => ThemeBrushes.DiffHunkText,
                _ => ThemeBrushes.TextPrimary,
            };
        }
    }

    public IBrush GutterBackgroundBrush
    {
        get
        {
            return Kind switch
            {
                CodeDiffLineKind.Added => ThemeBrushes.DiffAddedSurface,
                CodeDiffLineKind.Removed => ThemeBrushes.DiffRemovedSurface,
                CodeDiffLineKind.HunkHeader => ThemeBrushes.DiffHunkSurface,
                _ => Brushes.Transparent,
            };
        }
    }
}