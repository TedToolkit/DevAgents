// -----------------------------------------------------------------------
// <copyright file="CodeDiffInlineAnnotation.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using Avalonia.Media;

using DevAgents.Desktop.Services;

namespace DevAgents.Desktop.Models;

internal sealed record CodeDiffInlineAnnotation(
    string Id,
    bool IsAiFinding,
    string BadgeText,
    IBrush BadgeBrush,
    string HeaderText,
    string BodyText,
    string? SuggestedFix = null,
    string? SecondaryBadgeText = null,
    IBrush? SecondaryBadgeBrush = null,
    bool IsResolved = false)
{
    public bool HasSuggestedFix
    {
        get
        {
            return !string.IsNullOrWhiteSpace(SuggestedFix);
        }
    }

    public bool HasSecondaryBadge
    {
        get
        {
            return !string.IsNullOrWhiteSpace(SecondaryBadgeText);
        }
    }

    public IBrush CardBorderBrush
    {
        get
        {
            return IsAiFinding ? BadgeBrush : ThemeBrushes.GraphEdge;
        }
    }
}