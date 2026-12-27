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

using SukiUI;
using SukiUI.Models;

namespace DevAgents.Desktop.Services;

internal static class DesktopThemePalettes
{
    private const string MARKER_KEY = "__DevAgentsThemePaletteDictionary";

    private static readonly ConditionalWeakTable<Avalonia.Application, LiveThemeHost> _hosts = [];

    private sealed class LiveThemeHost(
        ResourceDictionary root,
        Dictionary<string, SolidColorBrush> lightBrushes,
        Dictionary<string, SolidColorBrush> darkBrushes)
    {
        public ResourceDictionary Root { get; } = root;

        public Dictionary<string, SolidColorBrush> LightBrushes { get; } = lightBrushes;

        public Dictionary<string, SolidColorBrush> DarkBrushes { get; } = darkBrushes;

        public string? LastSukiName { get; set; }

        public Color? LastSukiPrimary { get; set; }

        public Color? LastSukiAccent { get; set; }
    }

    private sealed record PaletteDefinition(
        string SukiName,
        string SukiPrimary,
        string SukiAccent,
        PaletteVariant Light,
        PaletteVariant Dark);

    private sealed record PaletteVariant(
        string SurfacePanel,
        string SurfaceCanvas,
        string SurfaceRaised,
        string SurfaceInset,
        string SurfaceBadge,
        string SurfaceHover,
        string SurfaceFooter,
        string SurfaceSelected,
        string InputSurface,
        string InputSurfaceHover,
        string InputSurfaceDisabled,
        string InputBorder,
        string InputBorderHover,
        string InputBorderFocus,
        string PopupSurface,
        string PopupBorder,
        string BorderSelection,
        string BorderOutline,
        string BorderDivider,
        string GraphEdge,
        string TextMuted,
        string TextSecondary,
        string TextPrimary,
        string TextHeading,
        string TextDanger,
        string ActionPrimary,
        string ActionPrimaryHover,
        string ActionDanger,
        string ActionDangerHover,
        string ActionForeground,
        string PrimarySplitDivider,
        string Link,
        string AccentText,
        string TextSelection,
        string TextSelectionForeground,
        string AnnotationHighlight,
        string AnnotationQuoteBorder,
        string StatusInfo,
        string StatusSuccess,
        string StatusWarning,
        string StatusDanger,
        string StatusNeutral,
        string StatusCredits,
        string ActivityStateInfoSurface,
        string ActivityStateInfoBorder,
        string ActivityStateSuccessSurface,
        string ActivityStateSuccessBorder,
        string ActivityStateWarningSurface,
        string ActivityStateWarningBorder,
        string ActivityStateDangerSurface,
        string ActivityStateDangerBorder,
        string UsageTrack,
        string UsageUnavailable,
        string UsageWash,
        string UsageCreditsTrack,
        string UsageCutout,
        string IconCategoryWorkspace,
        string IconCategoryCode,
        string IconCategoryExecution,
        string IconCategoryAi,
        string IconCategoryGit,
        string IconCategoryDanger,
        string BrandCodex,
        string BrandClaude,
        string BrandGemini,
        string BrandAcp);

