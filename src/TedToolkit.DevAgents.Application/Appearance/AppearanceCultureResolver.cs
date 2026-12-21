// -----------------------------------------------------------------------
// <copyright file="AppearanceCultureResolver.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Globalization;

using TedToolkit.DevAgents.Application.Contracts.Dtos;

namespace TedToolkit.DevAgents.Application.Appearance;

public static class AppearanceCultureResolver
{
    public const string GERMAN_CULTURE = "de-DE";

    public const string ENGLISH_CULTURE = "en-US";

    public const string SPANISH_CULTURE = "es-ES";

    public const string FRENCH_CULTURE = "fr-FR";

    public const string ITALIAN_CULTURE = "it-IT";

    public const string JAPANESE_CULTURE = "ja-JP";

    public const string DUTCH_CULTURE = "nl-NL";

    public const string PORTUGUESE_CULTURE = "pt-PT";

    public const string RUSSIAN_CULTURE = "ru-RU";

    public const string SIMPLIFIED_CHINESE_CULTURE = "zh-CN";

    public static string Resolve(AppearanceLanguage language, CultureInfo systemCulture)
    {
        ArgumentNullException.ThrowIfNull(systemCulture);
        return language switch
        {
            AppearanceLanguage.German => GERMAN_CULTURE,
            AppearanceLanguage.English => ENGLISH_CULTURE,
            AppearanceLanguage.Spanish => SPANISH_CULTURE,
            AppearanceLanguage.French => FRENCH_CULTURE,
            AppearanceLanguage.Italian => ITALIAN_CULTURE,
            AppearanceLanguage.Japanese => JAPANESE_CULTURE,
            AppearanceLanguage.Dutch => DUTCH_CULTURE,
            AppearanceLanguage.Portuguese => PORTUGUESE_CULTURE,
            AppearanceLanguage.Russian => RUSSIAN_CULTURE,
            AppearanceLanguage.SimplifiedChinese => SIMPLIFIED_CHINESE_CULTURE,
            AppearanceLanguage.System => ResolveSystemCulture(systemCulture),
            _ => throw new ArgumentOutOfRangeException(nameof(language), language, "Unsupported appearance language."),
        };
    }

    private static string ResolveSystemCulture(CultureInfo systemCulture)
    {
        var iso = systemCulture.TwoLetterISOLanguageName;
        if (iso.Equals("de", StringComparison.OrdinalIgnoreCase))
        {
            return GERMAN_CULTURE;
        }

        if (iso.Equals("es", StringComparison.OrdinalIgnoreCase))
        {
            return SPANISH_CULTURE;
        }

        if (iso.Equals("fr", StringComparison.OrdinalIgnoreCase))
        {
            return FRENCH_CULTURE;
        }

        if (iso.Equals("it", StringComparison.OrdinalIgnoreCase))
        {
            return ITALIAN_CULTURE;
        }

        if (iso.Equals("ja", StringComparison.OrdinalIgnoreCase))
        {
            return JAPANESE_CULTURE;
        }

        if (iso.Equals("nl", StringComparison.OrdinalIgnoreCase))
        {
            return DUTCH_CULTURE;
        }

        if (iso.Equals("pt", StringComparison.OrdinalIgnoreCase))
        {
            return PORTUGUESE_CULTURE;
        }

        if (iso.Equals("ru", StringComparison.OrdinalIgnoreCase))
        {
            return RUSSIAN_CULTURE;
        }

        if (iso.Equals("zh", StringComparison.OrdinalIgnoreCase))
        {
            return SIMPLIFIED_CHINESE_CULTURE;
        }

        return ENGLISH_CULTURE;
    }
}