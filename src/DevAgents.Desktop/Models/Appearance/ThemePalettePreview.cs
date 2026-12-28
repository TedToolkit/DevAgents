// -----------------------------------------------------------------------
// <copyright file="ThemePalettePreview.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using Avalonia.Media;

namespace DevAgents.Desktop.Models;

internal readonly record struct ThemePalettePreview(
    Color Canvas,
    Color Panel,
    Color Primary,
    Color WorkspaceIcon,
    Color ExecutionIcon,
    Color AiIcon,
    Color GitIcon);