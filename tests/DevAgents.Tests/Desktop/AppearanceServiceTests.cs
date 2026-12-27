// -----------------------------------------------------------------------
// <copyright file="AppearanceServiceTests.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Globalization;
using System.Text.Json;

using DevAgents.Application.Appearance;
using DevAgents.Application.Contracts.Dtos;

namespace DevAgents.Tests;

internal sealed class AppearanceServiceTests
{
    [Test]
    [Arguments(AppearanceLanguage.English, "zh-CN", "en-US")]
    [Arguments(AppearanceLanguage.SimplifiedChinese, "en-US", "zh-CN")]
    [Arguments(AppearanceLanguage.German, "en-US", "de-DE")]
    [Arguments(AppearanceLanguage.Spanish, "en-US", "es-ES")]
    [Arguments(AppearanceLanguage.French, "en-US", "fr-FR")]
    [Arguments(AppearanceLanguage.Italian, "en-US", "it-IT")]
    [Arguments(AppearanceLanguage.Japanese, "en-US", "ja-JP")]
    [Arguments(AppearanceLanguage.Dutch, "en-US", "nl-NL")]
    [Arguments(AppearanceLanguage.Portuguese, "en-US", "pt-PT")]
    [Arguments(AppearanceLanguage.Russian, "en-US", "ru-RU")]
    [Arguments(AppearanceLanguage.System, "de-DE", "de-DE")]
    [Arguments(AppearanceLanguage.System, "de-AT", "de-DE")]
    [Arguments(AppearanceLanguage.System, "en-US", "en-US")]
    [Arguments(AppearanceLanguage.System, "en-GB", "en-US")]
    [Arguments(AppearanceLanguage.System, "es-ES", "es-ES")]
    [Arguments(AppearanceLanguage.System, "es-MX", "es-ES")]
    [Arguments(AppearanceLanguage.System, "fr-FR", "fr-FR")]
    [Arguments(AppearanceLanguage.System, "fr-CA", "fr-FR")]
    [Arguments(AppearanceLanguage.System, "it-IT", "it-IT")]
    [Arguments(AppearanceLanguage.System, "it-CH", "it-IT")]
    [Arguments(AppearanceLanguage.System, "ja-JP", "ja-JP")]
    [Arguments(AppearanceLanguage.System, "nl-NL", "nl-NL")]
    [Arguments(AppearanceLanguage.System, "nl-BE", "nl-NL")]
    [Arguments(AppearanceLanguage.System, "pt-PT", "pt-PT")]
    [Arguments(AppearanceLanguage.System, "pt-BR", "pt-PT")]
    [Arguments(AppearanceLanguage.System, "ru-RU", "ru-RU")]
    [Arguments(AppearanceLanguage.System, "zh-CN", "zh-CN")]
    [Arguments(AppearanceLanguage.System, "zh-Hans-CN", "zh-CN")]
    [Arguments(AppearanceLanguage.System, "ko-KR", "en-US")]
    [Arguments(AppearanceLanguage.System, "sv-SE", "en-US")]
    [Arguments(AppearanceLanguage.System, "", "en-US")]
    public async Task CultureResolverMapsLanguagesDeterministicallyAsync(
        AppearanceLanguage language,
        string systemCultureName,
        string expectedCulture)
    {
        var resolved = AppearanceCultureResolver.Resolve(language, CultureInfo.GetCultureInfo(systemCultureName));
        await Assert.That(resolved).IsEqualTo(expectedCulture);
    }

    [Test]
    public async Task ReadFailureSurfacesErrorAndValidSaveRecoversAsync()
    {
        var fixture = new AppearanceFixture() { ReadException = new JsonException("corrupt"), };
        using var service = fixture.CreateService();

        await Assert.That(service.State.Preference).IsEqualTo(new AppearancePreference());
        await Assert.That(service.State.PreferenceError).IsNotNull();

        var updated = new AppearancePreference(AppearanceLanguage.SimplifiedChinese, AppearanceTheme.Dark);
        var state = await service.SetPreferenceAsync(updated, CancellationToken.None).ConfigureAwait(false);
        await Assert.That(state.Preference).IsEqualTo(updated);
        await Assert.That(state.ResolvedCulture).IsEqualTo("zh-CN");
        await Assert.That(state.PreferenceError).IsNull();
    }

    [Test]
    public async Task WriteFailureAndInvalidEnumsPreservePreviousPreferenceAsync()
    {
        var initial = new AppearancePreference(AppearanceLanguage.English, AppearanceTheme.Light);
        var fixture = new AppearanceFixture() { Stored = initial, };
        using var service = fixture.CreateService();

        var invalid = new AppearancePreference((AppearanceLanguage)99, AppearanceTheme.Dark);
        var invalidResult = await service.SetPreferenceAsync(invalid, CancellationToken.None).ConfigureAwait(false);
        await Assert.That(invalidResult.Preference).IsEqualTo(initial);
        await Assert.That(invalidResult.PreferenceError).IsNotNull();

        var invalidPalette = new AppearancePreference(AppearanceLanguage.English, AppearanceTheme.Light, (AppearancePalette)99);
        var invalidPaletteResult = await service.SetPreferenceAsync(invalidPalette, CancellationToken.None).ConfigureAwait(false);
        await Assert.That(invalidPaletteResult.Preference).IsEqualTo(initial);
        await Assert.That(invalidPaletteResult.PreferenceError).IsNotNull();

        var invalidCustom = new AppearancePreference(
            AppearanceLanguage.English,
            AppearanceTheme.Light,
            AppearancePalette.Custom,
            new CustomThemePalette(
                AppearancePalette.Slate,
                new Dictionary<string, string>(StringComparer.Ordinal) { ["ActionPrimaryBrush"] = "bad", }));
        var invalidCustomResult = await service.SetPreferenceAsync(invalidCustom, CancellationToken.None).ConfigureAwait(false);
        await Assert.That(invalidCustomResult.Preference).IsEqualTo(initial);
        await Assert.That(invalidCustomResult.PreferenceError).IsNotNull();

        fixture.WriteException = new IOException("disk full");
        var failedResult = await service.SetPreferenceAsync(
            new AppearancePreference(AppearanceLanguage.SimplifiedChinese, AppearanceTheme.Dark),
            CancellationToken.None).ConfigureAwait(false);
        await Assert.That(failedResult.Preference).IsEqualTo(initial);
        await Assert.That(failedResult.PreferenceError).IsNotNull();
    }

    [Test]
    public async Task ChangingLanguageDoesNotMutateProcessCulturesAsync()
    {
        var beforeCurrent = CultureInfo.CurrentCulture;
        var beforeUi = CultureInfo.CurrentUICulture;
        using var service = new AppearanceFixture().CreateService();

        var state = await service.SetPreferenceAsync(
            new AppearancePreference(AppearanceLanguage.SimplifiedChinese, AppearanceTheme.System),
            CancellationToken.None).ConfigureAwait(false);

        await Assert.That(state.ResolvedCulture).IsEqualTo("zh-CN");
        await Assert.That(CultureInfo.CurrentCulture).IsEqualTo(beforeCurrent);
        await Assert.That(CultureInfo.CurrentUICulture).IsEqualTo(beforeUi);
    }
}