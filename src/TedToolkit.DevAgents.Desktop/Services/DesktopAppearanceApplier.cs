// -----------------------------------------------------------------------
// <copyright file="DesktopAppearanceApplier.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using Avalonia.Styling;

using SukiUI;

using TedToolkit.DevAgents.Application.Contracts.Dtos;
using TedToolkit.Localizations;

namespace TedToolkit.DevAgents.Desktop.Services;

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

    public static void Apply(Avalonia.Application? application, AppearanceSettingsState state)
    {
        ArgumentNullException.ThrowIfNull(state);
        LocalizationSettings.Culture = state.ResolvedCulture;
        DesktopLocalizationResources.Apply(application);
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

            sukiTheme.ChangeBaseTheme(variant);
        }

        application.RequestedThemeVariant = variant;
    }
}