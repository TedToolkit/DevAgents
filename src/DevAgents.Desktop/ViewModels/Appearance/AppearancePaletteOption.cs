// -----------------------------------------------------------------------
// <copyright file="AppearancePaletteOption.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using Avalonia.Media;

using CommunityToolkit.Mvvm.ComponentModel;

using DevAgents.Application.Contracts.Dtos;
using DevAgents.Desktop.Models;

namespace DevAgents.Desktop.ViewModels;

internal sealed partial class AppearancePaletteOption : ObservableObject
{
    public AppearancePaletteOption(
        AppearancePalette value,
        string label,
        bool isSelected,
        ThemePalettePreview preview)
    {
        Value = value;
        Label = label;
        IsSelected = isSelected;
        CanvasBrush = new(preview.Canvas.Color);
        PanelBrush = new(preview.Panel.Color);
        PrimaryBrush = new(preview.Primary.Color);
        WorkspaceBrush = new(preview.WorkspaceIcon.Color);
        ExecutionBrush = new(preview.ExecutionIcon.Color);
        AiBrush = new(preview.AiIcon.Color);
        GitBrush = new(preview.GitIcon.Color);
    }

    public AppearancePalette Value { get; }

    [ObservableProperty]
    public partial string Label { get; set; }

    [ObservableProperty]
    public partial bool IsSelected { get; set; }

    public SolidColorBrush CanvasBrush { get; }

    public SolidColorBrush PanelBrush { get; }

    public SolidColorBrush PrimaryBrush { get; }

    public SolidColorBrush WorkspaceBrush { get; }

    public SolidColorBrush ExecutionBrush { get; }

    public SolidColorBrush AiBrush { get; }

    public SolidColorBrush GitBrush { get; }

    public void Update(string label, bool isSelected, ThemePalettePreview preview)
    {
        if (!string.Equals(Label, label, StringComparison.Ordinal))
        {
            Label = label;
        }

        if (IsSelected != isSelected)
        {
            IsSelected = isSelected;
        }

        UpdateColor(CanvasBrush, preview.Canvas.Color);
        UpdateColor(PanelBrush, preview.Panel.Color);
        UpdateColor(PrimaryBrush, preview.Primary.Color);
        UpdateColor(WorkspaceBrush, preview.WorkspaceIcon.Color);
        UpdateColor(ExecutionBrush, preview.ExecutionIcon.Color);
        UpdateColor(AiBrush, preview.AiIcon.Color);
        UpdateColor(GitBrush, preview.GitIcon.Color);
    }

    private static void UpdateColor(SolidColorBrush target, in Color color)
    {
        if (target.Color == color)
        {
            return;
        }

        target.Color = color;
    }
}