// -----------------------------------------------------------------------
// <copyright file="AppearancePaletteOption.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using Avalonia.Media;

using DevAgents.Application.Contracts.Dtos;

namespace DevAgents.Desktop.Models;

internal sealed record AppearancePaletteOption(
    AppearancePalette Value,
    string Label,
    bool IsSelected,
    IBrush CanvasBrush,
    IBrush PanelBrush,
    IBrush PrimaryBrush,
    IBrush WorkspaceBrush,
    IBrush ExecutionBrush,
    IBrush AiBrush,
    IBrush GitBrush);