// -----------------------------------------------------------------------
// <copyright file="UsageRing.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Styling;

namespace DevAgents.Desktop.Controls;

internal sealed class UsageRing : Control
{
    private const double SPLIT_HALF_GAP_DEGREES = 10.0;

    private const double UPPER_START_DEGREES = 210.0 + SPLIT_HALF_GAP_DEGREES;

    private const double UPPER_SPAN_DEGREES = 120.0 - (SPLIT_HALF_GAP_DEGREES * 2.0);

    private const double LOWER_START_DEGREES = 210.0 - SPLIT_HALF_GAP_DEGREES;

    private const double LOWER_SPAN_DEGREES = 240.0 - (SPLIT_HALF_GAP_DEGREES * 2.0);

    public static readonly StyledProperty<bool> IsSplitProperty =
        AvaloniaProperty.Register<UsageRing, bool>(nameof(IsSplit));

    public static readonly StyledProperty<double?> PrimaryPercentProperty =
        AvaloniaProperty.Register<UsageRing, double?>(nameof(PrimaryPercent));

    public static readonly StyledProperty<double?> SecondaryPercentProperty =
        AvaloniaProperty.Register<UsageRing, double?>(nameof(SecondaryPercent));

    public static readonly StyledProperty<bool> IsConnectedProperty =
        AvaloniaProperty.Register<UsageRing, bool>(nameof(IsConnected));

    public static readonly StyledProperty<bool> IsStaleProperty =
        AvaloniaProperty.Register<UsageRing, bool>(nameof(IsStale));

    public static readonly StyledProperty<bool> IsExhaustedProperty =
        AvaloniaProperty.Register<UsageRing, bool>(nameof(IsExhausted));

    public static readonly StyledProperty<double> StrokeThicknessProperty =
        AvaloniaProperty.Register<UsageRing, double>(nameof(StrokeThickness), 2.4);

    public static readonly StyledProperty<IBrush?> TrackBrushProperty =
        AvaloniaProperty.Register<UsageRing, IBrush?>(nameof(TrackBrush));

    static UsageRing()
    {
        AffectsRender<UsageRing>(
            IsSplitProperty,
            PrimaryPercentProperty,
            SecondaryPercentProperty,
            IsConnectedProperty,
            IsStaleProperty,
            IsExhaustedProperty,
            StrokeThicknessProperty,
            TrackBrushProperty);
    }

    public bool IsSplit
    {
        get
        {
            return GetValue(IsSplitProperty);
        }

        set
        {
            SetValue(IsSplitProperty, value);
        }
    }

    public double? PrimaryPercent
    {
        get
        {
            return GetValue(PrimaryPercentProperty);
        }

        set
        {
            SetValue(PrimaryPercentProperty, value);
        }
    }

    public double? SecondaryPercent
    {
        get
        {
            return GetValue(SecondaryPercentProperty);
        }

        set
        {
            SetValue(SecondaryPercentProperty, value);
        }
    }

    public bool IsConnected
    {
        get
        {
            return GetValue(IsConnectedProperty);
        }

        set
        {
            SetValue(IsConnectedProperty, value);
        }
    }

    public bool IsStale
    {
        get
        {
            return GetValue(IsStaleProperty);
        }

        set
        {
            SetValue(IsStaleProperty, value);
        }
    }

    public bool IsExhausted
    {
        get
        {
            return GetValue(IsExhaustedProperty);
        }

        set
        {
            SetValue(IsExhaustedProperty, value);
        }
    }

    public double StrokeThickness
    {
        get
        {
            return GetValue(StrokeThicknessProperty);
        }

        set
        {
            SetValue(StrokeThicknessProperty, value);
        }
    }

    public IBrush? TrackBrush
    {
        get
        {
            return GetValue(TrackBrushProperty);
        }

        set
        {
            SetValue(TrackBrushProperty, value);
        }
    }

