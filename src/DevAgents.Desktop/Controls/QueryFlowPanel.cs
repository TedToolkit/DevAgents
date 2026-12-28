// -----------------------------------------------------------------------
// <copyright file="QueryFlowPanel.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Globalization;

using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Avalonia.Media;

using DevAgents.Desktop.Services;

namespace DevAgents.Desktop.Controls;

internal sealed class QueryFlowPanel : Panel
{
    public static readonly StyledProperty<IReadOnlyList<QueryChip>?> ChipsProperty =
        AvaloniaProperty.Register<QueryFlowPanel, IReadOnlyList<QueryChip>?>(nameof(Chips));

    public static readonly StyledProperty<IDataTemplate?> ChipTemplateProperty =
        AvaloniaProperty.Register<QueryFlowPanel, IDataTemplate?>(nameof(ChipTemplate));

    private const double GAP = 4;

    private readonly List<Control> _generatedChips = [];

    public IReadOnlyList<QueryChip>? Chips
    {
        get
        {
            return GetValue(ChipsProperty);
        }

        set
        {
            SetValue(ChipsProperty, value);
        }
    }

    public IDataTemplate? ChipTemplate
    {
        get
        {
            return GetValue(ChipTemplateProperty);
        }

        set
        {
            SetValue(ChipTemplateProperty, value);
        }
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property != ChipsProperty && change.Property != ChipTemplateProperty)
        {
            return;
        }

        foreach (var child in _generatedChips)
        {
            Children.Remove(child);
        }

        _generatedChips.Clear();
        if (ChipTemplate is not { } template)
        {
            return;
        }

        foreach (var chip in Chips ?? [])
        {
            if (template.Build(chip) is { } control)
            {
                control.DataContext = chip;
                Children.Insert(_generatedChips.Count, control);
                _generatedChips.Add(control);
            }
        }
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        return Layout(availableSize.Width, true);
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        Layout(finalSize.Width, false);
        return finalSize;
    }

    private Size Layout(double width, bool measure)
    {
        var x = 0d;
        var y = 0d;
        var rowHeight = 0d;
        var maxWidth = 0d;
        foreach (var child in Children.Where(child => child.IsVisible))
        {
            var editor = child as TextBox;
            if (measure)
            {
                child.Measure(new Size(width, double.PositiveInfinity));
            }

            var required = editor is not null ? EditorRequiredWidth(editor) : child.DesiredSize.Width;
            if (x > 0 && x + required > width)
            {
                x = 0;
                y += rowHeight + GAP;
                rowHeight = 0;
            }

            if (measure && editor is not null)
            {
                child.Measure(new Size(Math.Max(0, width - x), double.PositiveInfinity));
            }

            var childWidth = editor is not null && double.IsFinite(width)
                ? Math.Max(0, width - x) : child.DesiredSize.Width;
            var childHeight = child.DesiredSize.Height;
            if (!measure)
            {
                child.Arrange(new Rect(x, y, childWidth, childHeight));
            }

            maxWidth = Math.Max(maxWidth, x + childWidth);
            x += childWidth + GAP;
            rowHeight = Math.Max(rowHeight, childHeight);
        }

        return new(maxWidth, y + rowHeight);
    }

    private static double EditorRequiredWidth(TextBox editor)
    {
        var text = string.IsNullOrEmpty(editor.Text) ? editor.PlaceholderText : editor.Text;
        if (string.IsNullOrEmpty(text))
        {
            return editor.MinWidth;
        }

        var typeface = new Typeface(editor.FontFamily, editor.FontStyle, editor.FontWeight, editor.FontStretch);
        var measurement = new FormattedText(text, CultureInfo.CurrentCulture, editor.FlowDirection, typeface, editor.FontSize,
            Brushes.Transparent);
        return Math.Max(editor.MinWidth, measurement.WidthIncludingTrailingWhitespace + editor.Padding.Left + editor.Padding.Right);
    }
}