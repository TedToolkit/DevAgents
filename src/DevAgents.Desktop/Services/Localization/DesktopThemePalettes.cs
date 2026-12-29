// -----------------------------------------------------------------------
// <copyright file="DesktopThemePalettes.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Runtime.CompilerServices;
using System.Text.Json;

using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Styling;

using DevAgents.Application.Contracts.Dtos;
using DevAgents.Desktop.Models;

namespace DevAgents.Desktop.Services;

internal static class DesktopThemePalettes
{
    private const string MARKER_KEY = "__DevAgentsThemePaletteDictionary";

    private const int SLOT_SURFACE_PANEL = 0;

    private const int SLOT_SURFACE_CANVAS = 1;

    private const int SLOT_ACTION_PRIMARY = 25;

    private const int SLOT_ICON_WORKSPACE = 56;

    private const int SLOT_ICON_EXECUTION = 58;

    private const int SLOT_ICON_AI = 59;

    private const int SLOT_ICON_GIT = 60;

    private sealed class LiveThemeHost(
        ResourceDictionary root,
        SolidColorBrush[] lightBrushes,
        SolidColorBrush[] darkBrushes)
    {
        public ResourceDictionary Root { get; } = root;

        public SolidColorBrush[] LightBrushes { get; } = lightBrushes;

        public SolidColorBrush[] DarkBrushes { get; } = darkBrushes;

        public AppearancePalette? LastPalette { get; set; }

        public CustomThemePalette? LastCustomTheme { get; set; }

        public bool IsDirty { get; set; }
    }

    private sealed class CachedPalette
    {
        public CachedPalette(PaletteSeed lightSeed, PaletteSeed darkSeed)
        {
            Light = ExpandSeed(lightSeed, isDark: false);
            Dark = ExpandSeed(darkSeed, isDark: true);
            LightPreview = BuildPreview(Light);
            DarkPreview = BuildPreview(Dark);
        }

        public Color[] Light { get; }

        public Color[] Dark { get; }

        public ThemePalettePreview LightPreview { get; }

        public ThemePalettePreview DarkPreview { get; }
    }

    private sealed record PaletteSeed(
        string Panel,
        string Canvas,
        string Raised,
        string Inset,
        string Hover,
        string Selected,
        string BorderOutline,
        string BorderSelection,
        string GraphEdge,
        string TextMuted,
        string TextSecondary,
        string TextPrimary,
        string TextHeading,
        string ActionPrimary,
        string ActionDanger,
        string Link,
        string AccentText,
        string StatusInfo,
        string StatusSuccess,
        string StatusWarning,
        string StatusDanger,
        string StatusCredits,
        string IconWorkspace,
        string IconCode,
        string IconExecution,
        string IconAi,
        string IconGit,
        string IconDanger,
        string BrandCodex,
        string BrandClaude,
        string BrandGemini,
        string BrandAcp);

    private static readonly string[] _tokenKeys =
    [
        "SurfacePanelBrush",
        "SurfaceCanvasBrush",
        "SurfaceRaisedBrush",
        "SurfaceInsetBrush",
        "SurfaceBadgeBrush",
        "SurfaceHoverBrush",
        "SurfaceFooterBrush",
        "SurfaceSelectedBrush",
        "InputSurfaceBrush",
        "InputSurfaceHoverBrush",
        "InputSurfaceDisabledBrush",
        "InputBorderBrush",
        "InputBorderHoverBrush",
        "InputBorderFocusBrush",
        "PopupSurfaceBrush",
        "PopupBorderBrush",
        "BorderSelectionBrush",
        "BorderOutlineBrush",
        "BorderDividerBrush",
        "GraphEdgeBrush",
        "TextMutedBrush",
        "TextSecondaryBrush",
        "TextPrimaryBrush",
        "TextHeadingBrush",
        "TextDangerBrush",
        "ActionPrimaryBrush",
        "ActionPrimaryHoverBrush",
        "ActionDangerBrush",
        "ActionDangerHoverBrush",
        "ActionForegroundBrush",
        "PrimarySplitDividerBrush",
        "LinkBrush",
        "AccentTextBrush",
        "TextSelectionBrush",
        "TextSelectionForegroundBrush",
        "AnnotationHighlightBrush",
        "AnnotationQuoteBorderBrush",
        "StatusInfoBrush",
        "StatusSuccessBrush",
        "StatusWarningBrush",
        "StatusDangerBrush",
        "StatusNeutralBrush",
        "StatusCreditsBrush",
        "ActivityStateInfoSurfaceBrush",
        "ActivityStateInfoBorderBrush",
        "ActivityStateSuccessSurfaceBrush",
        "ActivityStateSuccessBorderBrush",
        "ActivityStateWarningSurfaceBrush",
        "ActivityStateWarningBorderBrush",
        "ActivityStateDangerSurfaceBrush",
        "ActivityStateDangerBorderBrush",
        "UsageTrackBrush",
        "UsageUnavailableBrush",
        "UsageWashBrush",
        "UsageCreditsTrackBrush",
        "UsageCutoutBrush",
        "IconCategoryWorkspaceBrush",
        "IconCategoryCodeBrush",
        "IconCategoryExecutionBrush",
        "IconCategoryAiBrush",
        "IconCategoryGitBrush",
        "IconCategoryDangerBrush",
        "BrandCodexBrush",
        "BrandClaudeBrush",
        "BrandGeminiBrush",
        "BrandAcpBrush",
    ];