    private static readonly Dictionary<AppearancePalette, PaletteDefinition> _palettes = new()
    {
        [AppearancePalette.Slate] = new(
                "DevAgents.Slate",
                "#2563D5",
                "#3B82F6",
                Light: new(
                    SurfacePanel: "#FFFFFF",
                    SurfaceCanvas: "#F4F6FA",
                    SurfaceRaised: "#F8FAFD",
                    SurfaceInset: "#F0F4FA",
                    SurfaceBadge: "#EDF3F9",
                    SurfaceHover: "#E4E8EF",
                    SurfaceFooter: "#E9EFF8",
                    SurfaceSelected: "#EAF0FD",
                    InputSurface: "#FFFFFF",
                    InputSurfaceHover: "#FAFBFD",
                    InputSurfaceDisabled: "#F0F4FA",
                    InputBorder: "#D5DFEC",
                    InputBorderHover: "#9FB4CF",
                    InputBorderFocus: "#2563D5",
                    PopupSurface: "#FFFFFF",
                    PopupBorder: "#DAE2EE",
                    BorderSelection: "#DCE8FC",
                    BorderOutline: "#DAE2EE",
                    BorderDivider: "#E6EBF3",
                    GraphEdge: "#94A3B8",
                    TextMuted: "#65758B",
                    TextSecondary: "#53677F",
                    TextPrimary: "#334762",
                    TextHeading: "#26364D",
                    TextDanger: "#AD4141",
                    ActionPrimary: "#2563D5",
                    ActionPrimaryHover: "#1D4ED8",
                    ActionDanger: "#B63838",
                    ActionDangerHover: "#991B1B",
                    ActionForeground: "#FFFFFF",
                    PrimarySplitDivider: "#45FFFFFF",
                    Link: "#3769B9",
                    AccentText: "#2458B8",
                    TextSelection: "#BBD6FE",
                    TextSelectionForeground: "#111827",
                    AnnotationHighlight: "#58FFDD4F",
                    AnnotationQuoteBorder: "#D9A326",
                    StatusInfo: "#2563D5",
                    StatusSuccess: "#15803D",
                    StatusWarning: "#A16207",
                    StatusDanger: "#B63838",
                    StatusNeutral: "#65758B",
                    StatusCredits: "#7C3AED",
                    ActivityStateInfoSurface: "#142563D5",
                    ActivityStateInfoBorder: "#402563D5",
                    ActivityStateSuccessSurface: "#1415803D",
                    ActivityStateSuccessBorder: "#4015803D",
                    ActivityStateWarningSurface: "#18A16207",
                    ActivityStateWarningBorder: "#48A16207",
                    ActivityStateDangerSurface: "#14B63838",
                    ActivityStateDangerBorder: "#40B63838",
                    UsageTrack: "#4865758B",
                    UsageUnavailable: "#9665758B",
                    UsageWash: "#12DC2626",
                    UsageCreditsTrack: "#407C3AED",
                    UsageCutout: "#F8FAFC",
                    IconCategoryWorkspace: "#C66A1D",
                    IconCategoryCode: "#3465B8",
                    IconCategoryExecution: "#237A57",
                    IconCategoryAi: "#6D54C4",
                    IconCategoryGit: "#1F7A8C",
                    IconCategoryDanger: "#B84747",
                    BrandCodex: "#1D7F68",
                    BrandClaude: "#C4633E",
                    BrandGemini: "#3B6ED8",
                    BrandAcp: "#6D54C4"),
                Dark: new(
                    SurfacePanel: "#222936",
                    SurfaceCanvas: "#191F29",
                    SurfaceRaised: "#212A38",
                    SurfaceInset: "#293444",
                    SurfaceBadge: "#29384D",
                    SurfaceHover: "#29384D",
                    SurfaceFooter: "#263141",
                    SurfaceSelected: "#293E5A",
                    InputSurface: "#1D2430",
                    InputSurfaceHover: "#212938",
                    InputSurfaceDisabled: "#191F29",
                    InputBorder: "#3D4B5E",
                    InputBorderHover: "#5A6E88",
                    InputBorderFocus: "#60A5FA",
                    PopupSurface: "#222936",
                    PopupBorder: "#3D4B5E",
                    BorderSelection: "#324D75",
                    BorderOutline: "#3D4B5E",
                    BorderDivider: "#344153",
                    GraphEdge: "#64748B",
                    TextMuted: "#AEBBD0",
                    TextSecondary: "#B4C3D8",
                    TextPrimary: "#D0DBEE",
                    TextHeading: "#E3EBFA",
                    TextDanger: "#FF9898",
                    ActionPrimary: "#2563D5",
                    ActionPrimaryHover: "#3B74E3",
                    ActionDanger: "#B63838",
                    ActionDangerHover: "#CC4646",
                    ActionForeground: "#FFFFFF",
                    PrimarySplitDivider: "#45FFFFFF",
                    Link: "#8AB8FF",
                    AccentText: "#94BFFF",
                    TextSelection: "#2E5AA8",
                    TextSelectionForeground: "#FFFFFF",
                    AnnotationHighlight: "#4DD9A326",
                    AnnotationQuoteBorder: "#E4C24D",
                    StatusInfo: "#60A5FA",
                    StatusSuccess: "#4ADE80",
                    StatusWarning: "#FACC15",
                    StatusDanger: "#F87171",
                    StatusNeutral: "#94A3B8",
                    StatusCredits: "#A78BFA",
                    ActivityStateInfoSurface: "#2460A5FA",
                    ActivityStateInfoBorder: "#5560A5FA",
                    ActivityStateSuccessSurface: "#224ADE80",
                    ActivityStateSuccessBorder: "#504ADE80",
                    ActivityStateWarningSurface: "#24FACC15",
                    ActivityStateWarningBorder: "#55FACC15",
                    ActivityStateDangerSurface: "#24F87171",
                    ActivityStateDangerBorder: "#55F87171",
                    UsageTrack: "#58AEBBD0",
                    UsageUnavailable: "#91AEBBD0",
                    UsageWash: "#14F87171",
                    UsageCreditsTrack: "#48A78BFA",
                    UsageCutout: "#161B22",
                    IconCategoryWorkspace: "#E59B56",
                    IconCategoryCode: "#6EA5F5",
                    IconCategoryExecution: "#5BC795",
                    IconCategoryAi: "#A994F5",
                    IconCategoryGit: "#52BFD1",
                    IconCategoryDanger: "#E87C7C",
                    BrandCodex: "#58C8AE",
                    BrandClaude: "#E89674",
                    BrandGemini: "#7BA8FA",
                    BrandAcp: "#A994F5")),

        [AppearancePalette.Neutral] = new(
                "DevAgents.Neutral",
                "#4772B3",
                "#E68A3E",
                Light: new(
                    SurfacePanel: "#FFFFFF",
                    SurfaceCanvas: "#F2F2F2",
                    SurfaceRaised: "#F7F7F7",
                    SurfaceInset: "#EBEBEB",
                    SurfaceBadge: "#E6E6E6",
                    SurfaceHover: "#E0E0E0",
                    SurfaceFooter: "#E6E6E6",
                    SurfaceSelected: "#E3EBF6",
                    InputSurface: "#FFFFFF",
                    InputSurfaceHover: "#FAFAFA",
                    InputSurfaceDisabled: "#EBEBEB",
                    InputBorder: "#D0D0D0",
                    InputBorderHover: "#A8A8A8",
                    InputBorderFocus: "#4772B3",
                    PopupSurface: "#FFFFFF",
                    PopupBorder: "#D4D4D4",
                    BorderSelection: "#C5D7F2",
                    BorderOutline: "#D6D6D6",
                    BorderDivider: "#E3E3E3",
                    GraphEdge: "#8C8C8C",
                    TextMuted: "#686868",
                    TextSecondary: "#525252",
                    TextPrimary: "#2B2B2B",
                    TextHeading: "#1A1A1A",
                    TextDanger: "#B33E3E",
                    ActionPrimary: "#4772B3",
                    ActionPrimaryHover: "#395D94",
                    ActionDanger: "#B33E3E",
                    ActionDangerHover: "#942E2E",
                    ActionForeground: "#FFFFFF",
                    PrimarySplitDivider: "#45FFFFFF",
                    Link: "#3B66A8",
                    AccentText: "#355C99",
                    TextSelection: "#C4D9F7",
                    TextSelectionForeground: "#1A1A1A",
                    AnnotationHighlight: "#58F2CA46",
                    AnnotationQuoteBorder: "#C88A24",
                    StatusInfo: "#3B6FB6",
                    StatusSuccess: "#2B7A4B",
                    StatusWarning: "#A46418",
                    StatusDanger: "#B33E3E",
                    StatusNeutral: "#686868",
                    StatusCredits: "#7A52B8",
                    ActivityStateInfoSurface: "#143B6FB6",
                    ActivityStateInfoBorder: "#403B6FB6",
                    ActivityStateSuccessSurface: "#142B7A4B",
                    ActivityStateSuccessBorder: "#402B7A4B",
                    ActivityStateWarningSurface: "#18A46418",
                    ActivityStateWarningBorder: "#48A46418",
                    ActivityStateDangerSurface: "#14B33E3E",
                    ActivityStateDangerBorder: "#40B33E3E",
                    UsageTrack: "#48686868",
                    UsageUnavailable: "#96686868",
                    UsageWash: "#12B33E3E",
                    UsageCreditsTrack: "#407A52B8",
                    UsageCutout: "#F7F7F7",
                    IconCategoryWorkspace: "#C96E24",
                    IconCategoryCode: "#3B6FB6",
                    IconCategoryExecution: "#2D8054",
                    IconCategoryAi: "#7654B8",
                    IconCategoryGit: "#267A8C",
                    IconCategoryDanger: "#B84747",
                    BrandCodex: "#267D67",
                    BrandClaude: "#C2613C",
                    BrandGemini: "#3B6FB6",
                    BrandAcp: "#7654B8"),
                Dark: new(
                    SurfacePanel: "#2D2D2D",
                    SurfaceCanvas: "#232323",
                    SurfaceRaised: "#333333",
                    SurfaceInset: "#383838",
                    SurfaceBadge: "#3D3D3D",
                    SurfaceHover: "#404040",
                    SurfaceFooter: "#292929",
                    SurfaceSelected: "#34465F",
                    InputSurface: "#262626",
                    InputSurfaceHover: "#2E2E2E",
                    InputSurfaceDisabled: "#232323",
                    InputBorder: "#474747",
                    InputBorderHover: "#616161",
                    InputBorderFocus: "#6D9BE0",
                    PopupSurface: "#2D2D2D",
                    PopupBorder: "#4A4A4A",
                    BorderSelection: "#4772B3",
                    BorderOutline: "#444444",
                    BorderDivider: "#3B3B3B",
                    GraphEdge: "#7A7A7A",
                    TextMuted: "#9E9E9E",
                    TextSecondary: "#BDBDBD",
                    TextPrimary: "#E0E0E0",
                    TextHeading: "#F2F2F2",
                    TextDanger: "#F08C8C",
                    ActionPrimary: "#4772B3",
                    ActionPrimaryHover: "#5683C7",
                    ActionDanger: "#B84747",
                    ActionDangerHover: "#CC5656",
                    ActionForeground: "#FFFFFF",
                    PrimarySplitDivider: "#45FFFFFF",
                    Link: "#7CA8EB",
                    AccentText: "#8BB5F5",
                    TextSelection: "#385A8F",
                    TextSelectionForeground: "#FFFFFF",
                    AnnotationHighlight: "#4DD99B26",
                    AnnotationQuoteBorder: "#E5AF4A",
                    StatusInfo: "#6D9BE0",
                    StatusSuccess: "#5EC486",
                    StatusWarning: "#E8BA4A",
                    StatusDanger: "#E87676",
                    StatusNeutral: "#9E9E9E",
                    StatusCredits: "#A68CE8",
                    ActivityStateInfoSurface: "#246D9BE0",
                    ActivityStateInfoBorder: "#556D9BE0",
                    ActivityStateSuccessSurface: "#225EC486",
                    ActivityStateSuccessBorder: "#505EC486",
                    ActivityStateWarningSurface: "#24E8BA4A",
                    ActivityStateWarningBorder: "#55E8BA4A",
                    ActivityStateDangerSurface: "#24E87676",
                    ActivityStateDangerBorder: "#55E87676",
                    UsageTrack: "#589E9E9E",
                    UsageUnavailable: "#919E9E9E",
                    UsageWash: "#14E87676",
                    UsageCreditsTrack: "#48A68CE8",
                    UsageCutout: "#232323",
                    IconCategoryWorkspace: "#E69B56",
                    IconCategoryCode: "#6D9BE0",
                    IconCategoryExecution: "#5EC486",
                    IconCategoryAi: "#A68CE8",
                    IconCategoryGit: "#54B9CC",
                    IconCategoryDanger: "#E87676",
                    BrandCodex: "#59C2A8",
                    BrandClaude: "#E39171",
                    BrandGemini: "#76A4EB",
                    BrandAcp: "#A68CE8")),

        [AppearancePalette.Catppuccin] = new(
                "DevAgents.Catppuccin",
                "#5B73E8",
                "#8839EF",
                Light: new(
                    SurfacePanel: "#EFF1F5",
                    SurfaceCanvas: "#E6E9EF",
                    SurfaceRaised: "#F5F7FA",
                    SurfaceInset: "#DCE0E8",
                    SurfaceBadge: "#D5DAE4",
                    SurfaceHover: "#CCD0DA",
                    SurfaceFooter: "#DCE0E8",
                    SurfaceSelected: "#DCE2F7",
                    InputSurface: "#FFFFFF",
                    InputSurfaceHover: "#F7F8FB",
                    InputSurfaceDisabled: "#DCE0E8",
                    InputBorder: "#BCC0CC",
                    InputBorderHover: "#9CA0B0",
                    InputBorderFocus: "#1E66F5",
                    PopupSurface: "#EFF1F5",
                    PopupBorder: "#BCC0CC",
                    BorderSelection: "#B8C7F5",
                    BorderOutline: "#C5C9D4",
                    BorderDivider: "#D5D9E2",
                    GraphEdge: "#8C8FA1",
                    TextMuted: "#6C6F85",
                    TextSecondary: "#5C5F77",
                    TextPrimary: "#4C4F69",
                    TextHeading: "#2E3147",
                    TextDanger: "#D20F39",
                    ActionPrimary: "#1E66F5",
                    ActionPrimaryHover: "#1754D1",
                    ActionDanger: "#D20F39",
                    ActionDangerHover: "#B00C2E",
                    ActionForeground: "#FFFFFF",
                    PrimarySplitDivider: "#45FFFFFF",
                    Link: "#1E66F5",
                    AccentText: "#1E66F5",
                    TextSelection: "#BAC8F7",
                    TextSelectionForeground: "#2E3147",
                    AnnotationHighlight: "#58DF8E1D",
                    AnnotationQuoteBorder: "#DF8E1D",
                    StatusInfo: "#1E66F5",
                    StatusSuccess: "#40A02B",
                    StatusWarning: "#DF8E1D",
                    StatusDanger: "#D20F39",
                    StatusNeutral: "#6C6F85",
                    StatusCredits: "#8839EF",
                    ActivityStateInfoSurface: "#141E66F5",
                    ActivityStateInfoBorder: "#401E66F5",
                    ActivityStateSuccessSurface: "#1440A02B",
                    ActivityStateSuccessBorder: "#4040A02B",
                    ActivityStateWarningSurface: "#18DF8E1D",
                    ActivityStateWarningBorder: "#48DF8E1D",
                    ActivityStateDangerSurface: "#14D20F39",
                    ActivityStateDangerBorder: "#40D20F39",
                    UsageTrack: "#486C6F85",
                    UsageUnavailable: "#966C6F85",
                    UsageWash: "#12D20F39",
                    UsageCreditsTrack: "#408839EF",
                    UsageCutout: "#EFF1F5",
                    IconCategoryWorkspace: "#DF8E1D",
                    IconCategoryCode: "#1E66F5",
                    IconCategoryExecution: "#40A02B",
                    IconCategoryAi: "#8839EF",
                    IconCategoryGit: "#179299",
                    IconCategoryDanger: "#D20F39",
                    BrandCodex: "#179299",
                    BrandClaude: "#FE640B",
                    BrandGemini: "#1E66F5",
                    BrandAcp: "#8839EF"),
                Dark: new(
                    SurfacePanel: "#1E1E2E",
                    SurfaceCanvas: "#181825",
                    SurfaceRaised: "#242436",
                    SurfaceInset: "#2A2B3D",
                    SurfaceBadge: "#313244",
                    SurfaceHover: "#313244",
                    SurfaceFooter: "#1E1E2E",
                    SurfaceSelected: "#2E3554",
                    InputSurface: "#181825",
                    InputSurfaceHover: "#222336",
                    InputSurfaceDisabled: "#14141F",
                    InputBorder: "#45475A",
                    InputBorderHover: "#585B70",
                    InputBorderFocus: "#89B4FA",
                    PopupSurface: "#1E1E2E",
                    PopupBorder: "#45475A",
                    BorderSelection: "#495B96",
                    BorderOutline: "#3B3D52",
                    BorderDivider: "#313244",
                    GraphEdge: "#6C7086",
                    TextMuted: "#9399B2",
                    TextSecondary: "#BAC2DE",
                    TextPrimary: "#CDD6F4",
                    TextHeading: "#EAEFFA",
                    TextDanger: "#F38BA8",
                    ActionPrimary: "#5B73E8",
                    ActionPrimaryHover: "#7287F0",
                    ActionDanger: "#D24A6B",
                    ActionDangerHover: "#E35D7D",
                    ActionForeground: "#FFFFFF",
                    PrimarySplitDivider: "#45FFFFFF",
                    Link: "#89B4FA",
                    AccentText: "#9EC2FC",
                    TextSelection: "#3A4B82",
                    TextSelectionForeground: "#FFFFFF",
                    AnnotationHighlight: "#4DF9E2AF",
                    AnnotationQuoteBorder: "#F9E2AF",
                    StatusInfo: "#89B4FA",
                    StatusSuccess: "#A6E3A1",
                    StatusWarning: "#F9E2AF",
                    StatusDanger: "#F38BA8",
                    StatusNeutral: "#9399B2",
                    StatusCredits: "#CBA6F7",
                    ActivityStateInfoSurface: "#2489B4FA",
                    ActivityStateInfoBorder: "#5589B4FA",
                    ActivityStateSuccessSurface: "#22A6E3A1",
                    ActivityStateSuccessBorder: "#50A6E3A1",
                    ActivityStateWarningSurface: "#24F9E2AF",
                    ActivityStateWarningBorder: "#55F9E2AF",
                    ActivityStateDangerSurface: "#24F38BA8",
                    ActivityStateDangerBorder: "#55F38BA8",
                    UsageTrack: "#589399B2",
                    UsageUnavailable: "#919399B2",
                    UsageWash: "#14F38BA8",
                    UsageCreditsTrack: "#48CBA6F7",
                    UsageCutout: "#181825",
                    IconCategoryWorkspace: "#FAB387",
                    IconCategoryCode: "#89B4FA",
                    IconCategoryExecution: "#A6E3A1",
                    IconCategoryAi: "#CBA6F7",
                    IconCategoryGit: "#94E2D5",
                    IconCategoryDanger: "#F38BA8",
                    BrandCodex: "#94E2D5",
                    BrandClaude: "#FAB387",
                    BrandGemini: "#89B4FA",
                    BrandAcp: "#CBA6F7")),

        [AppearancePalette.Nord] = new(
                "DevAgents.Nord",
                "#5E81AC",
                "#88C0D0",
                Light: new(
                    SurfacePanel: "#F7F9FC",
                    SurfaceCanvas: "#ECEFF4",
                    SurfaceRaised: "#F2F4F8",
                    SurfaceInset: "#E5E9F0",
                    SurfaceBadge: "#DFE4ED",
                    SurfaceHover: "#D8DEE9",
                    SurfaceFooter: "#E5E9F0",
                    SurfaceSelected: "#DCE6F2",
                    InputSurface: "#FFFFFF",
                    InputSurfaceHover: "#F7F9FC",
                    InputSurfaceDisabled: "#E5E9F0",
                    InputBorder: "#C8D0DF",
                    InputBorderHover: "#9AA7BD",
                    InputBorderFocus: "#5E81AC",
                    PopupSurface: "#F7F9FC",
                    PopupBorder: "#C8D0DF",
                    BorderSelection: "#B4C8E0",
                    BorderOutline: "#D2D9E5",
                    BorderDivider: "#DEE4EE",
                    GraphEdge: "#7B88A1",
                    TextMuted: "#5E6B82",
                    TextSecondary: "#4C566A",
                    TextPrimary: "#3B4252",
                    TextHeading: "#2E3440",
                    TextDanger: "#BF616A",
                    ActionPrimary: "#5E81AC",
                    ActionPrimaryHover: "#4C6E96",
                    ActionDanger: "#BF616A",
                    ActionDangerHover: "#A54E57",
                    ActionForeground: "#FFFFFF",
                    PrimarySplitDivider: "#45FFFFFF",
                    Link: "#4D729E",
                    AccentText: "#456894",
                    TextSelection: "#C2D4EA",
                    TextSelectionForeground: "#2E3440",
                    AnnotationHighlight: "#58EBCB8B",
                    AnnotationQuoteBorder: "#D08770",
                    StatusInfo: "#5E81AC",
                    StatusSuccess: "#5A8F5A",
                    StatusWarning: "#B87A3D",
                    StatusDanger: "#BF616A",
                    StatusNeutral: "#5E6B82",
                    StatusCredits: "#9A6F94",
                    ActivityStateInfoSurface: "#145E81AC",
                    ActivityStateInfoBorder: "#405E81AC",
                    ActivityStateSuccessSurface: "#145A8F5A",
                    ActivityStateSuccessBorder: "#405A8F5A",
                    ActivityStateWarningSurface: "#18B87A3D",
                    ActivityStateWarningBorder: "#48B87A3D",
                    ActivityStateDangerSurface: "#14BF616A",
                    ActivityStateDangerBorder: "#40BF616A",
                    UsageTrack: "#485E6B82",
                    UsageUnavailable: "#965E6B82",
                    UsageWash: "#12BF616A",
                    UsageCreditsTrack: "#409A6F94",
                    UsageCutout: "#F7F9FC",
                    IconCategoryWorkspace: "#C97A58",
                    IconCategoryCode: "#5E81AC",
                    IconCategoryExecution: "#5A8F5A",
                    IconCategoryAi: "#9A6F94",
                    IconCategoryGit: "#4C8FA0",
                    IconCategoryDanger: "#BF616A",
                    BrandCodex: "#4C8FA0",
                    BrandClaude: "#C97A58",
                    BrandGemini: "#5E81AC",
                    BrandAcp: "#9A6F94"),
                Dark: new(
                    SurfacePanel: "#2E3440",
                    SurfaceCanvas: "#242933",
                    SurfaceRaised: "#353C4A",
                    SurfaceInset: "#3B4252",
                    SurfaceBadge: "#434C5E",
                    SurfaceHover: "#434C5E",
                    SurfaceFooter: "#2A303B",
                    SurfaceSelected: "#39485E",
                    InputSurface: "#272C36",
                    InputSurfaceHover: "#2E3440",
                    InputSurfaceDisabled: "#242933",
                    InputBorder: "#4C566A",
                    InputBorderHover: "#616E88",
                    InputBorderFocus: "#88C0D0",
                    PopupSurface: "#2E3440",
                    PopupBorder: "#4C566A",
                    BorderSelection: "#5E81AC",
                    BorderOutline: "#434C5E",
                    BorderDivider: "#3B4252",
                    GraphEdge: "#6E7A94",
                    TextMuted: "#9BA7BD",
                    TextSecondary: "#B8C2D4",
                    TextPrimary: "#D8DEE9",
                    TextHeading: "#ECEFF4",
                    TextDanger: "#E0828B",
                    ActionPrimary: "#5E81AC",
                    ActionPrimaryHover: "#7094BF",
                    ActionDanger: "#BF616A",
                    ActionDangerHover: "#D1737C",
                    ActionForeground: "#FFFFFF",
                    PrimarySplitDivider: "#45FFFFFF",
                    Link: "#88C0D0",
                    AccentText: "#97CCDB",
                    TextSelection: "#466287",
                    TextSelectionForeground: "#FFFFFF",
                    AnnotationHighlight: "#4DEBCB8B",
                    AnnotationQuoteBorder: "#EBCB8B",
                    StatusInfo: "#81A1C1",
                    StatusSuccess: "#A3BE8C",
                    StatusWarning: "#EBCB8B",
                    StatusDanger: "#D97780",
                    StatusNeutral: "#9BA7BD",
                    StatusCredits: "#B48EAD",
                    ActivityStateInfoSurface: "#2481A1C1",
                    ActivityStateInfoBorder: "#5581A1C1",
                    ActivityStateSuccessSurface: "#22A3BE8C",
                    ActivityStateSuccessBorder: "#50A3BE8C",
                    ActivityStateWarningSurface: "#24EBCB8B",
                    ActivityStateWarningBorder: "#55EBCB8B",
                    ActivityStateDangerSurface: "#24D97780",
                    ActivityStateDangerBorder: "#55D97780",
                    UsageTrack: "#589BA7BD",
                    UsageUnavailable: "#919BA7BD",
                    UsageWash: "#14D97780",
                    UsageCreditsTrack: "#48B48EAD",
                    UsageCutout: "#242933",
                    IconCategoryWorkspace: "#D08770",
                    IconCategoryCode: "#81A1C1",
                    IconCategoryExecution: "#A3BE8C",
                    IconCategoryAi: "#B48EAD",
                    IconCategoryGit: "#88C0D0",
                    IconCategoryDanger: "#D97780",
                    BrandCodex: "#8FBCBB",
                    BrandClaude: "#D08770",
                    BrandGemini: "#81A1C1",
                    BrandAcp: "#B48EAD")),

        [AppearancePalette.WarmPaper] = new(
                "DevAgents.WarmPaper",
                "#B5651D",
                "#458588",
                Light: new(
                    SurfacePanel: "#FBF6EC",
                    SurfaceCanvas: "#F3EBDC",
                    SurfaceRaised: "#F7F1E5",
                    SurfaceInset: "#ECE2CF",
                    SurfaceBadge: "#E6DBC4",
                    SurfaceHover: "#E2D6BE",
                    SurfaceFooter: "#EAE0CC",
                    SurfaceSelected: "#EFE0C5",
                    InputSurface: "#FFFDF8",
                    InputSurfaceHover: "#FBF6EC",
                    InputSurfaceDisabled: "#ECE2CF",
                    InputBorder: "#D5C6AE",
                    InputBorderHover: "#B5A388",
                    InputBorderFocus: "#B5651D",
                    PopupSurface: "#FBF6EC",
                    PopupBorder: "#D5C6AE",
                    BorderSelection: "#DFC191",
                    BorderOutline: "#DBCEB6",
                    BorderDivider: "#E5DAC4",
                    GraphEdge: "#928374",
                    TextMuted: "#7C6F64",
                    TextSecondary: "#665C54",
                    TextPrimary: "#3C3836",
                    TextHeading: "#282828",
                    TextDanger: "#9D0006",
                    ActionPrimary: "#B5651D",
                    ActionPrimaryHover: "#9B5214",
                    ActionDanger: "#B8332A",
                    ActionDangerHover: "#99241C",
                    ActionForeground: "#FFFFFF",
                    PrimarySplitDivider: "#45FFFFFF",
                    Link: "#076678",
                    AccentText: "#9D5414",
                    TextSelection: "#EAD3AA",
                    TextSelectionForeground: "#282828",
                    AnnotationHighlight: "#58FABD2F",
                    AnnotationQuoteBorder: "#B57614",
                    StatusInfo: "#076678",
                    StatusSuccess: "#79740E",
                    StatusWarning: "#B57614",
                    StatusDanger: "#9D0006",
                    StatusNeutral: "#7C6F64",
                    StatusCredits: "#8F3F71",
                    ActivityStateInfoSurface: "#14076678",
                    ActivityStateInfoBorder: "#40076678",
                    ActivityStateSuccessSurface: "#1479740E",
                    ActivityStateSuccessBorder: "#4079740E",
                    ActivityStateWarningSurface: "#18B57614",
                    ActivityStateWarningBorder: "#48B57614",
                    ActivityStateDangerSurface: "#149D0006",
                    ActivityStateDangerBorder: "#409D0006",
                    UsageTrack: "#487C6F64",
                    UsageUnavailable: "#967C6F64",
                    UsageWash: "#129D0006",
                    UsageCreditsTrack: "#408F3F71",
                    UsageCutout: "#FBF6EC",
                    IconCategoryWorkspace: "#B5651D",
                    IconCategoryCode: "#3B6B8C",
                    IconCategoryExecution: "#5E7B2B",
                    IconCategoryAi: "#8F3F71",
                    IconCategoryGit: "#427B58",
                    IconCategoryDanger: "#B8332A",
                    BrandCodex: "#427B58",
                    BrandClaude: "#AF3A03",
                    BrandGemini: "#3B6B8C",
                    BrandAcp: "#8F3F71"),
                Dark: new(
                    SurfacePanel: "#282523",
                    SurfaceCanvas: "#1E1C1B",
                    SurfaceRaised: "#302C29",
                    SurfaceInset: "#37322E",
                    SurfaceBadge: "#3E3834",
                    SurfaceHover: "#423C37",
                    SurfaceFooter: "#24211F",
                    SurfaceSelected: "#473B2E",
                    InputSurface: "#22201E",
                    InputSurfaceHover: "#2A2724",
                    InputSurfaceDisabled: "#1E1C1B",
                    InputBorder: "#504945",
                    InputBorderHover: "#665C54",
                    InputBorderFocus: "#FE8019",
                    PopupSurface: "#282523",
                    PopupBorder: "#504945",
                    BorderSelection: "#8C6338",
                    BorderOutline: "#46403B",
                    BorderDivider: "#3A3531",
                    GraphEdge: "#928374",
                    TextMuted: "#A89984",
                    TextSecondary: "#BDAE93",
                    TextPrimary: "#EBDBB2",
                    TextHeading: "#FBF1C7",
                    TextDanger: "#FB4934",
                    ActionPrimary: "#C26D24",
                    ActionPrimaryHover: "#D97F32",
                    ActionDanger: "#CC241D",
                    ActionDangerHover: "#E03B34",
                    ActionForeground: "#FFFFFF",
                    PrimarySplitDivider: "#45FFFFFF",
                    Link: "#83A598",
                    AccentText: "#FABD2F",
                    TextSelection: "#694B2D",
                    TextSelectionForeground: "#FBF1C7",
                    AnnotationHighlight: "#4DFABD2F",
                    AnnotationQuoteBorder: "#FABD2F",
                    StatusInfo: "#83A598",
                    StatusSuccess: "#B8BB26",
                    StatusWarning: "#FABD2F",
                    StatusDanger: "#FB4934",
                    StatusNeutral: "#A89984",
                    StatusCredits: "#D3869B",
                    ActivityStateInfoSurface: "#2483A598",
                    ActivityStateInfoBorder: "#5583A598",
                    ActivityStateSuccessSurface: "#22B8BB26",
                    ActivityStateSuccessBorder: "#50B8BB26",
                    ActivityStateWarningSurface: "#24FABD2F",
                    ActivityStateWarningBorder: "#55FABD2F",
                    ActivityStateDangerSurface: "#24FB4934",
                    ActivityStateDangerBorder: "#55FB4934",
                    UsageTrack: "#58A89984",
                    UsageUnavailable: "#91A89984",
                    UsageWash: "#14FB4934",
                    UsageCreditsTrack: "#48D3869B",
                    UsageCutout: "#1E1C1B",
                    IconCategoryWorkspace: "#FE8019",
                    IconCategoryCode: "#83A598",
                    IconCategoryExecution: "#B8BB26",
                    IconCategoryAi: "#D3869B",
                    IconCategoryGit: "#8EC07C",
                    IconCategoryDanger: "#FB4934",
                    BrandCodex: "#8EC07C",
                    BrandClaude: "#FE8019",
                    BrandGemini: "#83A598",
                    BrandAcp: "#D3869B")),

        [AppearancePalette.TokyoNight] = new(
                "DevAgents.TokyoNight",
                "#4E71D6",
                "#9D7CD8",
                Light: new(
                    SurfacePanel: "#F5F6FA",
                    SurfaceCanvas: "#E9ECF5",
                    SurfaceRaised: "#FAFBFD",
                    SurfaceInset: "#DFE3F0",
                    SurfaceBadge: "#D8DDEC",
                    SurfaceHover: "#CED4E6",
                    SurfaceFooter: "#E1E5F2",
                    SurfaceSelected: "#DDE4FA",
                    InputSurface: "#FFFFFF",
                    InputSurfaceHover: "#F8F9FC",
                    InputSurfaceDisabled: "#DFE3F0",
                    InputBorder: "#C5CCE0",
                    InputBorderHover: "#9AA5C4",
                    InputBorderFocus: "#34548A",
                    PopupSurface: "#F5F6FA",
                    PopupBorder: "#C5CCE0",
                    BorderSelection: "#B2C2F0",
                    BorderOutline: "#CCD2E3",
                    BorderDivider: "#DCE0EE",
                    GraphEdge: "#7A84A3",
                    TextMuted: "#616B8A",
                    TextSecondary: "#4D5675",
                    TextPrimary: "#374066",
                    TextHeading: "#202642",
                    TextDanger: "#8C4351",
                    ActionPrimary: "#3B5FC4",
                    ActionPrimaryHover: "#2E4DA8",
                    ActionDanger: "#A83B4E",
                    ActionDangerHover: "#8A2B3C",
                    ActionForeground: "#FFFFFF",
                    PrimarySplitDivider: "#45FFFFFF",
                    Link: "#34548A",
                    AccentText: "#2F50B0",
                    TextSelection: "#BAC8F2",
                    TextSelectionForeground: "#202642",
                    AnnotationHighlight: "#58F7C86E",
                    AnnotationQuoteBorder: "#8F5E15",
                    StatusInfo: "#34548A",
                    StatusSuccess: "#485E30",
                    StatusWarning: "#8F5E15",
                    StatusDanger: "#A83B4E",
                    StatusNeutral: "#616B8A",
                    StatusCredits: "#5A4A78",
                    ActivityStateInfoSurface: "#1434548A",
                    ActivityStateInfoBorder: "#4034548A",
                    ActivityStateSuccessSurface: "#14485E30",
                    ActivityStateSuccessBorder: "#40485E30",
                    ActivityStateWarningSurface: "#188F5E15",
                    ActivityStateWarningBorder: "#488F5E15",
                    ActivityStateDangerSurface: "#14A83B4E",
                    ActivityStateDangerBorder: "#40A83B4E",
                    UsageTrack: "#48616B8A",
                    UsageUnavailable: "#96616B8A",
                    UsageWash: "#12A83B4E",
                    UsageCreditsTrack: "#405A4A78",
                    UsageCutout: "#F5F6FA",
                    IconCategoryWorkspace: "#965027",
                    IconCategoryCode: "#34548A",
                    IconCategoryExecution: "#387068",
                    IconCategoryAi: "#6E529E",
                    IconCategoryGit: "#166775",
                    IconCategoryDanger: "#A83B4E",
                    BrandCodex: "#387068",
                    BrandClaude: "#965027",
                    BrandGemini: "#34548A",
                    BrandAcp: "#6E529E"),
                Dark: new(
                    SurfacePanel: "#24283B",
                    SurfaceCanvas: "#1A1B26",
                    SurfaceRaised: "#292E42",
                    SurfaceInset: "#2F3549",
                    SurfaceBadge: "#343B54",
                    SurfaceHover: "#363D57",
                    SurfaceFooter: "#1F2335",
                    SurfaceSelected: "#2E3C64",
                    InputSurface: "#1D202F",
                    InputSurfaceHover: "#24283B",
                    InputSurfaceDisabled: "#1A1B26",
                    InputBorder: "#3B4261",
                    InputBorderHover: "#545C7E",
                    InputBorderFocus: "#7AA2F7",
                    PopupSurface: "#24283B",
                    PopupBorder: "#3B4261",
                    BorderSelection: "#4E71D6",
                    BorderOutline: "#3B4261",
                    BorderDivider: "#2F354D",
                    GraphEdge: "#565F89",
                    TextMuted: "#828BB8",
                    TextSecondary: "#A9B1D6",
                    TextPrimary: "#C0CAF5",
                    TextHeading: "#DCE3FA",
                    TextDanger: "#F7768E",
                    ActionPrimary: "#4E71D6",
                    ActionPrimaryHover: "#6385E8",
                    ActionDanger: "#C74C63",
                    ActionDangerHover: "#DC6077",
                    ActionForeground: "#FFFFFF",
                    PrimarySplitDivider: "#45FFFFFF",
                    Link: "#7AA2F7",
                    AccentText: "#89B0FF",
                    TextSelection: "#364A82",
                    TextSelectionForeground: "#FFFFFF",
                    AnnotationHighlight: "#4DE0AF68",
                    AnnotationQuoteBorder: "#E0AF68",
                    StatusInfo: "#7AA2F7",
                    StatusSuccess: "#9ECE6A",
                    StatusWarning: "#E0AF68",
                    StatusDanger: "#F7768E",
                    StatusNeutral: "#828BB8",
                    StatusCredits: "#BB9AF7",
                    ActivityStateInfoSurface: "#247AA2F7",
                    ActivityStateInfoBorder: "#557AA2F7",
                    ActivityStateSuccessSurface: "#229ECE6A",
                    ActivityStateSuccessBorder: "#509ECE6A",
                    ActivityStateWarningSurface: "#24E0AF68",
                    ActivityStateWarningBorder: "#55E0AF68",
                    ActivityStateDangerSurface: "#24F7768E",
                    ActivityStateDangerBorder: "#55F7768E",
                    UsageTrack: "#58828BB8",
                    UsageUnavailable: "#91828BB8",
                    UsageWash: "#14F7768E",
                    UsageCreditsTrack: "#48BB9AF7",
                    UsageCutout: "#1A1B26",
                    IconCategoryWorkspace: "#FF9E64",
                    IconCategoryCode: "#7AA2F7",
                    IconCategoryExecution: "#9ECE6A",
                    IconCategoryAi: "#BB9AF7",
                    IconCategoryGit: "#7DCFFF",
                    IconCategoryDanger: "#F7768E",
                    BrandCodex: "#73DACA",
                    BrandClaude: "#FF9E64",
                    BrandGemini: "#7AA2F7",
                    BrandAcp: "#BB9AF7")),
    };

