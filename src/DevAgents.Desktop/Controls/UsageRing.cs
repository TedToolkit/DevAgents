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

using DevAgents.Desktop.Models;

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

    public static readonly StyledProperty<UsageIndicatorState> StateProperty =
        AvaloniaProperty.Register<UsageRing, UsageIndicatorState>(nameof(State), UsageIndicatorState.Normal);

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
            StateProperty,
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

    public UsageIndicatorState State
    {
        get
        {
            return GetValue(StateProperty);
        }

        set
        {
            SetValue(StateProperty, value);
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
        var effectiveState = State == UsageIndicatorState.Normal && IsExhausted
            ? UsageIndicatorState.Exhausted
            : State;
        var trackBrush = TrackBrush ?? new SolidColorBrush(isDark ? Color.FromArgb(88, 174, 187, 208) : Color.FromArgb(72, 101, 117, 139));
        var trackPen = new Pen(trackBrush, thickness, lineCap: PenLineCap.Round);
        var fillOpacity = IsStale ? 0.65 : 1.0;

        if (effectiveState == UsageIndicatorState.Unavailable)
        {
            var unavailableColor = isDark ? Color.FromArgb(145, 174, 187, 208) : Color.FromArgb(150, 101, 117, 139);
            var dashedPen = new Pen(
                new SolidColorBrush(unavailableColor),
                thickness,
                dashStyle: new DashStyle([2.4, 2.2,], 0),
                lineCap: PenLineCap.Round);
            context.DrawEllipse(null, dashedPen, center, radius, radius);
            if (diameter >= 19.0)
            {
                DrawStatusBadge(context, effectiveState, isDark);
            }

            return;
        }

        if (effectiveState == UsageIndicatorState.Exhausted)
        {
            var depletedTrackColor = isDark ? Color.FromArgb(145, 248, 113, 113) : Color.FromArgb(145, 220, 38, 38);
            var depletedTrackPen = new Pen(new SolidColorBrush(depletedTrackColor, fillOpacity), thickness, lineCap: PenLineCap.Round);
            if (!IsSplit)
            {
                var washColor = isDark ? Color.FromArgb(20, 248, 113, 113) : Color.FromArgb(18, 220, 38, 38);
                context.DrawEllipse(new SolidColorBrush(washColor), depletedTrackPen, center, radius, radius);
                if (IsConnected && PrimaryPercent is > 0.05)
                {
                    var clamped = Math.Clamp(PrimaryPercent.Value, 0, 100);
                    var arcPen = new Pen(CreateFillBrush(clamped, true, isDark, fillOpacity), thickness, lineCap: PenLineCap.Round);
                    DrawArc(context, arcPen, center, radius, -90.0, 360.0 * clamped / 100.0);
                }
            }
            else
            {
                DrawExhaustedSegment(context, depletedTrackPen, center, radius, UPPER_START_DEGREES, UPPER_SPAN_DEGREES,
                    PrimaryPercent, isDark, fillOpacity);
                DrawExhaustedSegment(context, depletedTrackPen, center, radius, LOWER_START_DEGREES, -LOWER_SPAN_DEGREES,
                    SecondaryPercent, isDark, fillOpacity);
            }

            if (diameter >= 19.0)
            {
                DrawStatusBadge(context, effectiveState, isDark);
            }

            return;
        }

        if (effectiveState == UsageIndicatorState.UsingCredits)
        {
            var creditsColor = isDark ? Color.FromRgb(167, 139, 250) : Color.FromRgb(124, 58, 237);
            var creditsPen = new Pen(new SolidColorBrush(creditsColor, fillOpacity), thickness, lineCap: PenLineCap.Round);
            var creditsTrackColor = isDark ? Color.FromArgb(72, 167, 139, 250) : Color.FromArgb(64, 124, 58, 237);
            var creditsTrackPen = new Pen(new SolidColorBrush(creditsTrackColor), thickness, lineCap: PenLineCap.Round);

            if (!IsSplit)
            {
                context.DrawEllipse(null, creditsPen, center, radius, radius);
            }
            else
            {
                DrawCreditsSegment(context, trackPen, creditsTrackPen, creditsPen, center, radius,
                    UPPER_START_DEGREES, UPPER_SPAN_DEGREES, PrimaryPercent, isDark, fillOpacity);
                DrawCreditsSegment(context, trackPen, creditsTrackPen, creditsPen, center, radius,
                    LOWER_START_DEGREES, -LOWER_SPAN_DEGREES, SecondaryPercent, isDark, fillOpacity);
            }

            if (diameter >= 19.0)
            {
                DrawStatusBadge(context, effectiveState, isDark);
            }

            return;
        }

        if (!IsSplit)
        {
            context.DrawEllipse(null, trackPen, center, radius, radius);
            if (!IsConnected || PrimaryPercent is not { } primary)
            {
                return;
            }

            var clampedNormal = Math.Clamp(primary, 0, 100);
            if (clampedNormal <= 0)
            {
                return;
            }

            var pen = new Pen(CreateFillBrush(clampedNormal, false, isDark, fillOpacity), thickness, lineCap: PenLineCap.Round);
            if (clampedNormal >= 99.9)
            {
                context.DrawEllipse(null, pen, center, radius, radius);
                return;
            }

            DrawArc(context, pen, center, radius, -90.0, 360.0 * clampedNormal / 100.0);
            return;
        }

        // Upper 1/3 arc: 5-hour window (sweeps clockwise left-to-right across the top).
        DrawSegment(context, trackPen, center, radius, UPPER_START_DEGREES, UPPER_SPAN_DEGREES,
            PrimaryPercent, isDark, fillOpacity);

        // Lower 2/3 arc: weekly / secondary window (sweeps counter-clockwise left-to-right across the bottom).
        DrawSegment(context, trackPen, center, radius, LOWER_START_DEGREES, -LOWER_SPAN_DEGREES,
            SecondaryPercent, isDark, fillOpacity);
    }

    private void DrawExhaustedSegment(
        DrawingContext context, Pen depletedTrackPen, in Point center, double radius,
        double startDegrees, double sweepDegrees, double? remainingPercent, bool isDark, double fillOpacity)
    {
        DrawArc(context, depletedTrackPen, center, radius, startDegrees, sweepDegrees);
        if (!IsConnected || remainingPercent is not { } percent || percent <= 0.05)
        {
            return;
        }

        var clamped = Math.Clamp(percent, 0, 100);
        var pen = new Pen(CreateFillBrush(clamped, true, isDark, fillOpacity), depletedTrackPen.Thickness, lineCap: PenLineCap.Round);
        DrawArc(context, pen, center, radius, startDegrees, sweepDegrees * clamped / 100.0);
    }

    private void DrawCreditsSegment(
        DrawingContext context, Pen normalTrackPen, Pen creditsTrackPen, Pen creditsPen,
        in Point center, double radius, double startDegrees, double sweepDegrees,
        double? remainingPercent, bool isDark, double fillOpacity)
    {
        if (!IsConnected || remainingPercent is null || remainingPercent <= 0.05)
        {
            DrawArc(context, creditsTrackPen, center, radius, startDegrees, sweepDegrees);
            DrawArc(context, creditsPen, center, radius, startDegrees, sweepDegrees);
            return;
        }

        DrawArc(context, normalTrackPen, center, radius, startDegrees, sweepDegrees);
        var clamped = Math.Clamp(remainingPercent.Value, 0, 100);
        var pen = new Pen(CreateFillBrush(clamped, false, isDark, fillOpacity), normalTrackPen.Thickness, lineCap: PenLineCap.Round);
        DrawArc(context, pen, center, radius, startDegrees, sweepDegrees * clamped / 100.0);
    }

    private void DrawStatusBadge(DrawingContext context, UsageIndicatorState state, bool isDark)
    {
        const double badgeRadius = 3.8;
        var badgeCenter = new Point(Bounds.Width - badgeRadius - 0.3, Bounds.Height - badgeRadius - 0.3);
        var cutoutBrush = new SolidColorBrush(isDark ? Color.FromRgb(22, 27, 34) : Color.FromRgb(248, 250, 252));
        var badgeColor = state switch
        {
            UsageIndicatorState.UsingCredits => isDark ? Color.FromRgb(139, 92, 246) : Color.FromRgb(124, 58, 237),
            UsageIndicatorState.Exhausted => isDark ? Color.FromRgb(220, 38, 38) : Color.FromRgb(220, 38, 38),
            UsageIndicatorState.Unavailable => isDark ? Color.FromRgb(245, 158, 11) : Color.FromRgb(217, 119, 6),
            _ => Colors.Transparent,
        };

        context.DrawEllipse(new SolidColorBrush(badgeColor), new Pen(cutoutBrush, 1.3), badgeCenter, badgeRadius, badgeRadius);

        var glyphPen = new Pen(Brushes.White, 1.25, lineCap: PenLineCap.Round);
        switch (state)
        {
            case UsageIndicatorState.UsingCredits:
                context.DrawLine(glyphPen, new Point(badgeCenter.X - 1.8, badgeCenter.Y), new Point(badgeCenter.X + 1.8, badgeCenter.Y));
                context.DrawLine(glyphPen, new Point(badgeCenter.X, badgeCenter.Y - 1.8), new Point(badgeCenter.X, badgeCenter.Y + 1.8));
                break;

            case UsageIndicatorState.Exhausted:
                context.DrawLine(glyphPen, new Point(badgeCenter.X - 1.8, badgeCenter.Y), new Point(badgeCenter.X + 1.8, badgeCenter.Y));
                break;

            case UsageIndicatorState.Unavailable:
                context.DrawLine(glyphPen, new Point(badgeCenter.X, badgeCenter.Y - 1.9), new Point(badgeCenter.X, badgeCenter.Y + 0.3));
                context.DrawEllipse(Brushes.White, null, new Point(badgeCenter.X, badgeCenter.Y + 1.7), 0.7, 0.7);
                break;
        }
    }

    private void DrawSegment(
        DrawingContext context, Pen trackPen, in Point center, double radius,
        double startDegrees, double sweepDegrees, double? remainingPercent, bool isDark, double fillOpacity)
    {
        DrawArc(context, trackPen, center, radius, startDegrees, sweepDegrees);
        if (!IsConnected || remainingPercent is not { } percent || percent <= 0)
        {
            return;
        }

        var clamped = Math.Clamp(percent, 0, 100);
        var pen = new Pen(CreateFillBrush(clamped, IsExhausted, isDark, fillOpacity), trackPen.Thickness, lineCap: PenLineCap.Round);
        DrawArc(context, pen, center, radius, startDegrees, sweepDegrees * clamped / 100.0);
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