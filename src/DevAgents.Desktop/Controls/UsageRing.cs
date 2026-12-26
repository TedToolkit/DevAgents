// -----------------------------------------------------------------------
// <copyright file="UsageRing.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;

using DevAgents.Desktop.Models;
using DevAgents.Desktop.Services;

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

    private static readonly Pen _cutoutPen = new(ThemeBrushes.UsageCutout, 1.3);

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

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        if (Avalonia.Application.Current is not { } app)
        {
            return;
        }

        app.ActualThemeVariantChanged += OnThemeVariantChanged;
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnDetachedFromVisualTree(e);
        if (Avalonia.Application.Current is not { } app)
        {
            return;
        }

        app.ActualThemeVariantChanged -= OnThemeVariantChanged;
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
        var trackPen = new Pen(TrackBrush ?? ThemeBrushes.UsageTrack, thickness, lineCap: PenLineCap.Round);
        var fillOpacity = IsStale ? 0.65 : 1.0;

        RenderRingBody(context, trackPen, center, radius, thickness, fillOpacity);
        if (State == UsageIndicatorState.Normal || diameter < 19.0)
        {
            return;
        }

        DrawStatusBadge(context, State);
    }

    private void OnThemeVariantChanged(object? sender, EventArgs args)
    {
        InvalidateVisual();
    }

    private void RenderRingBody(
        DrawingContext context, Pen trackPen, in Point center, double radius,
        double thickness, double fillOpacity)
    {
        if (State == UsageIndicatorState.Unavailable)
        {
            var dashedPen = new Pen(
                ThemeBrushes.UsageUnavailable,
                thickness,
                dashStyle: _unavailableDashStyle,
                lineCap: PenLineCap.Round);
            context.DrawEllipse(null, dashedPen, center, radius, radius);
            return;
        }

        if (!IsSplit)
        {
            RenderSingleRing(context, trackPen, center, radius, thickness, fillOpacity);
            return;
        }

        DrawArcSegment(context, trackPen, center, radius, UPPER_START_DEGREES, UPPER_SPAN_DEGREES,
            PrimaryPercent, fillOpacity);
        DrawArcSegment(context, trackPen, center, radius, LOWER_START_DEGREES, -LOWER_SPAN_DEGREES,
            SecondaryPercent, fillOpacity);
    }

    private void RenderSingleRing(
        DrawingContext context, Pen trackPen, in Point center, double radius,
        double thickness, double fillOpacity)
    {
        if (State == UsageIndicatorState.UsingCredits)
        {
            context.DrawEllipse(null, CreateCreditsPen(thickness, fillOpacity), center, radius, radius);
            return;
        }

        var isExhausted = State == UsageIndicatorState.Exhausted;
        var basePen = isExhausted ? CreateDepletedTrackPen(thickness, fillOpacity) : trackPen;
        var baseFill = isExhausted ? ThemeBrushes.UsageWash : null;
        context.DrawEllipse(baseFill, basePen, center, radius, radius);

        if (!IsConnected || PrimaryPercent is not { } primary)
        {
            return;
        }

        var clamped = Math.Clamp(primary, 0, 100);
        if (clamped <= 0.05)
        {
            return;
        }

        var pen = new Pen(CreateFillBrush(clamped, isExhausted, fillOpacity), thickness, lineCap: PenLineCap.Round);
        if (clamped >= 99.9)
        {
            context.DrawEllipse(null, pen, center, radius, radius);
            return;
        }

        DrawArc(context, pen, center, radius, -90.0, 360.0 * clamped / 100.0);
    }

    private void DrawArcSegment(
        DrawingContext context, Pen normalTrackPen, in Point center, double radius,
        double startDegrees, double sweepDegrees, double? remainingPercent, double fillOpacity)
    {
        var thickness = normalTrackPen.Thickness;
        if (State == UsageIndicatorState.UsingCredits && (!IsConnected || remainingPercent is null or <= 0.05))
        {
            var creditsTrackPen = new Pen(ThemeBrushes.UsageCreditsTrack, thickness, lineCap: PenLineCap.Round);
            var creditsPen = CreateCreditsPen(thickness, fillOpacity);
            DrawArc(context, creditsTrackPen, center, radius, startDegrees, sweepDegrees);
            DrawArc(context, creditsPen, center, radius, startDegrees, sweepDegrees);
            return;
        }

        var isExhausted = State == UsageIndicatorState.Exhausted;
        var segmentTrack = isExhausted ? CreateDepletedTrackPen(thickness, fillOpacity) : normalTrackPen;
        DrawArc(context, segmentTrack, center, radius, startDegrees, sweepDegrees);
        if (!IsConnected || remainingPercent is not { } percent || percent <= 0.05)
        {
            return;
        }

        var clamped = Math.Clamp(percent, 0, 100);
        var pen = new Pen(CreateFillBrush(clamped, isExhausted, fillOpacity), thickness, lineCap: PenLineCap.Round);
        DrawArc(context, pen, center, radius, startDegrees, sweepDegrees * clamped / 100.0);
    }

    private static Pen CreateDepletedTrackPen(double thickness, double fillOpacity)
    {
        return new(new SolidColorBrush(ThemeBrushes.StatusDanger.Color, fillOpacity * 0.57), thickness, lineCap: PenLineCap.Round);
    }

    private static Pen CreateCreditsPen(double thickness, double fillOpacity)
    {
        return new(new SolidColorBrush(ThemeBrushes.StatusCredits.Color, fillOpacity), thickness, lineCap: PenLineCap.Round);
    }

    private void DrawStatusBadge(DrawingContext context, UsageIndicatorState state)
    {
        const double badgeRadius = 3.8;
        var badgeCenter = new Point(Bounds.Width - badgeRadius - 0.3, Bounds.Height - badgeRadius - 0.3);
        IBrush? badgeBrush = state switch
        {
            UsageIndicatorState.UsingCredits => ThemeBrushes.StatusCredits,
            UsageIndicatorState.Exhausted => ThemeBrushes.StatusDanger,
            UsageIndicatorState.Unavailable => ThemeBrushes.StatusWarning,
            _ => null,
        };

        if (badgeBrush is null)
        {
            return;
        }

        context.DrawEllipse(badgeBrush, _cutoutPen, badgeCenter, badgeRadius, badgeRadius);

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

    private static SolidColorBrush CreateFillBrush(double remainingPercent, bool exhausted, double opacity)
    {
        Color color;
        if (exhausted || remainingPercent <= 10)
        {
            color = ThemeBrushes.StatusDanger.Color;
        }
        else if (remainingPercent <= 25)
        {
            color = ThemeBrushes.StatusWarning.Color;
        }
        else
        {
            color = ThemeBrushes.StatusSuccess.Color;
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