    private static readonly HashSet<string> _knownBrushKeys = new(_tokenKeys, StringComparer.Ordinal);

    private static readonly Dictionary<string, int> _keyToIndex = BuildKeyIndex();

    private static readonly int _linkBrushIndex = _keyToIndex["LinkBrush"];

    private static readonly ConditionalWeakTable<Avalonia.Application, LiveThemeHost> _hosts = [];

    private static readonly Dictionary<AppearancePalette, CachedPalette> _palettes = new()
    {
        [AppearancePalette.Slate] = new(
            new(
                Panel: "#FFFFFF", Canvas: "#F4F6FA", Raised: "#F8FAFD", Inset: "#F0F4FA",
                Hover: "#E4E8EF", Selected: "#EAF0FD", BorderOutline: "#DAE2EE", BorderSelection: "#DCE8FC",
                GraphEdge: "#94A3B8", TextMuted: "#65758B", TextSecondary: "#53677F", TextPrimary: "#334762",
                TextHeading: "#26364D", ActionPrimary: "#2563D5", ActionDanger: "#B63838", Link: "#3769B9",
                AccentText: "#2458B8", StatusInfo: "#2563D5", StatusSuccess: "#15803D", StatusWarning: "#A16207",
                StatusDanger: "#B63838", StatusCredits: "#7C3AED", IconWorkspace: "#C66A1D", IconCode: "#3465B8",
                IconExecution: "#237A57", IconAi: "#6D54C4", IconGit: "#1F7A8C", IconDanger: "#B84747",
                BrandCodex: "#1D7F68", BrandClaude: "#C4633E", BrandGemini: "#3B6ED8", BrandAcp: "#6D54C4"),
            new(
                Panel: "#222936", Canvas: "#191F29", Raised: "#212A38", Inset: "#293444",
                Hover: "#29384D", Selected: "#293E5A", BorderOutline: "#3D4B5E", BorderSelection: "#324D75",
                GraphEdge: "#64748B", TextMuted: "#AEBBD0", TextSecondary: "#B4C3D8", TextPrimary: "#D0DBEE",
                TextHeading: "#E3EBFA", ActionPrimary: "#2563D5", ActionDanger: "#B63838", Link: "#8AB8FF",
                AccentText: "#94BFFF", StatusInfo: "#60A5FA", StatusSuccess: "#4ADE80", StatusWarning: "#FACC15",
                StatusDanger: "#F87171", StatusCredits: "#A78BFA", IconWorkspace: "#E59B56", IconCode: "#6EA5F5",
                IconExecution: "#5BC795", IconAi: "#A994F5", IconGit: "#52BFD1", IconDanger: "#E87C7C",
                BrandCodex: "#58C8AE", BrandClaude: "#E89674", BrandGemini: "#7BA8FA", BrandAcp: "#A994F5")),
        [AppearancePalette.Neutral] = new(
            new(
                Panel: "#FFFFFF", Canvas: "#F2F2F2", Raised: "#F7F7F7", Inset: "#EBEBEB",
                Hover: "#E0E0E0", Selected: "#E3EBF6", BorderOutline: "#D6D6D6", BorderSelection: "#C5D7F2",
                GraphEdge: "#8C8C8C", TextMuted: "#686868", TextSecondary: "#525252", TextPrimary: "#2B2B2B",
                TextHeading: "#1A1A1A", ActionPrimary: "#4772B3", ActionDanger: "#B33E3E", Link: "#3B66A8",
                AccentText: "#355C99", StatusInfo: "#3B6FB6", StatusSuccess: "#2B7A4B", StatusWarning: "#A46418",
                StatusDanger: "#B33E3E", StatusCredits: "#7A52B8", IconWorkspace: "#C96E24", IconCode: "#3B6FB6",
                IconExecution: "#2D8054", IconAi: "#7654B8", IconGit: "#267A8C", IconDanger: "#B84747",
                BrandCodex: "#267D67", BrandClaude: "#C2613C", BrandGemini: "#3B6FB6", BrandAcp: "#7654B8"),
            new(
                Panel: "#2D2D2D", Canvas: "#232323", Raised: "#333333", Inset: "#383838",
                Hover: "#404040", Selected: "#34465F", BorderOutline: "#444444", BorderSelection: "#4772B3",
                GraphEdge: "#7A7A7A", TextMuted: "#9E9E9E", TextSecondary: "#BDBDBD", TextPrimary: "#E0E0E0",
                TextHeading: "#F2F2F2", ActionPrimary: "#4772B3", ActionDanger: "#B84747", Link: "#7CA8EB",
                AccentText: "#8BB5F5", StatusInfo: "#6D9BE0", StatusSuccess: "#5EC486", StatusWarning: "#E8BA4A",
                StatusDanger: "#E87676", StatusCredits: "#A68CE8", IconWorkspace: "#E69B56", IconCode: "#6D9BE0",
                IconExecution: "#5EC486", IconAi: "#A68CE8", IconGit: "#54B9CC", IconDanger: "#E87676",
                BrandCodex: "#59C2A8", BrandClaude: "#E39171", BrandGemini: "#76A4EB", BrandAcp: "#A68CE8")),
        [AppearancePalette.Catppuccin] = new(
            new(
                Panel: "#EFF1F5", Canvas: "#E6E9EF", Raised: "#F5F7FA", Inset: "#DCE0E8",
                Hover: "#CCD0DA", Selected: "#DCE2F7", BorderOutline: "#C5C9D4", BorderSelection: "#B8C7F5",
                GraphEdge: "#8C8FA1", TextMuted: "#6C6F85", TextSecondary: "#5C5F77", TextPrimary: "#4C4F69",
                TextHeading: "#2E3147", ActionPrimary: "#1E66F5", ActionDanger: "#D20F39", Link: "#1E66F5",
                AccentText: "#1E66F5", StatusInfo: "#1E66F5", StatusSuccess: "#40A02B", StatusWarning: "#DF8E1D",
                StatusDanger: "#D20F39", StatusCredits: "#8839EF", IconWorkspace: "#DF8E1D", IconCode: "#1E66F5",
                IconExecution: "#40A02B", IconAi: "#8839EF", IconGit: "#179299", IconDanger: "#D20F39",
                BrandCodex: "#179299", BrandClaude: "#FE640B", BrandGemini: "#1E66F5", BrandAcp: "#8839EF"),
            new(
                Panel: "#1E1E2E", Canvas: "#181825", Raised: "#242436", Inset: "#2A2B3D",
                Hover: "#313244", Selected: "#2E3554", BorderOutline: "#3B3D52", BorderSelection: "#495B96",
                GraphEdge: "#6C7086", TextMuted: "#9399B2", TextSecondary: "#BAC2DE", TextPrimary: "#CDD6F4",
                TextHeading: "#EAEFFA", ActionPrimary: "#5B73E8", ActionDanger: "#D24A6B", Link: "#89B4FA",
                AccentText: "#9EC2FC", StatusInfo: "#89B4FA", StatusSuccess: "#A6E3A1", StatusWarning: "#F9E2AF",
                StatusDanger: "#F38BA8", StatusCredits: "#CBA6F7", IconWorkspace: "#FAB387", IconCode: "#89B4FA",
                IconExecution: "#A6E3A1", IconAi: "#CBA6F7", IconGit: "#94E2D5", IconDanger: "#F38BA8",
                BrandCodex: "#94E2D5", BrandClaude: "#FAB387", BrandGemini: "#89B4FA", BrandAcp: "#CBA6F7")),
        [AppearancePalette.Nord] = new(
            new(
                Panel: "#F7F9FC", Canvas: "#ECEFF4", Raised: "#F2F4F8", Inset: "#E5E9F0",
                Hover: "#D8DEE9", Selected: "#DCE6F2", BorderOutline: "#D2D9E5", BorderSelection: "#B4C8E0",
                GraphEdge: "#7B88A1", TextMuted: "#5E6B82", TextSecondary: "#4C566A", TextPrimary: "#3B4252",
                TextHeading: "#2E3440", ActionPrimary: "#5E81AC", ActionDanger: "#BF616A", Link: "#4D729E",
                AccentText: "#456894", StatusInfo: "#5E81AC", StatusSuccess: "#5A8F5A", StatusWarning: "#B87A3D",
                StatusDanger: "#BF616A", StatusCredits: "#9A6F94", IconWorkspace: "#C97A58", IconCode: "#5E81AC",
                IconExecution: "#5A8F5A", IconAi: "#9A6F94", IconGit: "#4C8FA0", IconDanger: "#BF616A",
                BrandCodex: "#4C8FA0", BrandClaude: "#C97A58", BrandGemini: "#5E81AC", BrandAcp: "#9A6F94"),
            new(
                Panel: "#2E3440", Canvas: "#242933", Raised: "#353C4A", Inset: "#3B4252",
                Hover: "#434C5E", Selected: "#39485E", BorderOutline: "#434C5E", BorderSelection: "#5E81AC",
                GraphEdge: "#6E7A94", TextMuted: "#9BA7BD", TextSecondary: "#B8C2D4", TextPrimary: "#D8DEE9",
                TextHeading: "#ECEFF4", ActionPrimary: "#5E81AC", ActionDanger: "#BF616A", Link: "#88C0D0",
                AccentText: "#97CCDB", StatusInfo: "#81A1C1", StatusSuccess: "#A3BE8C", StatusWarning: "#EBCB8B",
                StatusDanger: "#D97780", StatusCredits: "#B48EAD", IconWorkspace: "#D08770", IconCode: "#81A1C1",
                IconExecution: "#A3BE8C", IconAi: "#B48EAD", IconGit: "#88C0D0", IconDanger: "#D97780",
                BrandCodex: "#8FBCBB", BrandClaude: "#D08770", BrandGemini: "#81A1C1", BrandAcp: "#B48EAD")),
        [AppearancePalette.WarmPaper] = new(
            new(
                Panel: "#FBF6EC", Canvas: "#F3EBDC", Raised: "#F7F1E5", Inset: "#ECE2CF",
                Hover: "#E2D6BE", Selected: "#EFE0C5", BorderOutline: "#DBCEB6", BorderSelection: "#DFC191",
                GraphEdge: "#928374", TextMuted: "#7C6F64", TextSecondary: "#665C54", TextPrimary: "#3C3836",
                TextHeading: "#282828", ActionPrimary: "#B5651D", ActionDanger: "#B8332A", Link: "#076678",
                AccentText: "#9D5414", StatusInfo: "#076678", StatusSuccess: "#79740E", StatusWarning: "#B57614",
                StatusDanger: "#9D0006", StatusCredits: "#8F3F71", IconWorkspace: "#B5651D", IconCode: "#3B6B8C",
                IconExecution: "#5E7B2B", IconAi: "#8F3F71", IconGit: "#427B58", IconDanger: "#B8332A",
                BrandCodex: "#427B58", BrandClaude: "#AF3A03", BrandGemini: "#3B6B8C", BrandAcp: "#8F3F71"),
            new(
                Panel: "#282523", Canvas: "#1E1C1B", Raised: "#302C29", Inset: "#37322E",
                Hover: "#423C37", Selected: "#473B2E", BorderOutline: "#46403B", BorderSelection: "#8C6338",
                GraphEdge: "#928374", TextMuted: "#A89984", TextSecondary: "#BDAE93", TextPrimary: "#EBDBB2",
                TextHeading: "#FBF1C7", ActionPrimary: "#C26D24", ActionDanger: "#CC241D", Link: "#83A598",
                AccentText: "#FABD2F", StatusInfo: "#83A598", StatusSuccess: "#B8BB26", StatusWarning: "#FABD2F",
                StatusDanger: "#FB4934", StatusCredits: "#D3869B", IconWorkspace: "#FE8019", IconCode: "#83A598",
                IconExecution: "#B8BB26", IconAi: "#D3869B", IconGit: "#8EC07C", IconDanger: "#FB4934",
                BrandCodex: "#8EC07C", BrandClaude: "#FE8019", BrandGemini: "#83A598", BrandAcp: "#D3869B")),
        [AppearancePalette.TokyoNight] = new(
            new(
                Panel: "#F5F6FA", Canvas: "#E9ECF5", Raised: "#FAFBFD", Inset: "#DFE3F0",
                Hover: "#CED4E6", Selected: "#DDE4FA", BorderOutline: "#CCD2E3", BorderSelection: "#B2C2F0",
                GraphEdge: "#7A84A3", TextMuted: "#616B8A", TextSecondary: "#4D5675", TextPrimary: "#374066",
                TextHeading: "#202642", ActionPrimary: "#3B5FC4", ActionDanger: "#A83B4E", Link: "#34548A",
                AccentText: "#2F50B0", StatusInfo: "#34548A", StatusSuccess: "#485E30", StatusWarning: "#8F5E15",
                StatusDanger: "#A83B4E", StatusCredits: "#5A4A78", IconWorkspace: "#965027", IconCode: "#34548A",
                IconExecution: "#387068", IconAi: "#6E529E", IconGit: "#166775", IconDanger: "#A83B4E",
                BrandCodex: "#387068", BrandClaude: "#965027", BrandGemini: "#34548A", BrandAcp: "#6E529E"),
            new(
                Panel: "#24283B", Canvas: "#1A1B26", Raised: "#292E42", Inset: "#2F3549",
                Hover: "#363D57", Selected: "#2E3C64", BorderOutline: "#3B4261", BorderSelection: "#4E71D6",
                GraphEdge: "#565F89", TextMuted: "#828BB8", TextSecondary: "#A9B1D6", TextPrimary: "#C0CAF5",
                TextHeading: "#DCE3FA", ActionPrimary: "#4E71D6", ActionDanger: "#C74C63", Link: "#7AA2F7",
                AccentText: "#89B0FF", StatusInfo: "#7AA2F7", StatusSuccess: "#9ECE6A", StatusWarning: "#E0AF68",
                StatusDanger: "#F7768E", StatusCredits: "#BB9AF7", IconWorkspace: "#FF9E64", IconCode: "#7AA2F7",
                IconExecution: "#9ECE6A", IconAi: "#BB9AF7", IconGit: "#7DCFFF", IconDanger: "#F7768E",
                BrandCodex: "#73DACA", BrandClaude: "#FF9E64", BrandGemini: "#7AA2F7", BrandAcp: "#BB9AF7")),
    };