    private static readonly HashSet<string> _knownBrushKeys = new(StringComparer.Ordinal)
    {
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
        CustomThemePalette? customTheme = null,
        bool updateSukiTheme = true)
    {
        ArgumentNullException.ThrowIfNull(application);
        var effectiveBase = palette == AppearancePalette.Custom
            ? NormalizeBasePalette(customTheme?.BasePalette)
            : palette;
        var definition = Resolve(effectiveBase);
        var lightOverrides = palette == AppearancePalette.Custom ? customTheme?.Light : null;
        var darkOverrides = palette == AppearancePalette.Custom ? customTheme?.Dark : null;
        var lightTokens = ResolveVariantTokens(definition.Light, lightOverrides);
        var darkTokens = ResolveVariantTokens(definition.Dark, darkOverrides);

        var host = GetOrCreateHost(application, lightTokens, darkTokens);
        UpdateBrushDictionary(host.LightBrushes, lightTokens);
        UpdateBrushDictionary(host.DarkBrushes, darkTokens);

        if (updateSukiTheme && application.Styles.OfType<SukiTheme>().FirstOrDefault() is { } sukiTheme)
        {
            string targetName;
            Color targetPrimary;
            Color targetAccent;
            if (palette == AppearancePalette.Custom)
            {
                var isDark = application.ActualThemeVariant == ThemeVariant.Dark;
                var activeTokens = isDark ? darkTokens : lightTokens;
                targetName = "DevAgents.Custom";
                targetPrimary = Color.Parse(activeTokens["ActionPrimaryBrush"]);
                targetAccent = Color.Parse(activeTokens["IconCategoryAiBrush"]);
            }
            else
            {
                targetName = definition.SukiName;
                targetPrimary = Color.Parse(definition.SukiPrimary);
                targetAccent = Color.Parse(definition.SukiAccent);
            }

            if (!string.Equals(host.LastSukiName, targetName, StringComparison.Ordinal)
                || host.LastSukiPrimary != targetPrimary
                || host.LastSukiAccent != targetAccent)
            {
                if (palette == AppearancePalette.Custom)
                {
                    sukiTheme.ChangeColorTheme(new SukiColorTheme(targetName, targetPrimary, targetAccent));
                }
                else
                {
                    var colorTheme = sukiTheme.ColorThemes.FirstOrDefault(
                        item => string.Equals(item.DisplayName, targetName, StringComparison.Ordinal));
                    if (colorTheme is null)
                    {
                        colorTheme = new(targetName, targetPrimary, targetAccent);
                        sukiTheme.AddColorTheme(colorTheme);
                    }

                    if (!ReferenceEquals(sukiTheme.ActiveColorTheme, colorTheme))
                    {
                        sukiTheme.ChangeColorTheme(colorTheme);
                    }
                }

                host.LastSukiName = targetName;
                host.LastSukiPrimary = targetPrimary;
                host.LastSukiAccent = targetAccent;
            }
        }

        ThemeBrushes.Sync(application);
    }

