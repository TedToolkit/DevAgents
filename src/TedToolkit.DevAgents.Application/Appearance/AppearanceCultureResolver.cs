using System.Globalization;

using TedToolkit.DevAgents.Application.Contracts.Dtos;

namespace TedToolkit.DevAgents.Application.Appearance;

public static class AppearanceCultureResolver
{
    public const string EnglishCulture = "en-US";

    public const string SimplifiedChineseCulture = "zh-CN";

    public static string Resolve(AppearanceLanguage language, CultureInfo systemCulture)
    {
        ArgumentNullException.ThrowIfNull(systemCulture);
        return language switch
        {
            AppearanceLanguage.English => EnglishCulture,
            AppearanceLanguage.SimplifiedChinese => SimplifiedChineseCulture,
            AppearanceLanguage.System => systemCulture.TwoLetterISOLanguageName.Equals("zh", StringComparison.OrdinalIgnoreCase)
                ? SimplifiedChineseCulture
                : EnglishCulture,
            _ => throw new ArgumentOutOfRangeException(nameof(language), language, "Unsupported appearance language."),
        };
    }
}