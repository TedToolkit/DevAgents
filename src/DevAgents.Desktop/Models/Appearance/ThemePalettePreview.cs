// -----------------------------------------------------------------------
// <copyright file="ThemePalettePreview.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using Avalonia.Media;

namespace DevAgents.Desktop.Models;

internal sealed record ThemePalettePreview(
    SolidColorBrush Canvas,
    SolidColorBrush Panel,
    SolidColorBrush Primary,
    SolidColorBrush WorkspaceIcon,
    SolidColorBrush ExecutionIcon,
    SolidColorBrush AiIcon,
    SolidColorBrush GitIcon);