    public static IReadOnlySet<string> KnownBrushKeys
    {
        get
        {
            return _knownBrushKeys;
        }
    }

    public static void Apply(
        Avalonia.Application application,
        AppearancePalette palette,
        CustomThemePalette? customTheme = null)
    {
        ArgumentNullException.ThrowIfNull(application);
        var cached = ResolveBase(palette, customTheme);
        var host = GetOrCreateHost(application, cached.Light, cached.Dark);
        if (!host.IsDirty && host.LastPalette == palette && Equals(host.LastCustomTheme, customTheme))
        {
            ThemeBrushes.Sync(application);
            return;
        }

        UpdateBrushArray(host.LightBrushes, cached.Light, palette == AppearancePalette.Custom ? customTheme?.Light : null);
        UpdateBrushArray(host.DarkBrushes, cached.Dark, palette == AppearancePalette.Custom ? customTheme?.Dark : null);
        SyncSystemAccentColors(host);
        host.LastPalette = palette;
        host.LastCustomTheme = customTheme;
        host.IsDirty = false;
        ThemeBrushes.Sync(application);
    }

    public static void ApplySingleToken(Avalonia.Application application, bool isDark, string key, string hex)
    {
        ArgumentNullException.ThrowIfNull(application);
        if (!_hosts.TryGetValue(application, out var host)
            || !_keyToIndex.TryGetValue(key, out var slot)
            || !CustomThemePalette.IsValidHexColor(hex))
        {
            return;
        }

        var brushes = isDark ? host.DarkBrushes : host.LightBrushes;
        var color = Color.Parse(hex);
        if (brushes[slot].Color != color)
        {
            brushes[slot].Color = color;
            if (slot == _linkBrushIndex)
            {
                SyncSystemAccentColors(host);
            }
        }

        host.IsDirty = true;
        ThemeBrushes.Sync(application);
    }

