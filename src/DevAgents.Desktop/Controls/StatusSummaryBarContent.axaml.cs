// -----------------------------------------------------------------------
// <copyright file="StatusSummaryBarContent.axaml.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Collections;

using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;

using Material.Icons;

namespace DevAgents.Desktop.Controls;

internal sealed partial class StatusSummaryBarContent : UserControl
{
    public static readonly StyledProperty<MaterialIconKind> IconKindProperty =
        AvaloniaProperty.Register<StatusSummaryBarContent, MaterialIconKind>(nameof(IconKind));

    public static readonly StyledProperty<IBrush?> IconBrushProperty =
        AvaloniaProperty.Register<StatusSummaryBarContent, IBrush?>(nameof(IconBrush));

    public static readonly StyledProperty<double> IconSizeProperty =
        AvaloniaProperty.Register<StatusSummaryBarContent, double>(nameof(IconSize), defaultValue: 16);

    public static readonly StyledProperty<int> TotalCountProperty =
        AvaloniaProperty.Register<StatusSummaryBarContent, int>(nameof(TotalCount));

    public static readonly StyledProperty<IEnumerable?> HighlightsProperty =
        AvaloniaProperty.Register<StatusSummaryBarContent, IEnumerable?>(nameof(Highlights));

    public static readonly StyledProperty<bool> HasHighlightsProperty =
        AvaloniaProperty.Register<StatusSummaryBarContent, bool>(nameof(HasHighlights));

    public StatusSummaryBarContent()
    {
        InitializeComponent();
    }

    public MaterialIconKind IconKind
    {
        get
        {
            return GetValue(IconKindProperty);
        }

        set
        {
            SetValue(IconKindProperty, value);
        }
    }

    public IBrush? IconBrush
    {
        get
        {
            return GetValue(IconBrushProperty);
        }

        set
        {
            SetValue(IconBrushProperty, value);
        }
    }

    public double IconSize
    {
        get
        {
            return GetValue(IconSizeProperty);
        }

        set
        {
            SetValue(IconSizeProperty, value);
        }
    }

    public int TotalCount
    {
        get
        {
            return GetValue(TotalCountProperty);
        }

        set
        {
            SetValue(TotalCountProperty, value);
        }
    }

    public IEnumerable? Highlights
    {
        get
        {
            return GetValue(HighlightsProperty);
        }

        set
        {
            SetValue(HighlightsProperty, value);
        }
    }

    public bool HasHighlights
    {
        get
        {
            return GetValue(HasHighlightsProperty);
        }

        set
        {
            SetValue(HasHighlightsProperty, value);
        }
    }
}