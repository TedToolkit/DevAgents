// -----------------------------------------------------------------------
// <copyright file="DesktopAppearanceApplier.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using Avalonia.Styling;

using DevAgents.Application.Contracts.Dtos;

using SukiUI;

using TedToolkit.Localizations;

namespace DevAgents.Desktop.Services;

internal static class DesktopAppearanceApplier
{
    public static ThemeVariant ToThemeVariant(AppearanceTheme theme)
    {
        return theme switch
        {
            AppearanceTheme.Light => ThemeVariant.Light,
            AppearanceTheme.Dark => ThemeVariant.Dark,
            _ => ThemeVariant.Default,
        };
    }

    public static void Apply(
        Avalonia.Application? application,
        AppearanceSettingsState state,
        IReadOnlyDictionary<string, string>? shortcutOverrides = null)
    {
        ArgumentNullException.ThrowIfNull(state);
        LocalizationSettings.Culture = state.ResolvedCulture;
        DesktopLocalizationResources.Apply(application, shortcutOverrides);
        if (application is null)
        {
            return;
        }

        var variant = ToThemeVariant(state.Preference.Theme);
        var sukiTheme = application.Styles.OfType<SukiTheme>().FirstOrDefault();
        if (sukiTheme is not null)
        {
            if (!string.Equals(sukiTheme.Locale, state.ResolvedCulture, StringComparison.Ordinal))
            {
                sukiTheme.Locale = state.ResolvedCulture;
            }

            if (application.RequestedThemeVariant != variant)
            {
                sukiTheme.ChangeBaseTheme(variant);
            }
        }

        if (application.RequestedThemeVariant != variant)
        {
            application.RequestedThemeVariant = variant;
        }

        DesktopThemePalettes.Apply(application, state.Preference.Palette, state.Preference.CustomTheme);
    }
}