    public static ThemePalettePreview GetPreview(
        AppearancePalette palette,
        bool isDark,
        CustomThemePalette? customTheme = null)
    {
        var cached = ResolveBase(palette, customTheme);
        var basePreview = isDark ? cached.DarkPreview : cached.LightPreview;
        if (palette != AppearancePalette.Custom)
        {
            return basePreview;
        }

        var overrides = isDark ? customTheme?.Dark : customTheme?.Light;
        if (overrides is not { Count: > 0, })
        {
            return basePreview;
        }

        return new(
            ResolvePreviewColor(overrides, "SurfaceCanvasBrush", basePreview.Canvas),
            ResolvePreviewColor(overrides, "SurfacePanelBrush", basePreview.Panel),
            ResolvePreviewColor(overrides, "ActionPrimaryBrush", basePreview.Primary),
            ResolvePreviewColor(overrides, "IconCategoryWorkspaceBrush", basePreview.WorkspaceIcon),
            ResolvePreviewColor(overrides, "IconCategoryExecutionBrush", basePreview.ExecutionIcon),
            ResolvePreviewColor(overrides, "IconCategoryAiBrush", basePreview.AiIcon),
            ResolvePreviewColor(overrides, "IconCategoryGitBrush", basePreview.GitIcon));
    }