    public static void ApplySingleToken(Avalonia.Application application, bool isDark, string key, string hex)
    {
        ArgumentNullException.ThrowIfNull(application);
        if (!_hosts.TryGetValue(application, out var host)
            || !CustomThemePalette.IsValidHexColor(hex))
        {
            return;
        }

        var brushes = isDark ? host.DarkBrushes : host.LightBrushes;
        if (!brushes.TryGetValue(key, out var brush))
        {
            return;
        }

        var color = Color.Parse(hex);
        if (brush.Color != color)
        {
            brush.Color = color;
        }

        ThemeBrushes.Sync(application);
    }

    public static ThemePalettePreview GetPreview(
        AppearancePalette palette,
        bool isDark,
        CustomThemePalette? customTheme = null)
    {
        var tokens = ResolveTokens(palette, isDark, customTheme);
        return new(
            new SolidColorBrush(Color.Parse(tokens["SurfaceCanvasBrush"])),
            new SolidColorBrush(Color.Parse(tokens["SurfacePanelBrush"])),
            new SolidColorBrush(Color.Parse(tokens["ActionPrimaryBrush"])),
            new SolidColorBrush(Color.Parse(tokens["IconCategoryWorkspaceBrush"])),
            new SolidColorBrush(Color.Parse(tokens["IconCategoryExecutionBrush"])),
            new SolidColorBrush(Color.Parse(tokens["IconCategoryAiBrush"])),
            new SolidColorBrush(Color.Parse(tokens["IconCategoryGitBrush"])));
    }

