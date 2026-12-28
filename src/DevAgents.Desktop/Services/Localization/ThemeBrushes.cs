// -----------------------------------------------------------------------
// <copyright file="ThemeBrushes.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using Avalonia.Media;

namespace DevAgents.Desktop.Services;

/// <summary>Provides theme-synchronized brushes for programmatic rendering and view models.</summary>
internal static class ThemeBrushes
{
    public static SolidColorBrush StatusInfo { get; } = new(Color.Parse("#2563D5"));

    public static SolidColorBrush StatusSuccess { get; } = new(Color.Parse("#15803D"));

    public static SolidColorBrush StatusWarning { get; } = new(Color.Parse("#A16207"));

    public static SolidColorBrush StatusDanger { get; } = new(Color.Parse("#B63838"));

    public static SolidColorBrush StatusNeutral { get; } = new(Color.Parse("#65758B"));

    public static SolidColorBrush TextPrimary { get; } = new(Color.Parse("#334762"));

    public static SolidColorBrush StatusCredits { get; } = new(Color.Parse("#7C3AED"));

    public static SolidColorBrush GraphEdge { get; } = new(Color.Parse("#94A3B8"));

    public static SolidColorBrush AnnotationHighlight { get; } = new(Color.Parse("#58FFDD4F"));

    public static SolidColorBrush UsageTrack { get; } = new(Color.Parse("#4865758B"));

    public static SolidColorBrush UsageUnavailable { get; } = new(Color.Parse("#9665758B"));

    public static SolidColorBrush UsageWash { get; } = new(Color.Parse("#12DC2626"));

    public static SolidColorBrush UsageCreditsTrack { get; } = new(Color.Parse("#407C3AED"));

    public static SolidColorBrush UsageCutout { get; } = new(Color.Parse("#F8FAFC"));

    public static SolidColorBrush IconCategoryWorkspace { get; } = new(Color.Parse("#C66A1D"));

    public static SolidColorBrush IconCategoryCode { get; } = new(Color.Parse("#3465B8"));

    public static SolidColorBrush IconCategoryExecution { get; } = new(Color.Parse("#237A57"));

    public static SolidColorBrush IconCategoryAi { get; } = new(Color.Parse("#6D54C4"));

    public static SolidColorBrush IconCategoryGit { get; } = new(Color.Parse("#1F7A8C"));

    public static SolidColorBrush IconCategoryDanger { get; } = new(Color.Parse("#B84747"));

    public static SolidColorBrush BrandCodex { get; } = new(Color.Parse("#1D7F68"));

    public static SolidColorBrush BrandClaude { get; } = new(Color.Parse("#C4633E"));

    public static SolidColorBrush BrandGemini { get; } = new(Color.Parse("#3B6ED8"));

    public static SolidColorBrush BrandAcp { get; } = new(Color.Parse("#6D54C4"));

    public static SolidColorBrush DiffAddedSurface { get; } = new(Color.Parse("#1815803D"));

    public static SolidColorBrush DiffAddedText { get; } = new(Color.Parse("#15803D"));

    public static SolidColorBrush DiffRemovedSurface { get; } = new(Color.Parse("#18B63838"));

    public static SolidColorBrush DiffRemovedText { get; } = new(Color.Parse("#B63838"));

    public static SolidColorBrush DiffHunkSurface { get; } = new(Color.Parse("#162563D5"));

    public static SolidColorBrush DiffHunkText { get; } = new(Color.Parse("#1E40AF"));

    private static readonly (string ResourceKey, SolidColorBrush Brush)[] _bindings =
    [
        ("StatusInfoBrush", StatusInfo),
        ("StatusSuccessBrush", StatusSuccess),
        ("StatusWarningBrush", StatusWarning),
        ("StatusDangerBrush", StatusDanger),
        ("StatusNeutralBrush", StatusNeutral),
        ("TextPrimaryBrush", TextPrimary),
        ("StatusCreditsBrush", StatusCredits),
        ("GraphEdgeBrush", GraphEdge),
        ("AnnotationHighlightBrush", AnnotationHighlight),
        ("UsageTrackBrush", UsageTrack),
        ("UsageUnavailableBrush", UsageUnavailable),
        ("UsageWashBrush", UsageWash),
        ("UsageCreditsTrackBrush", UsageCreditsTrack),
        ("UsageCutoutBrush", UsageCutout),
        ("IconCategoryWorkspaceBrush", IconCategoryWorkspace),
        ("IconCategoryCodeBrush", IconCategoryCode),
        ("IconCategoryExecutionBrush", IconCategoryExecution),
        ("IconCategoryAiBrush", IconCategoryAi),
        ("IconCategoryGitBrush", IconCategoryGit),
        ("IconCategoryDangerBrush", IconCategoryDanger),
        ("BrandCodexBrush", BrandCodex),
        ("BrandClaudeBrush", BrandClaude),
        ("BrandGeminiBrush", BrandGemini),
        ("BrandAcpBrush", BrandAcp),
        ("DiffAddedSurfaceBrush", DiffAddedSurface),
        ("DiffAddedTextBrush", DiffAddedText),
        ("DiffRemovedSurfaceBrush", DiffRemovedSurface),
        ("DiffRemovedTextBrush", DiffRemovedText),
        ("DiffHunkSurfaceBrush", DiffHunkSurface),
        ("DiffHunkTextBrush", DiffHunkText),
    ];

    private static WeakReference<Avalonia.Application>? _attachedApp;

    public static void Attach(Avalonia.Application app)
    {
        Sync(app);
        if (_attachedApp?.TryGetTarget(out var existing) == true && ReferenceEquals(existing, app))
        {
            return;
        }

        _attachedApp = new(app);
        app.ActualThemeVariantChanged += (_, _) => Sync(app);
    }

    internal static void Sync(Avalonia.Application app)
    {
        var theme = app.ActualThemeVariant;
        foreach (var (resourceKey, brush) in _bindings)
        {
            if (app.TryGetResource(resourceKey, theme, out var value)
                && value is ISolidColorBrush resolved
                && brush.Color != resolved.Color)
            {
                brush.Color = resolved.Color;
            }
        }
    }
}