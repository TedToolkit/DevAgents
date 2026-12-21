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
    public const string GermanCulture = "de-DE";

    public const string EnglishCulture = "en-US";

    public const string SpanishCulture = "es-ES";

    public const string FrenchCulture = "fr-FR";

    public const string ItalianCulture = "it-IT";

    public const string JapaneseCulture = "ja-JP";

    public const string DutchCulture = "nl-NL";

    public const string PortugueseCulture = "pt-PT";

    public const string RussianCulture = "ru-RU";

    public const string SimplifiedChineseCulture = "zh-CN";

    public static string Resolve(AppearanceLanguage language, CultureInfo systemCulture)
    {
        ArgumentNullException.ThrowIfNull(systemCulture);
        return language switch
        {
            AppearanceLanguage.German => GermanCulture,
            AppearanceLanguage.English => EnglishCulture,
            AppearanceLanguage.Spanish => SpanishCulture,
            AppearanceLanguage.French => FrenchCulture,
            AppearanceLanguage.Italian => ItalianCulture,
            AppearanceLanguage.Japanese => JapaneseCulture,
            AppearanceLanguage.Dutch => DutchCulture,
            AppearanceLanguage.Portuguese => PortugueseCulture,
            AppearanceLanguage.Russian => RussianCulture,
            AppearanceLanguage.SimplifiedChinese => SimplifiedChineseCulture,
            AppearanceLanguage.System => ResolveSystemCulture(systemCulture),
            _ => throw new ArgumentOutOfRangeException(nameof(language), language, "Unsupported appearance language."),
        };
    }

    private static string ResolveSystemCulture(CultureInfo systemCulture)
    {
        var iso = systemCulture.TwoLetterISOLanguageName;
        if (iso.Equals("de", StringComparison.OrdinalIgnoreCase))
        {
            return GermanCulture;
        }

        if (iso.Equals("es", StringComparison.OrdinalIgnoreCase))
        {
            return SpanishCulture;
        }

        if (iso.Equals("fr", StringComparison.OrdinalIgnoreCase))
        {
            return FrenchCulture;
        }

        if (iso.Equals("it", StringComparison.OrdinalIgnoreCase))
        {
            return ItalianCulture;
        }

        if (iso.Equals("ja", StringComparison.OrdinalIgnoreCase))
        {
            return JapaneseCulture;
        }

        if (iso.Equals("nl", StringComparison.OrdinalIgnoreCase))
        {
            return DutchCulture;
        }

        if (iso.Equals("pt", StringComparison.OrdinalIgnoreCase))
        {
            return PortugueseCulture;
        }

        if (iso.Equals("ru", StringComparison.OrdinalIgnoreCase))
        {
            return RussianCulture;
        }

        if (iso.Equals("zh", StringComparison.OrdinalIgnoreCase))
        {
            return SimplifiedChineseCulture;
        }

        return EnglishCulture;
    }
}