    public static Dictionary<string, string> ResolveTokens(
        AppearancePalette palette,
        bool isDark,
        CustomThemePalette? customTheme = null)
    {
        var effectiveBase = palette == AppearancePalette.Custom
            ? NormalizeBasePalette(customTheme?.BasePalette)
            : palette;
        var definition = Resolve(effectiveBase);
        var variant = isDark ? definition.Dark : definition.Light;
        IReadOnlyDictionary<string, string>? overrides = null;
        if (palette == AppearancePalette.Custom)
        {
            overrides = isDark ? customTheme?.Dark : customTheme?.Light;
        }

        return ResolveVariantTokens(variant, overrides);
    }

    public static string ExportCustomThemeJson(AppearancePalette activePalette, CustomThemePalette? customTheme)
    {
        var effectiveBase = activePalette == AppearancePalette.Custom
            ? NormalizeBasePalette(customTheme?.BasePalette)
            : NormalizeBasePalette(activePalette);
        var light = ResolveTokens(AppearancePalette.Custom, isDark: false, new(
            effectiveBase,
            activePalette == AppearancePalette.Custom ? customTheme?.Light : null,
            null));
        var dark = ResolveTokens(AppearancePalette.Custom, isDark: true, new(
            effectiveBase,
            null,
            activePalette == AppearancePalette.Custom ? customTheme?.Dark : null));
        var exported = new CustomThemePalette(effectiveBase, light, dark);
        return JsonSerializer.Serialize(exported, DesktopThemeJsonContext.Default.CustomThemePalette);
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
        var definition = Resolve(basePalette);
        var lightDiff = FilterAndNormalizeOverrides(definition.Light, parsed.Light, out var lightError);
        if (lightError is not null)
        {
            error = lightError;
            return false;
        }

        var darkDiff = FilterAndNormalizeOverrides(definition.Dark, parsed.Dark, out var darkError);
        if (darkError is not null)
        {
            error = darkError;
            return false;
        }

        imported = new(basePalette, lightDiff, darkDiff);
        return true;
    }

