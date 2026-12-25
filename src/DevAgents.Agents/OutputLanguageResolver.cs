// -----------------------------------------------------------------------
// <copyright file="OutputLanguageResolver.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using DevAgents.Application.Contracts.Dtos;

namespace DevAgents.Agents;

public static class OutputLanguageResolver
{
    public static ResolvedOutputLanguage Resolve(AppearanceLanguage? scopeOverride, string? resolvedUiCulture)
    {
        var tag = scopeOverride is { } language && language != AppearanceLanguage.System
            ? ToCultureTag(language)
            : NormalizeCultureTag(resolvedUiCulture);

        return new(tag, ToDisplayInstruction(tag));
    }

    public static string ToCultureTag(AppearanceLanguage language)
    {
        return language switch
        {
            AppearanceLanguage.SimplifiedChinese => "zh-CN",
            AppearanceLanguage.German => "de-DE",
            AppearanceLanguage.Spanish => "es-ES",
            AppearanceLanguage.French => "fr-FR",
            AppearanceLanguage.Italian => "it-IT",
            AppearanceLanguage.Japanese => "ja-JP",
            AppearanceLanguage.Dutch => "nl-NL",
            AppearanceLanguage.Portuguese => "pt-PT",
            AppearanceLanguage.Russian => "ru-RU",
            _ => "en-US",
        };
    }

    private static string NormalizeCultureTag(string? culture)
    {
        if (string.IsNullOrWhiteSpace(culture))
        {
            return "en-US";
        }

        var trimmed = culture.Trim();
        if (trimmed.StartsWith("zh", StringComparison.OrdinalIgnoreCase))
        {
            return "zh-CN";
        }

        if (trimmed.StartsWith("de", StringComparison.OrdinalIgnoreCase))
        {
            return "de-DE";
        }

        if (trimmed.StartsWith("es", StringComparison.OrdinalIgnoreCase))
        {
            return "es-ES";
        }

        if (trimmed.StartsWith("fr", StringComparison.OrdinalIgnoreCase))
        {
            return "fr-FR";
        }

        if (trimmed.StartsWith("it", StringComparison.OrdinalIgnoreCase))
        {
            return "it-IT";
        }

        if (trimmed.StartsWith("ja", StringComparison.OrdinalIgnoreCase))
        {
            return "ja-JP";
        }

        if (trimmed.StartsWith("nl", StringComparison.OrdinalIgnoreCase))
        {
            return "nl-NL";
        }

        if (trimmed.StartsWith("pt", StringComparison.OrdinalIgnoreCase))
        {
            return "pt-PT";
        }

        if (trimmed.StartsWith("ru", StringComparison.OrdinalIgnoreCase))
        {
            return "ru-RU";
        }

        return "en-US";
    }

    private static string ToDisplayInstruction(string tag)
    {
        return tag switch
        {
            "zh-CN" => "Simplified Chinese (zh-CN)",
            "de-DE" => "German (de-DE)",
            "es-ES" => "Spanish (es-ES)",
            "fr-FR" => "French (fr-FR)",
            "it-IT" => "Italian (it-IT)",
            "ja-JP" => "Japanese (ja-JP)",
            "nl-NL" => "Dutch (nl-NL)",
            "pt-PT" => "Portuguese (pt-PT)",
            "ru-RU" => "Russian (ru-RU)",
            _ => "English (en-US)",
        };
    }
}