    public static Color GetColor(
        AppearancePalette palette,
        bool isDark,
        string key,
        CustomThemePalette? customTheme = null)
    {
        if (!_keyToIndex.TryGetValue(key, out var slot))
        {
            return Colors.Transparent;
        }

        if (palette == AppearancePalette.Custom)
        {
            var overrides = isDark ? customTheme?.Dark : customTheme?.Light;
            if (overrides is not null
                && overrides.TryGetValue(key, out var hex)
                && CustomThemePalette.IsValidHexColor(hex))
            {
                return Color.Parse(hex);
            }
        }

        var cached = ResolveBase(palette, customTheme);
        return (isDark ? cached.Dark : cached.Light)[slot];
    }

    public static Dictionary<string, string> ResolveTokens(
        AppearancePalette palette,
        bool isDark,
        CustomThemePalette? customTheme = null)
    {
        var cached = ResolveBase(palette, customTheme);
        var baseColors = isDark ? cached.Dark : cached.Light;
        IReadOnlyDictionary<string, string>? overrides = null;
        if (palette == AppearancePalette.Custom)
        {
            overrides = isDark ? customTheme?.Dark : customTheme?.Light;
        }

        return ToHexDictionary(baseColors, overrides);
    }

    public static string ExportCustomThemeJson(AppearancePalette activePalette, CustomThemePalette? customTheme)
    {
        var effectiveBase = activePalette == AppearancePalette.Custom
            ? NormalizeBasePalette(customTheme?.BasePalette)
            : NormalizeBasePalette(activePalette);
        var cached = Resolve(effectiveBase);
        var light = ToHexDictionary(cached.Light, activePalette == AppearancePalette.Custom ? customTheme?.Light : null);
        var dark = ToHexDictionary(cached.Dark, activePalette == AppearancePalette.Custom ? customTheme?.Dark : null);
        var exported = new CustomThemePalette(effectiveBase, light, dark);
        return JsonSerializer.Serialize(exported, DesktopThemeJsonContext.Default.CustomThemePalette);
    }