    private static AppearancePalette NormalizeBasePalette(AppearancePalette? palette)
    {
        return palette is { } value && value != AppearancePalette.Custom && _palettes.ContainsKey(value)
            ? value
            : AppearancePalette.Slate;
    }

    private static Dictionary<string, string>? FilterAndNormalizeOverrides(
        PaletteVariant baseVariant,
        IReadOnlyDictionary<string, string>? overrides,
        out string? error)
    {
        error = null;
        if (overrides is null || overrides.Count == 0)
        {
            return null;
        }

        var baseTokens = ResolveVariantTokens(baseVariant, null);
        Dictionary<string, string>? diff = null;
        foreach (var pair in overrides)
        {
            if (!_knownBrushKeys.Contains(pair.Key))
            {
                error = $"Unknown theme token '{pair.Key}'.";
                return null;
            }

            var normalized = pair.Value.Trim().ToUpperInvariant();
            if (baseTokens.TryGetValue(pair.Key, out var baseHex)
                && string.Equals(baseHex, normalized, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            diff ??= new(StringComparer.Ordinal);
            diff[pair.Key] = normalized;
        }

        return diff;
    }

    private static PaletteDefinition Resolve(AppearancePalette palette)
    {
        return _palettes.TryGetValue(palette, out var definition)
            ? definition
            : _palettes[AppearancePalette.Slate];
    }

    private static LiveThemeHost GetOrCreateHost(
        Avalonia.Application application,
        Dictionary<string, string> lightTokens,
        Dictionary<string, string> darkTokens)
    {
        if (_hosts.TryGetValue(application, out var existingHost)
            && application.Resources.MergedDictionaries.Contains(existingHost.Root))
        {
            return existingHost;
        }

        var lightBrushes = new Dictionary<string, SolidColorBrush>(lightTokens.Count, StringComparer.Ordinal);
        var darkBrushes = new Dictionary<string, SolidColorBrush>(darkTokens.Count, StringComparer.Ordinal);
        var root = new ResourceDictionary() { [MARKER_KEY] = true, };
        root.ThemeDictionaries[ThemeVariant.Light] = BuildVariantDictionary(lightTokens, lightBrushes);
        root.ThemeDictionaries[ThemeVariant.Dark] = BuildVariantDictionary(darkTokens, darkBrushes);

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

    private static ResourceDictionary BuildVariantDictionary(
        Dictionary<string, string> tokens,
        Dictionary<string, SolidColorBrush> brushMap)
    {
        var dictionary = new ResourceDictionary();
        foreach (var pair in tokens)
        {
            var brush = new SolidColorBrush(Color.Parse(pair.Value));
            dictionary[pair.Key] = brush;
            brushMap[pair.Key] = brush;
        }

        return dictionary;
    }

    private static void UpdateBrushDictionary(
        Dictionary<string, SolidColorBrush> brushMap,
        Dictionary<string, string> tokens)
    {
        foreach (var pair in tokens)
        {
            var color = Color.Parse(pair.Value);
            if (brushMap.TryGetValue(pair.Key, out var brush) && brush.Color != color)
            {
                brush.Color = color;
            }
        }
    }

    private static Dictionary<string, string> ResolveVariantTokens(
        PaletteVariant variant,
        IReadOnlyDictionary<string, string>? overrides)
    {
        var tokens = new Dictionary<string, string>(66, StringComparer.Ordinal)
        {
            ["SurfacePanelBrush"] = variant.SurfacePanel,
            ["SurfaceCanvasBrush"] = variant.SurfaceCanvas,
            ["SurfaceRaisedBrush"] = variant.SurfaceRaised,
            ["SurfaceInsetBrush"] = variant.SurfaceInset,
            ["SurfaceBadgeBrush"] = variant.SurfaceBadge,
            ["SurfaceHoverBrush"] = variant.SurfaceHover,
            ["SurfaceFooterBrush"] = variant.SurfaceFooter,
            ["SurfaceSelectedBrush"] = variant.SurfaceSelected,
            ["InputSurfaceBrush"] = variant.InputSurface,
            ["InputSurfaceHoverBrush"] = variant.InputSurfaceHover,
            ["InputSurfaceDisabledBrush"] = variant.InputSurfaceDisabled,
            ["InputBorderBrush"] = variant.InputBorder,
            ["InputBorderHoverBrush"] = variant.InputBorderHover,
            ["InputBorderFocusBrush"] = variant.InputBorderFocus,
            ["PopupSurfaceBrush"] = variant.PopupSurface,
            ["PopupBorderBrush"] = variant.PopupBorder,
            ["BorderSelectionBrush"] = variant.BorderSelection,
            ["BorderOutlineBrush"] = variant.BorderOutline,
            ["BorderDividerBrush"] = variant.BorderDivider,
            ["GraphEdgeBrush"] = variant.GraphEdge,
            ["TextMutedBrush"] = variant.TextMuted,
            ["TextSecondaryBrush"] = variant.TextSecondary,
            ["TextPrimaryBrush"] = variant.TextPrimary,
            ["TextHeadingBrush"] = variant.TextHeading,
            ["TextDangerBrush"] = variant.TextDanger,
            ["ActionPrimaryBrush"] = variant.ActionPrimary,
            ["ActionPrimaryHoverBrush"] = variant.ActionPrimaryHover,
            ["ActionDangerBrush"] = variant.ActionDanger,
            ["ActionDangerHoverBrush"] = variant.ActionDangerHover,
            ["ActionForegroundBrush"] = variant.ActionForeground,
            ["PrimarySplitDividerBrush"] = variant.PrimarySplitDivider,
            ["LinkBrush"] = variant.Link,
            ["AccentTextBrush"] = variant.AccentText,
            ["TextSelectionBrush"] = variant.TextSelection,
            ["TextSelectionForegroundBrush"] = variant.TextSelectionForeground,
            ["AnnotationHighlightBrush"] = variant.AnnotationHighlight,
            ["AnnotationQuoteBorderBrush"] = variant.AnnotationQuoteBorder,
            ["StatusInfoBrush"] = variant.StatusInfo,
            ["StatusSuccessBrush"] = variant.StatusSuccess,
            ["StatusWarningBrush"] = variant.StatusWarning,
            ["StatusDangerBrush"] = variant.StatusDanger,
            ["StatusNeutralBrush"] = variant.StatusNeutral,
            ["StatusCreditsBrush"] = variant.StatusCredits,
            ["ActivityStateInfoSurfaceBrush"] = variant.ActivityStateInfoSurface,
            ["ActivityStateInfoBorderBrush"] = variant.ActivityStateInfoBorder,
            ["ActivityStateSuccessSurfaceBrush"] = variant.ActivityStateSuccessSurface,
            ["ActivityStateSuccessBorderBrush"] = variant.ActivityStateSuccessBorder,
            ["ActivityStateWarningSurfaceBrush"] = variant.ActivityStateWarningSurface,
            ["ActivityStateWarningBorderBrush"] = variant.ActivityStateWarningBorder,
            ["ActivityStateDangerSurfaceBrush"] = variant.ActivityStateDangerSurface,
            ["ActivityStateDangerBorderBrush"] = variant.ActivityStateDangerBorder,
            ["UsageTrackBrush"] = variant.UsageTrack,
            ["UsageUnavailableBrush"] = variant.UsageUnavailable,
            ["UsageWashBrush"] = variant.UsageWash,
            ["UsageCreditsTrackBrush"] = variant.UsageCreditsTrack,
            ["UsageCutoutBrush"] = variant.UsageCutout,
            ["IconCategoryWorkspaceBrush"] = variant.IconCategoryWorkspace,
            ["IconCategoryCodeBrush"] = variant.IconCategoryCode,
            ["IconCategoryExecutionBrush"] = variant.IconCategoryExecution,
            ["IconCategoryAiBrush"] = variant.IconCategoryAi,
            ["IconCategoryGitBrush"] = variant.IconCategoryGit,
            ["IconCategoryDangerBrush"] = variant.IconCategoryDanger,
            ["BrandCodexBrush"] = variant.BrandCodex,
            ["BrandClaudeBrush"] = variant.BrandClaude,
            ["BrandGeminiBrush"] = variant.BrandGemini,
            ["BrandAcpBrush"] = variant.BrandAcp,
        };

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
}