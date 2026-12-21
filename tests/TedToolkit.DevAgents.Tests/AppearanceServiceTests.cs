using System.Globalization;
using System.Text.Json;

using TedToolkit.DevAgents.Application.Appearance;
using TedToolkit.DevAgents.Application.Contracts.Dtos;

namespace TedToolkit.DevAgents.Tests;

internal sealed class AppearanceServiceTests
{
    [Test]
    [Arguments(AppearanceLanguage.English, "zh-CN", "en-US")]
    [Arguments(AppearanceLanguage.SimplifiedChinese, "en-US", "zh-CN")]
    [Arguments(AppearanceLanguage.System, "zh-CN", "zh-CN")]
    [Arguments(AppearanceLanguage.System, "zh-Hans-CN", "zh-CN")]
    [Arguments(AppearanceLanguage.System, "en-US", "en-US")]
    [Arguments(AppearanceLanguage.System, "fr-FR", "en-US")]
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