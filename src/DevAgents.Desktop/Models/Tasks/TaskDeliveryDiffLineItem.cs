// -----------------------------------------------------------------------
// <copyright file="TaskDeliveryDiffLineItem.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using Avalonia.Media;

using DevAgents.Desktop.Services;

namespace DevAgents.Desktop.Models;

internal sealed record TaskDeliveryDiffLineItem(
    TaskDeliveryDiffLineKind Kind,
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
                TaskDeliveryDiffLineKind.Added => ThemeBrushes.DiffAddedSurface,
                TaskDeliveryDiffLineKind.Removed => ThemeBrushes.DiffRemovedSurface,
                TaskDeliveryDiffLineKind.HunkHeader => ThemeBrushes.DiffHunkSurface,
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
                TaskDeliveryDiffLineKind.Added => ThemeBrushes.DiffAddedText,
                TaskDeliveryDiffLineKind.Removed => ThemeBrushes.DiffRemovedText,
                TaskDeliveryDiffLineKind.HunkHeader => ThemeBrushes.DiffHunkText,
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
                TaskDeliveryDiffLineKind.Added => ThemeBrushes.DiffAddedSurface,
                TaskDeliveryDiffLineKind.Removed => ThemeBrushes.DiffRemovedSurface,
                TaskDeliveryDiffLineKind.HunkHeader => ThemeBrushes.DiffHunkSurface,
                _ => Brushes.Transparent,
            };
        }
    }
}