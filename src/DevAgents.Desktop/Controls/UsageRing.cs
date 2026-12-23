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

    private static readonly DashStyle _unavailableDashStyle = new([2.4, 2.2,], 0);

    private static readonly Pen _whiteGlyphPen = new(Brushes.White, 1.25, lineCap: PenLineCap.Round);

    private static readonly SolidColorBrush _darkTrackBrush = new(Color.FromArgb(88, 174, 187, 208));

    private static readonly SolidColorBrush _lightTrackBrush = new(Color.FromArgb(72, 101, 117, 139));

    private static readonly SolidColorBrush _darkUnavailableBrush = new(Color.FromArgb(145, 174, 187, 208));

    private static readonly SolidColorBrush _lightUnavailableBrush = new(Color.FromArgb(150, 101, 117, 139));

    private static readonly SolidColorBrush _darkWashBrush = new(Color.FromArgb(20, 248, 113, 113));

    private static readonly SolidColorBrush _lightWashBrush = new(Color.FromArgb(18, 220, 38, 38));

    private static readonly SolidColorBrush _darkCreditsTrackBrush = new(Color.FromArgb(72, 167, 139, 250));

    private static readonly SolidColorBrush _lightCreditsTrackBrush = new(Color.FromArgb(64, 124, 58, 237));

    private static readonly SolidColorBrush _darkCutoutBrush = new(Color.FromRgb(22, 27, 34));

    private static readonly SolidColorBrush _lightCutoutBrush = new(Color.FromRgb(248, 250, 252));

    private static readonly SolidColorBrush _darkCreditsBadgeBrush = new(Color.FromRgb(139, 92, 246));

    private static readonly SolidColorBrush _lightCreditsBadgeBrush = new(Color.FromRgb(124, 58, 237));

    private static readonly SolidColorBrush _exhaustedBadgeBrush = new(Color.FromRgb(220, 38, 38));

    private static readonly SolidColorBrush _darkUnavailableBadgeBrush = new(Color.FromRgb(245, 158, 11));

    private static readonly SolidColorBrush _lightUnavailableBadgeBrush = new(Color.FromRgb(217, 119, 6));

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
        var trackBrush = TrackBrush ?? (isDark ? _darkTrackBrush : _lightTrackBrush);
        var trackPen = new Pen(trackBrush, thickness, lineCap: PenLineCap.Round);
        var fillOpacity = IsStale ? 0.65 : 1.0;

        if (State == UsageIndicatorState.Unavailable)
        {
            var dashedPen = new Pen(
                isDark ? _darkUnavailableBrush : _lightUnavailableBrush,
                thickness,
                dashStyle: _unavailableDashStyle,
                lineCap: PenLineCap.Round);
            context.DrawEllipse(null, dashedPen, center, radius, radius);
            if (diameter >= 19.0)
            {
                DrawStatusBadge(context, State, isDark);
            }

            return;
        }

        if (!IsSplit)
        {
            RenderSingleRing(context, trackPen, center, radius, thickness, isDark, fillOpacity);
        }
        else
        {
            DrawArcSegment(context, trackPen, center, radius, UPPER_START_DEGREES, UPPER_SPAN_DEGREES,
                PrimaryPercent, isDark, fillOpacity);
            DrawArcSegment(context, trackPen, center, radius, LOWER_START_DEGREES, -LOWER_SPAN_DEGREES,
                SecondaryPercent, isDark, fillOpacity);
        }

        if (State == UsageIndicatorState.Normal || diameter < 19.0)
        {
            return;
        }

        DrawStatusBadge(context, State, isDark);
    }

    private void RenderSingleRing(
        DrawingContext context, Pen trackPen, in Point center, double radius,
        double thickness, bool isDark, double fillOpacity)
    {
        if (State == UsageIndicatorState.Exhausted)
        {
            var depletedPen = CreateDepletedTrackPen(thickness, isDark, fillOpacity);
            context.DrawEllipse(isDark ? _darkWashBrush : _lightWashBrush, depletedPen, center, radius, radius);
            if (IsConnected && PrimaryPercent is > 0.05)
            {
                var clamped = Math.Clamp(PrimaryPercent.Value, 0, 100);
                var arcPen = new Pen(CreateFillBrush(clamped, true, isDark, fillOpacity), thickness, lineCap: PenLineCap.Round);
                DrawArc(context, arcPen, center, radius, -90.0, 360.0 * clamped / 100.0);
            }

            return;
        }

        if (State == UsageIndicatorState.UsingCredits)
        {
            context.DrawEllipse(null, CreateCreditsPen(thickness, isDark, fillOpacity), center, radius, radius);
            return;
        }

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
    }

    private void DrawArcSegment(
        DrawingContext context, Pen normalTrackPen, in Point center, double radius,
        double startDegrees, double sweepDegrees, double? remainingPercent, bool isDark, double fillOpacity)
    {
        var thickness = normalTrackPen.Thickness;
        if (State == UsageIndicatorState.UsingCredits && (!IsConnected || remainingPercent is null or <= 0.05))
        {
            var creditsTrackPen = new Pen(isDark ? _darkCreditsTrackBrush : _lightCreditsTrackBrush, thickness, lineCap: PenLineCap.Round);
            var creditsPen = CreateCreditsPen(thickness, isDark, fillOpacity);
            DrawArc(context, creditsTrackPen, center, radius, startDegrees, sweepDegrees);
            DrawArc(context, creditsPen, center, radius, startDegrees, sweepDegrees);
            return;
        }

        var isExhausted = State == UsageIndicatorState.Exhausted;
        var segmentTrack = isExhausted ? CreateDepletedTrackPen(thickness, isDark, fillOpacity) : normalTrackPen;
        DrawArc(context, segmentTrack, center, radius, startDegrees, sweepDegrees);
        if (!IsConnected || remainingPercent is not { } percent || percent <= 0.05)
        {
            return;
        }

        var clamped = Math.Clamp(percent, 0, 100);
        var pen = new Pen(CreateFillBrush(clamped, isExhausted, isDark, fillOpacity), thickness, lineCap: PenLineCap.Round);
        DrawArc(context, pen, center, radius, startDegrees, sweepDegrees * clamped / 100.0);
    }

    private static Pen CreateDepletedTrackPen(double thickness, bool isDark, double fillOpacity)
    {
        var color = isDark ? Color.FromArgb(145, 248, 113, 113) : Color.FromArgb(145, 220, 38, 38);
        return new(new SolidColorBrush(color, fillOpacity), thickness, lineCap: PenLineCap.Round);
    }

    private static Pen CreateCreditsPen(double thickness, bool isDark, double fillOpacity)
    {
        var color = isDark ? Color.FromRgb(167, 139, 250) : Color.FromRgb(124, 58, 237);
        return new(new SolidColorBrush(color, fillOpacity), thickness, lineCap: PenLineCap.Round);
    }

    private void DrawStatusBadge(DrawingContext context, UsageIndicatorState state, bool isDark)
    {
        const double badgeRadius = 3.8;
        var badgeCenter = new Point(Bounds.Width - badgeRadius - 0.3, Bounds.Height - badgeRadius - 0.3);
        var cutoutBrush = isDark ? _darkCutoutBrush : _lightCutoutBrush;
        IBrush? badgeBrush = state switch
        {
            UsageIndicatorState.UsingCredits => isDark ? _darkCreditsBadgeBrush : _lightCreditsBadgeBrush,
            UsageIndicatorState.Exhausted => _exhaustedBadgeBrush,
            UsageIndicatorState.Unavailable => isDark ? _darkUnavailableBadgeBrush : _lightUnavailableBadgeBrush,
            _ => null,
        };

        if (badgeBrush is null)
        {
            return;
        }

        context.DrawEllipse(badgeBrush, new Pen(cutoutBrush, 1.3), badgeCenter, badgeRadius, badgeRadius);

        switch (state)
        {
            case UsageIndicatorState.UsingCredits:
                context.DrawLine(_whiteGlyphPen,
                    new Point(badgeCenter.X - 1.8, badgeCenter.Y),
                    new Point(badgeCenter.X + 1.8, badgeCenter.Y));
                context.DrawLine(_whiteGlyphPen,
                    new Point(badgeCenter.X, badgeCenter.Y - 1.8),
                    new Point(badgeCenter.X, badgeCenter.Y + 1.8));
                break;

            case UsageIndicatorState.Exhausted:
                context.DrawLine(_whiteGlyphPen,
                    new Point(badgeCenter.X - 1.8, badgeCenter.Y),
                    new Point(badgeCenter.X + 1.8, badgeCenter.Y));
                break;

            case UsageIndicatorState.Unavailable:
                context.DrawLine(_whiteGlyphPen,
                    new Point(badgeCenter.X, badgeCenter.Y - 1.9),
                    new Point(badgeCenter.X, badgeCenter.Y + 0.3));
                context.DrawEllipse(Brushes.White, null, new Point(badgeCenter.X, badgeCenter.Y + 1.7), 0.7, 0.7);
                break;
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