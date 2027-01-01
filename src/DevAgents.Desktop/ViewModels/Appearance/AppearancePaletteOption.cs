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
        in ThemePalettePreview preview)
    {
        Value = value;
        Label = label;
        IsSelected = isSelected;
        CanvasBrush = new(preview.Canvas);
        PanelBrush = new(preview.Panel);
        PrimaryBrush = new(preview.Primary);
        WorkspaceBrush = new(preview.WorkspaceIcon);
        ExecutionBrush = new(preview.ExecutionIcon);
        AiBrush = new(preview.AiIcon);
        GitBrush = new(preview.GitIcon);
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

    public void Update(string label, bool isSelected, in ThemePalettePreview preview)
    {
        if (!string.Equals(Label, label, StringComparison.Ordinal))
        {
            Label = label;
        }

        SetSelection(isSelected);
        UpdatePreview(in preview);
    }

    public void SetSelection(bool isSelected)
    {
        if (IsSelected == isSelected)
        {
            return;
        }

        IsSelected = isSelected;
    }

    public void UpdatePreview(in ThemePalettePreview preview)
    {
        UpdateColor(CanvasBrush, preview.Canvas);
        UpdateColor(PanelBrush, preview.Panel);
        UpdateColor(PrimaryBrush, preview.Primary);
        UpdateColor(WorkspaceBrush, preview.WorkspaceIcon);
        UpdateColor(ExecutionBrush, preview.ExecutionIcon);
        UpdateColor(AiBrush, preview.AiIcon);
        UpdateColor(GitBrush, preview.GitIcon);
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