    public override void Render(DrawingContext context)
    {
        base.Render(context);
        var diameter = Math.Min(Bounds.Width, Bounds.Height);
        var thickness = Math.Max(1.0, StrokeThickness);
        var radius = (diameter - thickness) / 2.0;
        if (radius <= 0.5)
        {
            return;
        }

        var center = new Point(Bounds.Width / 2.0, Bounds.Height / 2.0);
        var isDark = ActualThemeVariant == ThemeVariant.Dark;
        var trackBrush = TrackBrush ?? new SolidColorBrush(isDark ? Color.FromArgb(88, 174, 187, 208) : Color.FromArgb(72, 101, 117, 139));
        var trackPen = new Pen(trackBrush, thickness, lineCap: PenLineCap.Round);
        var fillOpacity = IsStale ? 0.65 : 1.0;

        if (!IsSplit)
        {
            context.DrawEllipse(null, trackPen, center, radius, radius);
            if (!IsConnected || PrimaryPercent is not { } primary)
            {
                return;
            }

            var clamped = Math.Clamp(primary, 0, 100);
            if (clamped <= 0)
            {
                return;
            }

            var pen = new Pen(CreateFillBrush(clamped, IsExhausted, isDark, fillOpacity), thickness, lineCap: PenLineCap.Round);
            if (clamped >= 99.9)
            {
                context.DrawEllipse(null, pen, center, radius, radius);
                return;
            }

            DrawArc(context, pen, center, radius, -90.0, 360.0 * clamped / 100.0);
            return;
        }

        // Upper 1/3 arc: 5-hour window (sweeps clockwise left-to-right across the top).
        DrawArc(context, trackPen, center, radius, UPPER_START_DEGREES, UPPER_SPAN_DEGREES);
        if (IsConnected && PrimaryPercent is { } upperPercent && upperPercent > 0)
        {
            var clamped = Math.Clamp(upperPercent, 0, 100);
            var upperPen = new Pen(CreateFillBrush(clamped, IsExhausted, isDark, fillOpacity), thickness, lineCap: PenLineCap.Round);
            DrawArc(context, upperPen, center, radius, UPPER_START_DEGREES, UPPER_SPAN_DEGREES * clamped / 100.0);
        }

        // Lower 2/3 arc: weekly / secondary window (sweeps counter-clockwise left-to-right across the bottom).
        DrawArc(context, trackPen, center, radius, LOWER_START_DEGREES, -LOWER_SPAN_DEGREES);
        if (IsConnected && SecondaryPercent is { } lowerPercent && lowerPercent > 0)
        {
            var clamped = Math.Clamp(lowerPercent, 0, 100);
            var lowerPen = new Pen(CreateFillBrush(clamped, IsExhausted, isDark, fillOpacity), thickness, lineCap: PenLineCap.Round);
            DrawArc(context, lowerPen, center, radius, LOWER_START_DEGREES, -LOWER_SPAN_DEGREES * clamped / 100.0);
        }
    }

    private static SolidColorBrush CreateFillBrush(double remainingPercent, bool exhausted, bool isDark, double opacity)
    {
        Color color;
        if (exhausted || remainingPercent <= 10)
        {
            color = isDark ? Color.FromRgb(248, 113, 113) : Color.FromRgb(220, 38, 38);
        }
        else if (remainingPercent <= 25)
        {
            color = isDark ? Color.FromRgb(251, 191, 36) : Color.FromRgb(217, 119, 6);
        }
        else
        {
            color = isDark ? Color.FromRgb(91, 185, 116) : Color.FromRgb(90, 155, 80);
        }

        return new(color, opacity);
    }

    private static void DrawArc(
        DrawingContext context, Pen pen, in Point center, double radius, double startAngleDegrees, double sweepAngleDegrees)
    {
        if (Math.Abs(sweepAngleDegrees) < 0.1)
        {
            return;
        }

        var startRadians = startAngleDegrees * Math.PI / 180.0;
        var endRadians = (startAngleDegrees + sweepAngleDegrees) * Math.PI / 180.0;
        var startPoint = new Point(
            center.X + (radius * Math.Cos(startRadians)),
            center.Y + (radius * Math.Sin(startRadians)));
        var endPoint = new Point(
            center.X + (radius * Math.Cos(endRadians)),
            center.Y + (radius * Math.Sin(endRadians)));

        var geometry = new StreamGeometry();
        using (var stream = geometry.Open())
        {
            stream.BeginFigure(startPoint, isFilled: false);
            stream.ArcTo(
                endPoint,
                new Size(radius, radius),
                rotationAngle: 0,
                isLargeArc: Math.Abs(sweepAngleDegrees) > 180.0,
                sweepDirection: sweepAngleDegrees >= 0 ? SweepDirection.Clockwise : SweepDirection.CounterClockwise);
            stream.EndFigure(isClosed: false);
        }

        context.DrawGeometry(null, pen, geometry);
    }
}