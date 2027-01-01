// -----------------------------------------------------------------------
// <copyright file="AppearancePreference.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

namespace DevAgents.Application.Contracts.Dtos;

public sealed record AppearancePreference(
    AppearanceLanguage Language = AppearanceLanguage.System,
    AppearanceTheme Theme = AppearanceTheme.System,
    AppearancePalette Palette = AppearancePalette.Slate,
    CustomThemePalette? CustomTheme = null,
    string? TextFont = null,
    string? CodeFont = null);