    private static CachedPalette ResolveBase(AppearancePalette palette, CustomThemePalette? customTheme)
    {
        var effectiveBase = palette == AppearancePalette.Custom
            ? NormalizeBasePalette(customTheme?.BasePalette)
            : palette;
        return Resolve(effectiveBase);
    }

    public static bool TryImportCustomThemeJson(string json, out CustomThemePalette? imported, out string? error)
    {
        imported = null;
        error = null;
        if (string.IsNullOrWhiteSpace(json))
        {
            error = "Theme JSON is empty.";
            return false;
        }

        CustomThemePalette? parsed;
        try
        {
            parsed = JsonSerializer.Deserialize(json, DesktopThemeJsonContext.Default.CustomThemePalette);
        }
        catch (JsonException exception)
        {
            error = exception.Message;
            return false;
        }

        if (parsed is null || !CustomThemePalette.IsValid(parsed))
        {
            error = "Invalid custom theme format.";
            return false;
        }

        var basePalette = NormalizeBasePalette(parsed.BasePalette);
        var cached = Resolve(basePalette);
        var lightDiff = FilterAndNormalizeOverrides(cached.Light, parsed.Light, out var lightError);
        if (lightError is not null)
        {
            error = lightError;
            return false;
        }

        var darkDiff = FilterAndNormalizeOverrides(cached.Dark, parsed.Dark, out var darkError);
        if (darkError is not null)
        {
            error = darkError;
            return false;
        }

        imported = new(basePalette, lightDiff, darkDiff);
        return true;
    }

    private static Dictionary<string, int> BuildKeyIndex()
    {
        var map = new Dictionary<string, int>(_tokenKeys.Length, StringComparer.Ordinal);
        for (var i = 0; i < _tokenKeys.Length; i++)
        {
            map[_tokenKeys[i]] = i;
        }

        return map;
    }

    private static AppearancePalette NormalizeBasePalette(AppearancePalette? palette)
    {
        return palette is { } value && value != AppearancePalette.Custom && _palettes.ContainsKey(value)
            ? value
            : AppearancePalette.Slate;
    }

    private static CachedPalette Resolve(AppearancePalette palette)
    {
        return _palettes.TryGetValue(palette, out var cached)
            ? cached
            : _palettes[AppearancePalette.Slate];
    }

    private static Dictionary<string, string>? FilterAndNormalizeOverrides(
        Color[] baseColors,
        IReadOnlyDictionary<string, string>? overrides,
        out string? error)
    {
        error = null;
        if (overrides is null || overrides.Count == 0)
        {
            return null;
        }

        Dictionary<string, string>? diff = null;
        foreach (var pair in overrides)
        {
            if (!_keyToIndex.TryGetValue(pair.Key, out var slot))
            {
                error = $"Unknown theme token '{pair.Key}'.";
                return null;
            }

            var normalized = pair.Value.Trim().ToUpperInvariant();
            var baseHex = FormatHex(in baseColors[slot]);
            if (string.Equals(baseHex, normalized, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            diff ??= new(StringComparer.Ordinal);
            diff[pair.Key] = normalized;
        }

        return diff;
    }

    private static LiveThemeHost GetOrCreateHost(
        Avalonia.Application application,
        Color[] lightColors,
        Color[] darkColors)
    {
        if (_hosts.TryGetValue(application, out var existingHost)
            && application.Resources.MergedDictionaries.Contains(existingHost.Root))
        {
            return existingHost;
        }

        var lightBrushes = new SolidColorBrush[_tokenKeys.Length];
        var darkBrushes = new SolidColorBrush[_tokenKeys.Length];
        var root = new ResourceDictionary() { [MARKER_KEY] = true, };
        root.ThemeDictionaries[ThemeVariant.Light] = BuildVariantDictionary(lightColors, lightBrushes);
        root.ThemeDictionaries[ThemeVariant.Dark] = BuildVariantDictionary(darkColors, darkBrushes);

        var merged = application.Resources.MergedDictionaries;
        var replaced = false;
        for (var i = 0; i < merged.Count; i++)
        {
            if (merged[i] is ResourceDictionary existing
                && (existing.ContainsKey(MARKER_KEY)
                    || existing.TryGetResource("SurfacePanelBrush", ThemeVariant.Light, out _)))
            {
                merged[i] = root;
                replaced = true;
                break;
            }
        }

        if (!replaced)
        {
            merged.Add(root);
        }

        var host = new LiveThemeHost(root, lightBrushes, darkBrushes);
        _hosts.AddOrUpdate(application, host);
        return host;
    }

    private static ResourceDictionary BuildVariantDictionary(Color[] colors, SolidColorBrush[] brushes)
    {
        var dictionary = new ResourceDictionary();
        for (var i = 0; i < _tokenKeys.Length; i++)
        {
            var brush = new SolidColorBrush(colors[i]);
            dictionary[_tokenKeys[i]] = brush;
            brushes[i] = brush;
        }

        dictionary["SystemAccentColorDark2"] = colors[_linkBrushIndex];
        dictionary["SystemAccentColorLight2"] = colors[_linkBrushIndex];
        return dictionary;
    }

    private static void SyncSystemAccentColors(LiveThemeHost host)
    {
        if (host.Root.ThemeDictionaries.TryGetValue(ThemeVariant.Light, out var lightProvider)
            && lightProvider is ResourceDictionary lightDict)
        {
            var lightLink = host.LightBrushes[_linkBrushIndex].Color;
            lightDict["SystemAccentColorDark2"] = lightLink;
            lightDict["SystemAccentColorLight2"] = lightLink;
        }

        if (!host.Root.ThemeDictionaries.TryGetValue(ThemeVariant.Dark, out var darkProvider)
            || darkProvider is not ResourceDictionary darkDict)
        {
            return;
        }

        var darkLink = host.DarkBrushes[_linkBrushIndex].Color;
        darkDict["SystemAccentColorDark2"] = darkLink;
        darkDict["SystemAccentColorLight2"] = darkLink;
    }

    private static void UpdateBrushArray(
        SolidColorBrush[] brushes,
        Color[] baseColors,
        IReadOnlyDictionary<string, string>? overrides)
    {
        for (var i = 0; i < baseColors.Length; i++)
        {
            var target = baseColors[i];
            if (brushes[i].Color != target)
            {
                brushes[i].Color = target;
            }
        }

        if (overrides is null)
        {
            return;
        }

        foreach (var pair in overrides)
        {
            if (_keyToIndex.TryGetValue(pair.Key, out var slot)
                && CustomThemePalette.IsValidHexColor(pair.Value))
            {
                var overrideColor = Color.Parse(pair.Value);
                if (brushes[slot].Color != overrideColor)
                {
                    brushes[slot].Color = overrideColor;
                }
            }
        }
    }

    private static Dictionary<string, string> ToHexDictionary(
        Color[] baseColors,
        IReadOnlyDictionary<string, string>? overrides)
    {
        var tokens = new Dictionary<string, string>(_tokenKeys.Length, StringComparer.Ordinal);
        for (var i = 0; i < _tokenKeys.Length; i++)
        {
            tokens[_tokenKeys[i]] = FormatHex(in baseColors[i]);
        }

        if (overrides is not null)
        {
            foreach (var pair in overrides)
            {
                if (_knownBrushKeys.Contains(pair.Key) && CustomThemePalette.IsValidHexColor(pair.Value))
                {
                    tokens[pair.Key] = pair.Value.Trim().ToUpperInvariant();
                }
            }
        }

        return tokens;
    }

    private static Color ResolvePreviewColor(
        IReadOnlyDictionary<string, string> overrides,
        string key,
        in Color fallback)
    {
        return overrides.TryGetValue(key, out var hex) && CustomThemePalette.IsValidHexColor(hex)
            ? Color.Parse(hex)
            : fallback;
    }

    private static ThemePalettePreview BuildPreview(Color[] colors)
    {
        return new(
            colors[SLOT_SURFACE_CANVAS],
            colors[SLOT_SURFACE_PANEL],
            colors[SLOT_ACTION_PRIMARY],
            colors[SLOT_ICON_WORKSPACE],
            colors[SLOT_ICON_EXECUTION],
            colors[SLOT_ICON_AI],
            colors[SLOT_ICON_GIT]);
    }

    private static Color[] ExpandSeed(PaletteSeed seed, bool isDark)
    {
        var panel = Color.Parse(seed.Panel);
        var canvas = Color.Parse(seed.Canvas);
        var raised = Color.Parse(seed.Raised);
        var inset = Color.Parse(seed.Inset);
        var hover = Color.Parse(seed.Hover);
        var selected = Color.Parse(seed.Selected);
        var borderOutline = Color.Parse(seed.BorderOutline);
        var borderSelection = Color.Parse(seed.BorderSelection);
        var graphEdge = Color.Parse(seed.GraphEdge);
        var textMuted = Color.Parse(seed.TextMuted);
        var textSecondary = Color.Parse(seed.TextSecondary);
        var textPrimary = Color.Parse(seed.TextPrimary);
        var textHeading = Color.Parse(seed.TextHeading);
        var actionPrimary = Color.Parse(seed.ActionPrimary);
        var actionDanger = Color.Parse(seed.ActionDanger);
        var statusInfo = Color.Parse(seed.StatusInfo);
        var statusSuccess = Color.Parse(seed.StatusSuccess);
        var statusWarning = Color.Parse(seed.StatusWarning);
        var statusDanger = Color.Parse(seed.StatusDanger);
        var statusCredits = Color.Parse(seed.StatusCredits);

        var inputSurface = isDark
            ? Blend(in canvas, in panel, 0.35)
            : Blend(in panel, Colors.White, 0.70);

        return new Color[]
        {
            panel,
            canvas,
            raised,
            inset,
            Blend(in inset, in hover, 0.45),
            hover,
            isDark ? Blend(in canvas, in panel, 0.55) : Blend(in inset, in hover, 0.35),
            selected,
            inputSurface,
            isDark ? Blend(in panel, in raised, 0.50) : Blend(in inputSurface, in raised, 0.55),
            isDark ? canvas : inset,
            borderOutline,
            Blend(in borderOutline, in textMuted, 0.45),
            isDark ? statusInfo : actionPrimary,
            panel,
            borderOutline,
            borderSelection,
            borderOutline,
            Blend(in borderOutline, in panel, 0.40),
            graphEdge,
            textMuted,
            textSecondary,
            textPrimary,
            textHeading,
            statusDanger,
            actionPrimary,
            ShiftLightness(in actionPrimary, isDark ? 0.08 : -0.07),
            actionDanger,
            ShiftLightness(in actionDanger, isDark ? 0.07 : -0.07),
            Colors.White,
            Color.FromArgb(0x45, 0xFF, 0xFF, 0xFF),
            Color.Parse(seed.Link),
            Color.Parse(seed.AccentText),
            Blend(in actionPrimary, in panel, isDark ? 0.45 : 0.72),
            isDark ? Colors.White : textHeading,
            WithAlpha(in statusWarning, isDark ? (byte)0x4D : (byte)0x58),
            statusWarning,
            statusInfo,
            statusSuccess,
            statusWarning,
            statusDanger,
            textMuted,
            statusCredits,
            WithAlpha(in statusInfo, isDark ? (byte)0x24 : (byte)0x14),
            WithAlpha(in statusInfo, isDark ? (byte)0x55 : (byte)0x40),
            WithAlpha(in statusSuccess, isDark ? (byte)0x22 : (byte)0x14),
            WithAlpha(in statusSuccess, isDark ? (byte)0x50 : (byte)0x40),
            WithAlpha(in statusWarning, isDark ? (byte)0x24 : (byte)0x18),
            WithAlpha(in statusWarning, isDark ? (byte)0x55 : (byte)0x48),
            WithAlpha(in statusDanger, isDark ? (byte)0x24 : (byte)0x14),
            WithAlpha(in statusDanger, isDark ? (byte)0x55 : (byte)0x40),
            WithAlpha(in textMuted, isDark ? (byte)0x58 : (byte)0x48),
            WithAlpha(in textMuted, isDark ? (byte)0x91 : (byte)0x96),
            WithAlpha(in statusDanger, isDark ? (byte)0x14 : (byte)0x12),
            WithAlpha(in statusCredits, isDark ? (byte)0x48 : (byte)0x40),
            isDark ? canvas : raised,
            Color.Parse(seed.IconWorkspace),
            Color.Parse(seed.IconCode),
            Color.Parse(seed.IconExecution),
            Color.Parse(seed.IconAi),
            Color.Parse(seed.IconGit),
            Color.Parse(seed.IconDanger),
            Color.Parse(seed.BrandCodex),
            Color.Parse(seed.BrandClaude),
            Color.Parse(seed.BrandGemini),
            Color.Parse(seed.BrandAcp),
        };
    }

    internal static string FormatHex(in Color color)
    {
        return color.A < 255
            ? $"#{color.A:X2}{color.R:X2}{color.G:X2}{color.B:X2}"
            : $"#{color.R:X2}{color.G:X2}{color.B:X2}";
    }

    private static Color WithAlpha(in Color color, byte alpha)
    {
        return Color.FromArgb(alpha, color.R, color.G, color.B);
    }

    private static Color Blend(in Color from, in Color to, double ratio)
    {
        var r = (byte)Math.Clamp((int)Math.Round(from.R + ((to.R - from.R) * ratio)), 0, 255);
        var g = (byte)Math.Clamp((int)Math.Round(from.G + ((to.G - from.G) * ratio)), 0, 255);
        var b = (byte)Math.Clamp((int)Math.Round(from.B + ((to.B - from.B) * ratio)), 0, 255);
        return Color.FromArgb(255, r, g, b);
    }

    private static Color ShiftLightness(in Color color, double delta)
    {
        var target = delta >= 0 ? Colors.White : Colors.Black;
        return Blend(in color, in target, Math.Abs(delta) * 2.0);
    }
}